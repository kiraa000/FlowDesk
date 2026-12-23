using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Restore;

public enum RoamingStart { Started, PinUnknown, Failed }
public sealed record RoamingStartResult(RoamingStart Outcome, string? Detail = null);
public enum RoamingDecision { Pinned, UserPinned, PinUnknown, PinFailed, Watching, Idle, Closed, Unpinned, Blocked, NoDesktop, GameMode, StaleDesktop, Place, Minimize, PlaceFailed, Released, TickFailed }
/// <summary>Fixed-schema diagnostics: no titles, app identities, handles, paths or arguments.</summary>
public sealed record RoamingDiagnostic(RoamingDecision Decision, int? Desktop = null, WindowShow? Before = null, WindowShow? Requested = null);

/// <summary>Conservative per-app learning. Only a successful second launch reusing the same live
/// window is evidence; a timeout alone is not. Keys on disk are hashes, not launch arguments.</summary>
public sealed class SingleWindowMemory(string? path = null)
{
    private readonly HashSet<string> known = Load(path);
    private static HashSet<string> Load(string? path)
    {
        try { return path is not null && File.Exists(path) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(path)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
    private static string Key(string identity) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    public bool Contains(string identity) { lock (known) return known.Contains(Key(identity)); }
    public void Observe(string identity, WindowInfo first, WindowInfo reused, bool launchSucceeded, bool newWindowAppeared)
    {
        if (!launchSucceeded || newWindowAppeared || !RoamingWindows.Same(first, reused)) return;
        lock (known)
        {
            if (!known.Add(Key(identity)) || path is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(known));
                File.Move(path + ".tmp", path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Learning is optional. */ }
        }
    }
}

/// <summary>Roams both user-pinned and owned windows, but owns only pins it creates. Polling is intentional: the desktop backend's STA has a
/// work queue, not an HWND/message pump, so RegisterPostMessageHook cannot deliver there reliably.
/// Polls act only on desktop edges, never enforce sizes between switches. All native calls retain
/// the backend's two-second timeout. No timer is created in tests unless explicitly requested.</summary>
public sealed class RoamingWindows(IWindowSystem windows, IVirtualDesktops desktops,
    SingleWindowMemory? memory = null, Func<bool>? gameMode = null, Func<WindowInfo, bool>? blocked = null,
    bool watchAutomatically = true, TimeProvider? time = null, PinnedWindowRegistry? pinnedWindows = null,
    Action<RoamingDiagnostic>? diagnostic = null, Func<string?>? desktopHint = null) : IDisposable
{
    public SingleWindowMemory Memory { get; } = memory ?? new();
    private readonly object gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly List<Entry> entries = [];
    private ITimer? timer;
    private bool disposed;
    private int? lastDesktop;
    private DateTimeOffset? lastSweep;
    private string? lastHint;
    private int confirmTicks;
    /// <summary>Real desktop reads after a hint change, in case Windows reports it before the switch is complete.</summary>
    private const int ConfirmTicks = 4;
    /// <summary>Closed/unpinned windows are still noticed at least this often between desktop switches.</summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(2);
    private sealed class Entry(WindowInfo window, IReadOnlyDictionary<int, SavedWindow> placements, bool ownsPin, string? identity)
    {
        public WindowInfo Window { get; } = window;
        public IReadOnlyDictionary<int, SavedWindow> Placements { get; set; } = placements;
        public bool OwnsPin { get; } = ownsPin;
        public string? Identity { get; } = identity;
        public int? LastDesktop { get; set; }
        public string? Failure { get; set; }
    }
    public bool Available => desktops.IsAvailable && desktops.SupportsWindowPinning;
    public static bool Same(WindowInfo a, WindowInfo b) => a.Handle == b.Handle && a.ProcessId == b.ProcessId && a.AppKey == b.AppKey;
    public static string? Identity(WorkspaceItem item) => item.Kind == ItemKind.App && item.App is { } app
        && (!string.IsNullOrWhiteSpace(app.ExePath) || !string.IsNullOrWhiteSpace(app.Aumid))
        && !ShellLauncher.IsBrowser(app.ExePath)
        ? app.Key + "\n" + (SquirrelApp.OwnArguments(app.ExePath, app.Arguments) ?? "").Trim() : null;
    public static IReadOnlyList<IReadOnlyList<WorkspaceItem>> Groups(Workspace workspace) => workspace.Items
        .Where(i => Identity(i) is not null).GroupBy(i => Identity(i)!)
        .Where(g => g.All(i => i.OneWindowAcrossDesktops != OneWindowMode.Off && i.Window?.Zone is { DesktopIndex: >= 0 })
            && g.Select(i => i.Window!.Zone!.DesktopIndex).Distinct().Count() == g.Count() && g.Count() > 1)
        .Select(g => (IReadOnlyList<WorkspaceItem>)g.ToList()).ToList();
    public bool ShouldUseOne(IReadOnlyList<WorkspaceItem> group) =>
        group.Any(i => i.OneWindowAcrossDesktops == OneWindowMode.On) || Memory.Contains(Identity(group[0])!);
    public bool IsBlocked(WindowInfo window) => blocked?.Invoke(window) == true;

    public string? Add(WindowInfo window, IReadOnlyDictionary<int, SavedWindow> placements) => Start(window, placements).Detail;
    public RoamingStartResult Start(WindowInfo window, IReadOnlyDictionary<int, SavedWindow> placements, string? identity = null)
    {
        lock (gate)
        {
            if (disposed || !Available) return new(RoamingStart.Failed, "One window across desktops is unavailable: the desktop DLL needs pinning support.");
            if (IsBlocked(window)) { Trace(RoamingDecision.Blocked); return new(RoamingStart.Failed, "Focus blocked this app; its window will not follow desktops."); }
            int? current = desktops.GetCurrent();
            if (current is null) { Trace(RoamingDecision.NoDesktop); return new(RoamingStart.Failed, "The current desktop could not be read; the window will not follow desktops."); }
            if (windows.Get(window.Handle) is not { } live || !Same(window, live)) return new(RoamingStart.Failed, "The shared window closed or changed.");
            // A user pin can follow the plan too, but we never own, persist or release that pin.
            bool? existingPin = desktops.IsPinnedWindow(window.Handle);
            if (existingPin is null)
            {
                Trace(RoamingDecision.PinUnknown);
                return new(RoamingStart.PinUnknown, "The window's pin state could not be read; FlowDesk left its pin unchanged.");
            }
            if (!existingPin.Value)
            {
                bool pinned = desktops.PinWindow(window.Handle);
                if (!pinned || desktops.IsPinnedWindow(window.Handle) != true)
                {
                    // A timed-out pin may still execute on the STA; enqueue its inverse as cleanup.
                    desktops.UnpinWindow(window.Handle);
                    Trace(RoamingDecision.PinFailed);
                    return new(RoamingStart.Failed, "Windows could not pin the shared window; it will not follow desktops.");
                }
            }
            var entry = new Entry(window, placements.ToDictionary(p => p.Key, p => p.Value.Clone()), !existingPin.Value, identity);
            entries.Add(entry);
            if (entry.OwnsPin) pinnedWindows?.Record(window);
            Trace(entry.OwnsPin ? RoamingDecision.Pinned : RoamingDecision.UserPinned, current, live.Show);
            TickLocked();
            return new(entry.Failure is null ? RoamingStart.Started : RoamingStart.Failed, entry.Failure);
        }
    }

    public void StartWatching()
    {
        lock (gate)
        {
            if (disposed || entries.Count == 0 || !watchAutomatically) return;
            timer ??= clock.CreateTimer(_ =>
            {
                if (!Monitor.TryEnter(gate)) return; // no queued callbacks when explorer is slow
                try { if (!disposed) TickLocked(); }
                catch (Exception) { Trace(RoamingDecision.TickFailed); }
                finally { Monitor.Exit(gate); }
            },
                null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));
            Trace(RoamingDecision.Watching);
        }
    }
    public void Tick() { lock (gate) { if (!disposed) TickLocked(); } }
    /// <summary>
    /// True when a cheap hint says the desktop did not change, so this tick needs no desktop call. An unknown
    /// hint, a pending placement or a due sweep always takes the full path; the sweep also covers a missed hint.
    /// </summary>
    private bool QuietByHint()
    {
        if (desktopHint?.Invoke() is not { } hint) return false;
        if (hint != lastHint) { lastHint = hint; confirmTicks = ConfirmTicks; }
        if (confirmTicks > 0) { confirmTicks--; return false; }
        return lastDesktop is not null && lastSweep is { } swept && clock.GetUtcNow() - swept < SweepInterval
            && entries.All(e => e.LastDesktop == lastDesktop);
    }
    private void TickLocked()
    {
        if (QuietByHint())
        {
            foreach (var entry in entries)
                if (IsBlocked(entry.Window)) Trace(RoamingDecision.Blocked, lastDesktop);
            return;
        }
        int? desktop = desktops.GetCurrent();
        bool desktopChanged = desktop != lastDesktop;
        lastDesktop = desktop;
        var now = clock.GetUtcNow();
        bool sweepDue = lastSweep is null || now - lastSweep.Value >= SweepInterval;
        // While the desktop stays the same and no sweep is due, skip the per-window native lookups.
        // Focus blocking is a cheap managed check, so it still reacts on every tick.
        bool idle = !desktopChanged && !sweepDue && entries.All(e => e.LastDesktop == desktop);
        foreach (var entry in entries.ToList())
        {
            if (idle)
            {
                // A quiet tick is not evidence; keep the log for decisions that changed something.
                // Focus blocks roaming, not the workspace: keep the entry so it resumes afterwards.
                if (IsBlocked(entry.Window)) Trace(RoamingDecision.Blocked, desktop);
                continue;
            }
            var live = windows.Get(entry.Window.Handle);
            if (live is null || !Same(entry.Window, live)) { Trace(RoamingDecision.Closed, desktop); pinnedWindows?.Forget(entry.Window.Handle); entries.Remove(entry); continue; }
            bool? pinned = desktops.IsPinnedWindow(live.Handle);
            if (pinned == false) { Trace(RoamingDecision.Unpinned, desktop); pinnedWindows?.Forget(entry.Window.Handle); entries.Remove(entry); continue; } // the user unpinned it; do not move it
            if (IsBlocked(live))
            {
                // Keep the pending desktop edge: when Focus pauses, ends or allows the app,
                // the next tick places the window instead of leaving it stranded.
                Trace(RoamingDecision.Blocked, desktop);
                continue;
            }
            if (!Available || pinned != true)
            { Trace(RoamingDecision.PinUnknown, desktop); Release(entry); entries.Remove(entry); continue; }
            if (desktop is null || entry.LastDesktop == desktop) continue;
            // Game mode and Focus skip the move without consuming the edge, so it can catch up later.
            if (gameMode?.Invoke() == true) { Trace(RoamingDecision.GameMode, desktop, live.Show); continue; }
            entry.LastDesktop = desktop;
            // Recheck the edge after native calls; never apply a stale desktop's placement.
            if (desktops.GetCurrent() != desktop) { Trace(RoamingDecision.StaleDesktop, desktop); continue; }
            if (windows.Get(live.Handle) is not { } actual || !Same(entry.Window, actual))
            { pinnedWindows?.Forget(entry.Window.Handle); entries.Remove(entry); continue; }
            PlaceLocked(entry, live, desktop.Value);
        }
        if (sweepDue) lastSweep = now;
        if (entries.Count == 0) { timer?.Dispose(); timer = null; }
    }

    /// <summary>True when a window with this app identity is already following desktops.</summary>
    public bool IsWatching(string identity) { lock (gate) return entries.Any(e => e.Identity == identity); }

    /// <summary>
    /// Replaces the zone placements of a watched app without reopening the workspace. The next tick
    /// places the window on the current desktop's (possibly new) zone; ownership of the pin does not change.
    /// </summary>
    public void Update(string identity, IReadOnlyDictionary<int, SavedWindow> placements)
    {
        lock (gate)
        {
            foreach (var entry in entries.Where(e => e.Identity == identity))
            {
                entry.Placements = placements.ToDictionary(p => p.Key, p => p.Value.Clone());
                entry.LastDesktop = null;
            }
        }
    }

    /// <summary>Stops watching one app and releases only the pins FlowDesk owns.</summary>
    public void Stop(string identity) => StopMatching(keep: null, identity);

    /// <summary>Stops every watched app whose identity is not in <paramref name="keep"/> (e.g. "One window" turned Off).</summary>
    public void StopExcept(IReadOnlySet<string> keep) => StopMatching(keep, identity: null);

    private void StopMatching(IReadOnlySet<string>? keep, string? identity)
    {
        lock (gate)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (entry.Identity is null) continue; // started without an identity: not ours to prune
                bool match = identity is not null ? entry.Identity == identity : !keep!.Contains(entry.Identity);
                if (!match) continue;
                Release(entry);
                entries.RemoveAt(i);
            }
            if (entries.Count == 0) { timer?.Dispose(); timer = null; }
        }
    }

    /// <summary>
    /// One roaming re-place after a launch, for apps that restore their own bounds once they show.
    /// Places on the current desktop's zone, or minimizes when it has none; never takes focus.
    /// </summary>
    public bool SettleOnce(WindowInfo window)
    {
        lock (gate)
        {
            if (disposed || !Available) return false;
            var entry = entries.FirstOrDefault(e => Same(e.Window, window));
            if (entry is null) return false;
            if (windows.Get(entry.Window.Handle) is not { } live || !Same(entry.Window, live)) return false;
            if (desktops.IsPinnedWindow(live.Handle) != true) return false;
            if (IsBlocked(live) || gameMode?.Invoke() == true) return false;
            if (desktops.GetCurrent() is not { } desktop) return false;
            entry.LastDesktop = desktop;
            return PlaceLocked(entry, live, desktop);
        }
    }

    private bool PlaceLocked(Entry entry, WindowInfo live, int desktop)
    {
        if (!entry.Placements.TryGetValue(desktop, out var saved))
        {
            Trace(RoamingDecision.Minimize, desktop, live.Show, WindowShow.Minimized);
            windows.Minimize(live.Handle);
            return true;
        }
        var target = DisplayMapper.Map(saved, windows.GetMonitors());
        // In a roaming plan the desktop's zone determines visibility. A minimized snapshot
        // must not turn every placement into a permanent minimize/no-op (notably tray apps).
        Trace(RoamingDecision.Place, desktop, live.Show, WindowShow.Normal);
        // A zone rect describes the VISIBLE frame; an iconic window is measured again after it is placed.
        var outcome = saved.Zone is not null
            ? ZoneFrame.PlaceVisible(windows, live, target, WindowShow.Normal,
                (handle, rect, show) => windows.PlaceNoActivate(handle, rect, show))
            : windows.PlaceNoActivate(live.Handle, target, WindowShow.Normal);
        if (outcome != PlaceOutcome.Ok)
        {
            Trace(RoamingDecision.PlaceFailed, desktop);
            entry.Failure = "The app did not accept its shared window placement; desktop following stopped.";
            Release(entry); entries.Remove(entry);
            return false;
        }
        return true;
    }
    private void Release(Entry entry)
    {
        if (!entry.OwnsPin) return;
        // A vanished or recycled window cannot stay pinned under this handle; drop the record.
        if (windows.Get(entry.Window.Handle) is not { } live || !Same(entry.Window, live))
        { pinnedWindows?.Forget(entry.Window.Handle); return; }
        int? current = desktops.GetCurrent();
        if (windows.Get(live.Handle) is not { } before || !Same(entry.Window, before))
        { pinnedWindows?.Forget(entry.Window.Handle); return; }
        // The record is the only way a later start can retry an unpin that timed out or failed.
        // Delete it only once Windows confirms the pin is really gone; otherwise UnpinOrphans retries.
        bool unpinned = desktops.UnpinWindow(live.Handle);
        if (!unpinned || desktops.IsPinnedWindow(live.Handle) != false) return;
        pinnedWindows?.Forget(live.Handle);
        Trace(RoamingDecision.Released, current);
        if (current is { } index && windows.Get(live.Handle) is { } after && Same(entry.Window, after))
            desktops.MoveWindow(live.Handle, index);
    }
    public void Stop()
    {
        lock (gate)
        {
            timer?.Dispose(); timer = null;
            foreach (var entry in entries) Release(entry);
            entries.Clear();
        }
    }
    /// <summary>Unpins windows FlowDesk pinned in a previous run that did not stop cleanly.</summary>
    public int ReleasePreviousRunWindows() => pinnedWindows?.UnpinOrphans(windows, desktops) ?? 0;
    private void Trace(RoamingDecision decision, int? desktop = null, WindowShow? before = null, WindowShow? requested = null)
    {
        try { diagnostic?.Invoke(new(decision, desktop, before, requested)); }
        catch (Exception) { /* Optional diagnostics must not affect a restore or timer. */ }
    }
    /// <summary>Unknown pin ownership: one current-desktop placement, no pin/move-desktop calls or watcher.</summary>
    public (ItemOutcome Outcome, string Note) PlaceCurrent(WindowInfo window, IReadOnlyDictionary<int, SavedWindow> placements)
    {
        lock (gate)
        {
            if (disposed || windows.Get(window.Handle) is not { } live || !Same(window, live))
                return (ItemOutcome.LaunchedNoWindow, "Pin state unavailable; the shared window closed.");
            if (IsBlocked(live)) return (ItemOutcome.Skipped, "Pin state unavailable; Focus left the window unchanged.");
            if (gameMode?.Invoke() == true) return (ItemOutcome.Skipped, "Pin state unavailable; game mode left the window unchanged.");
            int? current = desktops.GetCurrent();
            if (current is null || !placements.TryGetValue(current.Value, out var saved))
                return (ItemOutcome.Skipped, "Pin state unavailable; no zone on this desktop, so the window was left unchanged.");
            var target = DisplayMapper.Map(saved, windows.GetMonitors());
            if (desktops.GetCurrent() != current || windows.Get(window.Handle) is not { } actual || !Same(window, actual))
                return (ItemOutcome.Skipped, "Pin state unavailable; the desktop or window changed, so placement was skipped.");
            Trace(RoamingDecision.Place, current, actual.Show, WindowShow.Normal);
            var result = saved.Zone is not null
                ? ZoneFrame.PlaceVisible(windows, actual, target, WindowShow.Normal,
                    (handle, rect, show) => windows.PlaceNoActivate(handle, rect, show))
                : windows.PlaceNoActivate(actual.Handle, target, WindowShow.Normal);
            return result == PlaceOutcome.Ok
                ? (ItemOutcome.Reused, "Pin state unavailable; placed on this desktop only.")
                : (ItemOutcome.PlaceDenied, "Pin state unavailable; the app refused its zone on this desktop.");
        }
    }
    public void Dispose() { lock (gate) { if (disposed) return; Stop(); disposed = true; } }
}
