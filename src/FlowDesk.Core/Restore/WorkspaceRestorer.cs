using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;
using FlowDesk.Core.Desktops;
using System.Diagnostics;
using FlowDesk.Core.Layout;

namespace FlowDesk.Core.Restore;

public enum ItemOutcome
{
    /// <summary>Not finished yet (only seen in progress reports).</summary>
    Pending,
    /// <summary>An already-open window was used and moved into place.</summary>
    Reused,
    /// <summary>Started the item and placed its new window.</summary>
    Launched,
    /// <summary>Started the item, but no window could be identified in time (it may still open, or went into an existing window).</summary>
    LaunchedNoWindow,
    /// <summary>Could not start the item (missing file, program not found, ...).</summary>
    LaunchFailed,
    /// <summary>Found the window but Windows or the app refused the requested placement.</summary>
    PlaceDenied,
    /// <summary>Deliberately not started; the detail says why (e.g. the browser is already running).</summary>
    Skipped,
}

public sealed record ItemResult(string ItemId, string Name, ItemOutcome Outcome, string? Detail = null);

public sealed record RestoreReport(IReadOnlyList<ItemResult> Items, TimeSpan Elapsed)
{
    public IReadOnlyList<FlowDesk.Core.Contexts.ContextNote> Context { get; init; } = [];
    public IReadOnlyList<string> PlacementNotes { get; init; } = [];
    public int Placed => Items.Count(i => i.Outcome is ItemOutcome.Reused or ItemOutcome.Launched);
    public bool AllPlaced => Placed == Items.Count;
}

public sealed class RestoreOptions
{
    /// <summary>Use windows that are already open instead of launching a second copy.</summary>
    public bool ReuseOpenWindows { get; init; } = true;
    /// <summary>How long to wait for launched items to show a window.</summary>
    public TimeSpan LaunchTimeout { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>Apps often move themselves right after opening; re-place windows this long after placing them.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(1200);
    /// <summary>Bring the workspace's top window to the foreground at the end.</summary>
    public bool Activate { get; init; } = true;
    /// <summary>Placements to use instead of each item's saved window (session snapshot); missing ids fall back to the saved one.</summary>
    public IReadOnlyDictionary<string, SavedWindow>? Overrides { get; init; }
}

/// <summary>
/// Opens a workspace: reuses or launches every item, waits for its window, and puts each
/// window back where it was saved. Safe to call from a background thread; never blocks on a hung app.
/// </summary>
public sealed class WorkspaceRestorer(IWindowSystem windows, IAppLauncher launcher, SessionTracker tracker,
    Func<TimeSpan, CancellationToken, Task>? delay = null, Func<string?>? defaultBrowser = null,
    IVirtualDesktops? desktops = null, RoamingWindows? roaming = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly Func<string?> _defaultBrowser = defaultBrowser ?? ShellLauncher.DefaultBrowserExe;
    public void StopRoaming() => roaming?.Stop();

    /// <summary>
    /// Refreshes desktop following after the active workspace's plan was edited. Placements are
    /// updated, apps turned Off stop following (FlowDesk-owned pins are released, user pins kept),
    /// and apps turned On start following an already open window. No launch or desktop switch.
    /// </summary>
    public void RefreshRoaming(Workspace workspace)
    {
        if (roaming is null) return;
        var groups = roaming.Available
            ? RoamingWindows.Groups(workspace).Where(g => roaming.ShouldUseOne(g)).ToList() : [];
        var active = groups.Select(g => RoamingWindows.Identity(g[0])!).ToHashSet(StringComparer.Ordinal);
        roaming.StopExcept(active);
        if (!roaming.Available) return;
        var monitors = windows.GetMonitors();
        int? available = desktops?.GetCount();
        foreach (var group in groups)
        {
            string identity = RoamingWindows.Identity(group[0])!;
            var placements = ZonePlacements(workspace, group, monitors, available);
            if (roaming.IsWatching(identity)) { roaming.Update(identity, placements); continue; }
            var window = group.Select(i => tracker.Live(windows, workspace.Id, i.Id)).FirstOrDefault(w => w is not null);
            if (window is not null) roaming.Start(window, placements, identity);
        }
    }

    private static Dictionary<int, SavedWindow> ZonePlacements(Workspace workspace, IReadOnlyList<WorkspaceItem> group,
        IReadOnlyList<MonitorInfo> monitors, int? available)
    {
        var result = new Dictionary<int, SavedWindow>();
        var zones = group.Where(i => i.Window?.Zone is not null).Select(i => i.Window!.Zone!).ToList();
        if (zones.Count == 0) return result;
        var fold = MonitorFold.Map(workspace.Desktops, monitors, zones);
        foreach (var item in group)
        {
            if (item.Window?.Zone is not { } zone) continue;
            if (fold.Zones.FirstOrDefault(z => z.Source == zone) is not { } target) continue;
            var saved = FromZone(item, target);
            if (available is > 0 && saved.DesktopIndex >= available)
                saved.DesktopIndex = Math.Max(0, available.Value - 1);
            result[saved.DesktopIndex ?? 0] = saved;
        }
        return result;
    }

    public async Task<RestoreReport> RestoreAsync(Workspace ws, RestoreOptions? options = null,
        IProgress<ItemResult>? progress = null, CancellationToken ct = default)
    {
        roaming?.Stop();
        var createdDesktops = new List<int>();
        try { return await RestoreCoreAsync(ws, options, progress, ct, createdDesktops).ConfigureAwait(false); }
        catch { roaming?.Stop(); RemoveEmptyCreatedDesktops(createdDesktops); throw; }
    }

    private async Task<RestoreReport> RestoreCoreAsync(Workspace ws, RestoreOptions? options,
        IProgress<ItemResult>? progress, CancellationToken ct, List<int> createdDesktops)
    {
        ct.ThrowIfCancellationRequested();
        var opt = options ?? new RestoreOptions();
        var started = DateTime.UtcNow;
        var results = new Dictionary<string, ItemResult>();
        var matched = new Dictionary<string, WindowInfo>();
        var claimed = new HashSet<long>();
        var specs = new Dictionary<string, MatchSpec>();
        var websiteIds = ws.Items.Where(i => i.Kind == ItemKind.Website).Select(i => i.Id).ToHashSet();
        var deferredBrowserReports = new HashSet<string>();
        bool desktopCreationAttempted = false; // one side-effect budget shared by every item/settle pass in this restore
        string? browser = null;
        var placementNotes = new List<string>();
        var groups = roaming is null ? [] : RoamingWindows.Groups(ws);
        if (groups.Count > 0 && roaming?.Available != true)
            placementNotes.Add("One window across desktops is unavailable: this desktop DLL is missing pinning functions. Use a newer VirtualDesktopAccessor.dll.");
        var activeGroups = groups.Where(g => roaming!.Available && roaming.ShouldUseOne(g)).ToList();
        var roamingIds = activeGroups.SelectMany(g => g).Select(i => i.Id).ToHashSet();
        var followers = activeGroups.SelectMany(g => g.Skip(1)).Select(i => i.Id).ToHashSet();
        var restoreItems = ws.Items.Where(i => !followers.Contains(i.Id)).ToList();
        var successfulLaunches = new HashSet<string>();
        var observed = new Dictionary<string, HashSet<long>>();
        var zonePlacements = new Dictionary<string, SavedWindow>();
        // Only new zone workspaces opt into multi-desktop creation. Legacy restores retain their
        // one-adjacent-desktop budget and identity behavior, including session overrides.
        var zoneItems = ws.Items.Where(i => i.Window?.Zone is not null
            && (roamingIds.Contains(i.Id) || opt.Overrides is null || !opt.Overrides.ContainsKey(i.Id))).ToList();
        if (zoneItems.Count > 0)
        {
            var liveMonitors = windows.GetMonitors();
            var fold = MonitorFold.Map(ws.Desktops, liveMonitors, zoneItems.Select(i => i.Window!.Zone!).ToList());
            placementNotes.AddRange(fold.Notes);
            int maxDesktop = Math.Clamp(zoneItems.Max(i => i.Window!.Zone!.DesktopIndex), 0, WorkspaceLimits.MaxDesktopIndex);
            int? available = desktops?.IsAvailable == true ? desktops.GetCount() : null;
            // Persisted input is untrusted: create only the missing desktops up to the highest zone,
            // never more than this open may need and never more than the small workspace limit.
            if (available is > 0 && maxDesktop >= available)
            {
                var timer = Stopwatch.StartNew();
                int remaining = Math.Min(maxDesktop + 1 - available.Value, WorkspaceLimits.MaxCreatedDesktops);
                while (remaining > 0 && timer.Elapsed < opt.LaunchTimeout)
                {
                    ct.ThrowIfCancellationRequested();
                    int beforeCount = available.Value;
                    if (desktops!.Create() is not { } next || next != beforeCount + 1
                        || desktops.GetCount() != next) break;
                    available = next;
                    createdDesktops.Add(next - 1);
                    remaining--;
                }
            }
            foreach (var item in zoneItems)
            {
                var zone = item.Window!.Zone!;
                var target = fold.Zones.FirstOrDefault(z => z.Source == zone);
                if (target is null) continue;
                var saved = FromZone(item, target);
                if (available is > 0 && saved.DesktopIndex >= available)
                {
                    saved.DesktopIndex = available - 1;
                    string note = $"Desktop {zone.DesktopIndex + 1} could not be created: {item.Name} moved to Desktop {available}.";
                    if (!placementNotes.Contains(note)) placementNotes.Add(note);
                }
                zonePlacements[item.Id] = saved;
            }
        }

        void Report(WorkspaceItem item, ItemOutcome o, string? detail = null)
        {
            string? browserExe = item.App?.ExePath is { Length: > 0 } exe ? exe
                : item.Kind == ItemKind.Website ? browser : null;
            if (o is ItemOutcome.Launched or ItemOutcome.LaunchedNoWindow or ItemOutcome.PlaceDenied
                && ShellLauncher.IsBrowser(browserExe)
                && BrowserSession.ProfileArgs(browserExe, item.App?.Arguments) is null)
                detail = "Opened your default browser profile" + (detail is null ? "" : ". " + detail);
            var r = new ItemResult(item.Id, item.Name, o, detail);
            results[item.Id] = r;
            // A browser can accept SetWindowPos and then impose other bounds. Publish its final
            // completion only after verification, so progress never counts one item twice.
            if (o == ItemOutcome.Pending || !deferredBrowserReports.Contains(item.Id)) progress?.Report(r);
        }

        SavedWindow? RawPlacement(WorkspaceItem item) =>
            roamingIds.Contains(item.Id) && zonePlacements.TryGetValue(item.Id, out var roamingZone) ? roamingZone
            : opt.Overrides is not null && opt.Overrides.TryGetValue(item.Id, out var s) ? s
            : zonePlacements.TryGetValue(item.Id, out var z) ? z : item.Window;
        // Opening a workspace brings its windows up. A Minimized placement that is not the editor's explicit
        // "Start minimized" was captured from a passing minimize (older autosave/snapshot data): open normal.
        var comesUp = new Dictionary<SavedWindow, SavedWindow>(ReferenceEqualityComparer.Instance);
        SavedWindow? Placement(WorkspaceItem item)
        {
            var raw = RawPlacement(item);
            if (raw is not { Show: WindowShow.Minimized } || WorkspaceCapture.StartsMinimized(item.Window)) return raw;
            if (!comesUp.TryGetValue(raw, out var up)) { up = raw.Clone(); up.Show = WindowShow.Normal; comesUp[raw] = up; }
            return up;
        }
        string? DesktopFailure(WindowInfo w, SavedWindow saved) => RestoreDesktop(w, saved, opt.LaunchTimeout, ct,
            ref desktopCreationAttempted, createdDesktops);
        void PlaceItem(WorkspaceItem item, WindowInfo w, bool launched)
        {
            if (roamingIds.Contains(item.Id)) Report(item, launched ? ItemOutcome.Launched : ItemOutcome.Reused, "One window across desktops");
            else PlaceOne(item, w, Placement, Report, launched, DesktopFailure);
        }

        bool IsBrowserItem(WorkspaceItem item) => item.Kind is ItemKind.App or ItemKind.Website
            && ShellLauncher.IsBrowser(item.App?.ExePath is { Length: > 0 } exe ? exe
                : item.Kind == ItemKind.Website ? browser : null);

        foreach (var item in ws.Items)
        {
            if (item.Kind == ItemKind.Website) browser ??= item.App?.ExePath is { Length: > 0 } p ? p : _defaultBrowser();
            specs[item.Id] = MatchSpec.For(item, item.Kind == ItemKind.Website ? (item.App?.ExePath is { Length: > 0 } p2 ? p2 : browser) : null);
        }

        // 1. Windows this workspace already owns in this session.
        foreach (var item in restoreItems)
            if (tracker.Live(windows, ws.Id, item.Id) is { } live && claimed.Add(live.Handle))
                matched[item.Id] = live;

        // 2. Other open windows that fit (not for websites: an existing browser window holds other tabs).
        var itemsById = ws.Items.ToDictionary(i => i.Id);
        IReadOnlyList<MonitorInfo>? monitors = null;
        var open = windows.GetAllAppWindows().Where(w => w.ProcessId != windows.OwnProcessId).ToList();
        void Observe(IEnumerable<WindowInfo> list)
        {
            foreach (var g in groups)
            {
                string key = RoamingWindows.Identity(g[0])!;
                if (!observed.TryGetValue(key, out var handles)) observed[key] = handles = [];
                var spec = MatchSpec.For(g[0]) with { Title = null };
                handles.UnionWith(list.Where(w => WindowMatcher.Score(w, spec) >= WindowMatcher.Threshold).Select(w => w.Handle));
            }
        }
        Observe(open);
        if (opt.ReuseOpenWindows)
        {
            var candidates = restoreItems.Where(i => !matched.ContainsKey(i.Id) && i.Kind != ItemKind.Website)
                                     .Select(i => (i.Id, specs[i.Id])).ToList();
            if (candidates.Count > 0) monitors ??= windows.GetMonitors();
            // Prefer an unowned window even over a better title match owned by another workspace.
            // A positive bonus preserves the threshold for a shared single-instance window fallback;
            // placement proximity breaks same-desktop same-title ties before z-order.
            foreach (var (id, w) in WindowMatcher.Assign(candidates, open, claimed,
                bonus: (id, w) => (tracker.IsBoundToOtherWorkspace(ws.Id, w) ? 0 : 1000)
                    + WindowMatcher.DesktopPreference(w, Placement(itemsById[id])),
                // Another workspace's window of the same program but a different item (other arguments) is
                // not shared: start this item's own window instead of pulling that one away (live check).
                allowed: (id, w) => !tracker.IsBoundToOtherLaunch(ws.Id, w, SessionTracker.LaunchIdentity(itemsById[id])),
                tieBreaker: (id, w) => WindowMatcher.PlacementPreference(w, Placement(itemsById[id]), monitors)))
            {
                matched[id] = w;
                claimed.Add(w.Handle);
            }
        }
        foreach (var item in ws.Items.Where(i => matched.ContainsKey(i.Id)))
            Report(item, ItemOutcome.Pending, "Using the open window");

        // 3. Launch the rest, then wait for their windows.
        var before = open.Select(w => w.Handle).ToHashSet();
        var pending = new List<WorkspaceItem>();
        // Browser session restore: ONE launch per browser profile brings back all its windows; the other items of
        // that profile just wait for its NEW windows. Title matches take priority over ordered fallback.
        var launchedSessions = new Dictionary<string, string?>(); // launch key -> launch error (null = started)
        foreach (var item in restoreItems.Where(i => !matched.ContainsKey(i.Id)))
        {
            ct.ThrowIfCancellationRequested();
            if (IsBrowserItem(item)) deferredBrowserReports.Add(item.Id);
            string? sessionKey = null;
            if (BrowserSession.Applies(item))
            {
                // Already running: a launch would only add an empty window, and the open windows already hold the
                // tabs. Decided from the windows open BEFORE this restore launched anything.
                if (open.Any(w => WindowMatcher.Score(w, specs[item.Id] with { Title = null }) > 0))
                {
                    Report(item, ItemOutcome.Skipped, "The browser is already open, so its open windows keep their tabs");
                    continue;
                }
                sessionKey = BrowserSession.LaunchKey(item.App!);
                if (launchedSessions.TryGetValue(sessionKey, out var sessionError))
                {
                    if (sessionError is not null) { Report(item, ItemOutcome.LaunchFailed, sessionError); continue; }
                    pending.Add(item);
                    Report(item, ItemOutcome.Pending, "Waiting for the browser to reopen its windows");
                    continue;
                }
            }
            var lr = launcher.Launch(item);
            if (sessionKey is not null) launchedSessions[sessionKey] = lr.Ok ? null : lr.Error ?? "Could not start the browser";
            if (!lr.Ok) { Report(item, ItemOutcome.LaunchFailed, lr.Error); continue; }
            successfulLaunches.Add(item.Id);
            if (item.Kind == ItemKind.File && lr.HostExe is { } host && specs[item.Id].ExeName is null or "")
                specs[item.Id] = specs[item.Id] with { ExeName = AppKeys.ExeName(host) };
            pending.Add(item);
            Report(item, ItemOutcome.Pending, "Opening");
        }

        var launchedIds = new HashSet<string>();
        // Counted in polls rather than wall-clock time: deterministic, and a slow machine still gets every poll.
        int maxPolls = Math.Max(1, (int)(opt.LaunchTimeout / opt.PollInterval));
        for (int poll = 1; pending.Count > 0 && poll <= maxPolls; poll++)
        {
            await _delay(opt.PollInterval, ct).ConfigureAwait(false);
            var now = windows.GetAllAppWindows().Where(w => w.ProcessId != windows.OwnProcessId).ToList();
            Observe(now);
            // First half of the wait: only brand-new windows count. Later, an existing unclaimed window may do
            // (single-instance apps that only bring their old window forward).
            bool lateFallback = poll > maxPolls / 2;
            var sessions = pending.Where(BrowserSession.Applies).ToList();
            var assigned = WindowMatcher.Assign(
                sessions.Select(i => (i.Id, specs[i.Id])).ToList(), now, claimed,
                allowed: (id, w) => !before.Contains(w.Handle)
                    && WindowMatcher.TitleSimilarity(w.Title, specs[id].Title) > 0);
            var pollClaimed = new HashSet<long>(claimed);
            pollClaimed.UnionWith(assigned.Values.Select(w => w.Handle));
            // Session restore may be disabled: the profile opens a new-tab window instead. Accept it
            // without a title requirement, but never cross process-profile identity or take an old handle.
            // No launched PID check: Chromium may hand off/relaunch into a different process.
            foreach (var item in sessions.Where(i => !assigned.ContainsKey(i.Id)))
            {
                var spec = specs[item.Id] with { Title = null };
                var w = now.FirstOrDefault(w => !before.Contains(w.Handle) && !pollClaimed.Contains(w.Handle)
                    && WindowMatcher.Score(w, spec) >= WindowMatcher.Threshold);
                if (w is null) continue;
                assigned[item.Id] = w;
                pollClaimed.Add(w.Handle);
            }
            var nonSessions = pending.Where(i => !BrowserSession.Applies(i)).Select(i => (i.Id, specs[i.Id])).ToList();
            if (nonSessions.Count > 0) monitors ??= windows.GetMonitors();
            var others = WindowMatcher.Assign(
                nonSessions, now, pollClaimed,
                bonus: (_, w) => before.Contains(w.Handle) ? 0 : 40,
                // A website's window is one the launch created. An existing browser window holds the user's
                // other tabs (and may belong to another workspace), so never claim it, even late.
                allowed: (id, w) => !before.Contains(w.Handle) || (lateFallback && !websiteIds.Contains(id)),
                tieBreaker: (id, w) => WindowMatcher.PlacementPreference(w, Placement(itemsById[id]), monitors));
            foreach (var (id, w) in others) assigned[id] = w;
            foreach (var (id, w) in assigned)
            {
                matched[id] = w;
                claimed.Add(w.Handle);
                launchedIds.Add(id);
            }
            pending.RemoveAll(i => matched.ContainsKey(i.Id));
            // Place as they arrive, so the user sees progress.
            foreach (var (id, w) in assigned)
                PlaceItem(ws.Items.First(i => i.Id == id), w, launched: true);
            // Half way: a tray app (Discord, Slack) that was already running may only have been signalled by the
            // launch and kept its main window hidden. Show that window once, so the late fallback can place it.
            if (poll == maxPolls / 2)
                foreach (var item in pending.Where(i => i.Kind == ItemKind.App && !IsBrowserItem(i)))
                    if (specs[item.Id].ExeName is { Length: > 0 } exe) windows.ShowHiddenAppWindow(exe);
        }
        // Only a successful additional launch, one observed matching HWND, and a still-live
        // first window can prove reuse. Never infer single-window from a failed launch or timeout alone.
        foreach (var group in groups.Where(g => roaming!.Available && !activeGroups.Contains(g)))
        {
            var bound = group.Where(i => matched.ContainsKey(i.Id)).ToList();
            var waiting = group.Where(i => pending.Contains(i)).ToList();
            string key = RoamingWindows.Identity(group[0])!;
            if (bound.Count != 1 || waiting.Count != group.Count - 1 || waiting.Any(i => !successfulLaunches.Contains(i.Id))
                || observed[key].Count != 1 || windows.Get(matched[bound[0].Id].Handle) is not { } reused
                || !RoamingWindows.Same(matched[bound[0].Id], reused) || roaming!.IsBlocked(reused)) continue;
            roaming.Memory.Observe(key, matched[bound[0].Id], reused, true, false);
            activeGroups.Add(group);
            // Learning can occur while opening a session snapshot. A snapshot of the one HWND
            // cannot describe different desktop zones, so resolve those zones now, not its duplicate rectangles.
            var missingZones = group.Where(i => !zonePlacements.ContainsKey(i.Id)).ToList();
            if (missingZones.Count > 0)
            {
                var fold = MonitorFold.Map(ws.Desktops, windows.GetMonitors(), missingZones.Select(i => i.Window!.Zone!).ToList());
                placementNotes.AddRange(fold.Notes);
                int? count = desktops?.GetCount();
                foreach (var item in missingZones)
                    if (fold.Zones.FirstOrDefault(z => z.Source == item.Window!.Zone) is { } target)
                    {
                        var saved = FromZone(item, target);
                        if (count is > 0 && saved.DesktopIndex >= count) saved.DesktopIndex = count - 1;
                        zonePlacements[item.Id] = saved;
                    }
            }
            foreach (var item in group)
            {
                roamingIds.Add(item.Id); matched[item.Id] = reused;
                pending.Remove(item);
                if (!results.TryGetValue(item.Id, out var previous) || previous.Outcome == ItemOutcome.Pending)
                    Report(item, ItemOutcome.Reused, "The extra launch reused this app's one window");
            }
        }
        foreach (var item in pending)
            Report(item, ItemOutcome.LaunchedNoWindow, "Opened, but its window was not found in time");

        // 4. Place reused windows.
        foreach (var item in restoreItems.Where(i => matched.ContainsKey(i.Id) && !launchedIds.Contains(i.Id) && !roamingIds.Contains(i.Id)))
            PlaceItem(item, matched[item.Id], launched: false);
        foreach (var item in restoreItems.Where(i => matched.ContainsKey(i.Id) && !launchedIds.Contains(i.Id) && roamingIds.Contains(i.Id)))
            if (!results.TryGetValue(item.Id, out var existing) || existing.Outcome == ItemOutcome.Pending)
                Report(item, ItemOutcome.Reused, "One window across desktops");

        // 5. Settle: apps that restore their own size after showing get put back once more.
        // Browsers can resize again after their initial content/profile initialization: give only
        // launched browsers one additional bounded pass, never an ongoing size-enforcement loop.
        if (launchedIds.Count > 0 && opt.SettleDelay > TimeSpan.Zero)
        {
            var browserIds = launchedIds.Where(id => ws.Items.Any(i => i.Id == id
                && ShellLauncher.IsBrowser(i.App?.ExePath ?? (i.Kind == ItemKind.Website ? browser : null)))).ToHashSet();
            for (int pass = 0; pass < (browserIds.Count > 0 ? 2 : 1); pass++)
            {
                await _delay(opt.SettleDelay, ct).ConfigureAwait(false);
                monitors = windows.GetMonitors();
                foreach (var id in pass == 0 ? launchedIds : browserIds)
                {
                    if (roamingIds.Contains(id)) continue;
                    var item = ws.Items.First(i => i.Id == id);
                    // Validate the launched identity again: a closed/recycled handle must not be moved.
                    if (Placement(item) is not { } saved || windows.Get(matched[id].Handle) is not { } cur
                        || cur.ProcessId != matched[id].ProcessId || cur.AppKey != matched[id].AppKey) continue;
                    var target = DisplayMapper.Map(saved, monitors);
                    if (cur.Show != saved.Show || (saved.Show == WindowShow.Normal && !Near(cur.NormalRect, target)))
                    {
                        var settled = PlaceWithDesktop(cur, target, saved, DesktopFailure);
                        if (settled.Outcome != PlaceOutcome.Ok || settled.DesktopFailure is not null)
                        {
                            // Do not publish a second completion event for an already-counted item.
                            // Browser completions are deferred; the final report remains truthful for all.
                            results[id] = new ItemResult(id, item.Name, ItemOutcome.PlaceDenied,
                                settled.DesktopFailure ?? "The app did not accept the settled window placement");
                        }
                    }
                }
            }
        }

        // A bounded verification, not an enforcement loop. A successful native move is not proof
        // that the browser kept it: minimum-size constraints and its own startup bounds can win.
        // Keep the actual window bound, but do not claim it is in place or guess the cause.
        foreach (var item in ws.Items.Where(i => deferredBrowserReports.Contains(i.Id)
                     && launchedIds.Contains(i.Id) && results[i.Id].Outcome == ItemOutcome.Launched))
        {
            if (Placement(item) is not { } saved) continue;
            var original = matched[item.Id];
            var current = windows.Get(original.Handle);
            if (current is null || current.ProcessId != original.ProcessId || current.AppKey != original.AppKey)
            {
                Report(item, ItemOutcome.LaunchedNoWindow, "The browser window closed or was replaced after opening");
                matched.Remove(item.Id); // never bind a closed/recycled handle to this workspace
                continue;
            }
            var target = DisplayMapper.Map(saved, windows.GetMonitors());
            if (current.Show != saved.Show || (saved.Show == WindowShow.Normal && !Near(current.NormalRect, target)))
                Report(item, ItemOutcome.PlaceDenied,
                    $"The browser controls its window size or position: requested {target.Width}x{target.Height} at ({target.X},{target.Y}) ({saved.Show}), " +
                    $"actual {current.NormalRect.Width}x{current.NormalRect.Height} at ({current.NormalRect.X},{current.NormalRect.Y}) ({current.Show}). " +
                    "The browser is open, but the saved placement could not be kept.");
        }
        foreach (var id in deferredBrowserReports)
            if (results.TryGetValue(id, out var final)) progress?.Report(final);

        // 6. Stack in saved order (bottom first) and focus the top one.
        var stack = ws.Items.Where(i => !roamingIds.Contains(i.Id) && matched.ContainsKey(i.Id) && results[i.Id].Outcome is ItemOutcome.Reused or ItemOutcome.Launched)
                            .OrderByDescending(i => Placement(i)?.ZOrder ?? int.MaxValue).ToList();
        foreach (var item in stack)
            if (Placement(item)?.Show != WindowShow.Minimized && CanForeground(matched[item.Id])) windows.BringToFront(matched[item.Id].Handle);
        if (opt.Activate && stack.LastOrDefault(i => Placement(i)?.Show != WindowShow.Minimized && CanForeground(matched[i.Id])) is { } top)
            windows.Activate(matched[top.Id].Handle);

        foreach (var group in activeGroups)
        {
            if (ct.IsCancellationRequested) { roaming?.Stop(); ct.ThrowIfCancellationRequested(); }
            var first = group.FirstOrDefault(i => matched.ContainsKey(i.Id));
            if (first is null)
            {
                foreach (var item in group.Where(i => !results.ContainsKey(i.Id)))
                    Report(item, ItemOutcome.LaunchedNoWindow, "The shared app window could not be opened");
                continue;
            }
            var w = matched[first.Id];
            var placements = group.Where(i => Placement(i) is not null).GroupBy(i => Placement(i)!.DesktopIndex ?? i.Window!.Zone!.DesktopIndex)
                .ToDictionary(g => g.Key, g => Placement(g.First())!);
            var start = roaming!.Start(w, placements, RoamingWindows.Identity(group[0]));
            string? note = start.Detail;
            ItemOutcome outcome = start.Outcome == RoamingStart.Started ? ItemOutcome.Reused : ItemOutcome.PlaceDenied;
            if (start.Outcome == RoamingStart.PinUnknown)
                (outcome, note) = roaming.PlaceCurrent(w, placements);
            if (note is not null) placementNotes.Add(note);
            foreach (var item in group)
            {
                matched[item.Id] = w;
                // Existing completions have already been published; only publish followers once.
                var r = new ItemResult(item.Id, item.Name, outcome,
                    note ?? "One window follows this workspace across desktops");
                if (!results.ContainsKey(item.Id)) progress?.Report(r);
                results[item.Id] = r;
            }
        }
        // A launched roaming app may restore its own bounds after it is shown. Give the one-window app the
        // same one-time settle as normal items: re-place on the current desktop's zone (or minimize), never
        // activating it. The earlier settle pass ran before desktop following started.
        if (roaming is not null && opt.SettleDelay > TimeSpan.Zero)
        {
            var shared = activeGroups.SelectMany(g => g)
                .Where(i => launchedIds.Contains(i.Id) && matched.ContainsKey(i.Id))
                .Select(i => matched[i.Id]).DistinctBy(w => w.Handle).ToList();
            if (shared.Count > 0)
            {
                await _delay(opt.SettleDelay, ct).ConfigureAwait(false);
                foreach (var originally in shared)
                {
                    if (windows.Get(originally.Handle) is { } current
                        && current.ProcessId == originally.ProcessId && current.AppKey == originally.AppKey)
                        roaming.SettleOnce(current);
                }
            }
        }
        ct.ThrowIfCancellationRequested();
        roaming?.StartWatching();

        foreach (var (id, w) in matched)
        {
            // A single-instance window reused from another workspace has one owner: this restore.
            tracker.UnbindFromOtherWorkspaces(ws.Id, w);
            tracker.Bind(ws.Id, itemsById[id], w);
        }

        // Undo desktops this restore created when nothing ended up on them (e.g. their moves failed).
        RemoveEmptyCreatedDesktops(createdDesktops);

        var ordered = ws.Items.Select(i => results.TryGetValue(i.Id, out var r) ? r : new ItemResult(i.Id, i.Name, ItemOutcome.LaunchedNoWindow)).ToList();
        return new RestoreReport(ordered, DateTime.UtcNow - started) { PlacementNotes = placementNotes };
    }

    /// <summary>Removes trailing desktops this open created that no window ended up on; best effort.</summary>
    private void RemoveEmptyCreatedDesktops(List<int> createdDesktops)
    {
        if (desktops is null || createdDesktops.Count == 0) return;
        try
        {
            var allWindows = windows.GetAllAppWindows();
            for (int i = createdDesktops.Count - 1; i >= 0; i--)
            {
                int created = createdDesktops[i];
                if (allWindows.Any(w => (desktops.GetWindowDesktopNumber(w.Handle) ?? w.DesktopIndex) == created)) break;
                int fallback = desktops.GetCurrent() is { } current && current != created ? current : 0;
                desktops.Remove(created, fallback);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* A failed open must not fail harder. */ }
    }

    private void PlaceOne(WorkspaceItem item, WindowInfo w, Func<WorkspaceItem, SavedWindow?> placement,
        Action<WorkspaceItem, ItemOutcome, string?> report, bool launched,
        Func<WindowInfo, SavedWindow, string?> restoreDesktop)
    {
        var ok = launched ? ItemOutcome.Launched : ItemOutcome.Reused;
        if (placement(item) is not { } saved) { report(item, ok, "No saved position"); return; }
        var target = DisplayMapper.Map(saved, windows.GetMonitors());
        var placed = PlaceWithDesktop(w, target, saved, restoreDesktop);
        if (placed.DesktopFailure is { } problem) { report(item, ItemOutcome.PlaceDenied, problem); return; }
        switch (placed.Outcome)
        {
            case PlaceOutcome.Ok: report(item, ok, null); break;
            case PlaceOutcome.AccessDenied: report(item, ItemOutcome.PlaceDenied, "Runs as administrator, so FlowDesk can't move it"); break;
            case PlaceOutcome.WindowGone: report(item, ItemOutcome.LaunchedNoWindow, "The window closed"); break;
            case PlaceOutcome.Failed: report(item, ItemOutcome.PlaceDenied, "The app did not accept the requested window placement"); break;
            default: report(item, ok, "Could not move the window"); break;
        }
    }

    private static SavedWindow FromZone(WorkspaceItem item, FoldedZone target)
    {
        var saved = item.Window!.Clone();
        saved.Rect = ZoneGeometry.Rect(target.Preset, target.ZoneIndex, target.Monitor.WorkArea);
        saved.MonitorDevice = target.Monitor.Device;
        saved.MonitorStableId = target.Monitor.StableId;
        saved.MonitorBounds = target.Monitor.Bounds;
        saved.MonitorWorkArea = target.Monitor.WorkArea;
        saved.DesktopId = null;
        saved.DesktopIndex = Math.Clamp(saved.Zone!.DesktopIndex, 0, WorkspaceLimits.MaxDesktopIndex);
        // Zones are normal windows unless the user explicitly chose minimized.
        if (saved.Show == WindowShow.Maximized) saved.Show = WindowShow.Normal;
        return saved;
    }

    private bool CanForeground(WindowInfo w)
    {
        if (desktops?.GetWindowDesktopNumber(w.Handle) is { } index && desktops.GetCurrent() is { } current)
            return index == current;
        var latest = windows.Get(w.Handle);
        bool? local = desktops?.IsWindowOnCurrent(w.Handle) ?? latest?.IsOnCurrentDesktop ?? w.IsOnCurrentDesktop;
        return local ?? ((latest?.CloakReason ?? w.CloakReason) == 0);
    }

    private sealed class DesktopPlacementResult(PlaceOutcome outcome, string? failure)
    {
        public PlaceOutcome Outcome { get; set; } = outcome;
        public string? DesktopFailure { get; set; } = failure;
    }

    private DesktopPlacementResult PlaceWithDesktop(WindowInfo w, PixelRect target,
        SavedWindow saved, Func<WindowInfo, SavedWindow, string?> restoreDesktop)
    {
        int? stagedFrom = null;
        bool completed = false;
        var desktopTarget = saved;
        var result = new DesktopPlacementResult(PlaceOutcome.Failed, null);
        Exception? interrupted = null;
        DesktopPlacementResult Finish(PlaceOutcome outcome, string? failure)
        { result.Outcome = outcome; result.DesktopFailure = failure; return result; }
        try
        {
            var liveBeforePlace = windows.Get(w.Handle);
            if (liveBeforePlace is null || liveBeforePlace.ProcessId != w.ProcessId || liveBeforePlace.AppKey != w.AppKey)
                return Finish(PlaceOutcome.WindowGone, null);
            w = liveBeforePlace; // state/desktop may have changed since matching; stage from the live state
            // A bound tray app window closed with X is hidden, not minimized: SetWindowPos alone would "place" it
            // and leave it invisible (reported as reused, never seen). Show it first, without activating it.
            if (w.IsHidden && saved.Show != WindowShow.Minimized)
            {
                if (!windows.ShowNoActivate(w.Handle)) return Finish(PlaceOutcome.Failed, null);
                if (windows.Get(w.Handle) is not { } shown || shown.ProcessId != w.ProcessId || shown.AppKey != w.AppKey)
                    return Finish(PlaceOutcome.WindowGone, null);
                w = shown;
            }
            // ShowWindow's restore/maximize commands can activate a foreign-desktop window. For a
            // background state transition, temporarily move the WINDOW through the current desktop,
            // apply its state there, then return it to the saved/original desktop. Never GoTo a desktop.
            // A normal->normal resize uses SWP_NOACTIVATE and needs no staging.
            if (!CanForeground(w) && NeedsBackgroundStaging(w, target, saved.Show))
            {
                const string blocked = "The background window could not be restored safely: ";
                if (desktops?.IsAvailable != true
                    || (desktops.GetWindowDesktopNumber(w.Handle) ?? w.DesktopIndex) is not { } from
                    || desktops.GetCurrent() is not { } current)
                    return Finish(PlaceOutcome.Failed, blocked + "desktop support cannot safely restore its show state without activating another desktop.");
                if (from != current)
                {
                    var actual = windows.Get(w.Handle);
                    if (actual is null || actual.ProcessId != w.ProcessId || actual.AppKey != w.AppKey)
                        return Finish(PlaceOutcome.WindowGone, null);
                    Guid? originalId = desktops.GetWindowDesktopId(w.Handle) ?? actual.DesktopId;
                    if ((saved.DesktopIndex is null && (saved.DesktopId is null || saved.DesktopId == Guid.Empty))
                        || (saved.DesktopId is { } id && id != Guid.Empty && originalId == id))
                    {
                        desktopTarget = saved.Clone();
                        desktopTarget.DesktopIndex = from;
                        desktopTarget.DesktopId = originalId;
                    }
                    stagedFrom = from;
                    if (!desktops.MoveWindow(w.Handle, current) || desktops.GetWindowDesktopNumber(w.Handle) != current)
                        return Finish(PlaceOutcome.Failed, blocked + "Windows could not prepare the window on the current desktop.");
                    if (desktops.GetCurrent() != current)
                        return Finish(PlaceOutcome.Failed, blocked + "the selected desktop changed while the window was being prepared.");
                }
            }
            // A zone rect is a VISIBLE-frame rect; an iconic window is measured again after it is placed.
            var outcome = saved.Zone is not null
                ? ZoneFrame.PlaceVisible(windows, w, target, saved.Show, (handle, rect, show) => windows.Place(handle, rect, show))
                : windows.Place(w.Handle, target, saved.Show);
            if (outcome != PlaceOutcome.Ok) return Finish(outcome, null);
            string? failure = restoreDesktop(w, desktopTarget);
            completed = failure is null;
            return Finish(outcome, failure);
        }
        catch (Exception ex) { interrupted = ex; throw; }
        finally
        {
            // Failed/cancelled restoration must not strand an originally background window here.
            if (!completed && stagedFrom is { } original && windows.Get(w.Handle) is { } live
                && live.ProcessId == w.ProcessId && live.AppKey == w.AppKey)
            {
                if (desktops?.MoveWindow(w.Handle, original) != true || desktops.GetWindowDesktopNumber(w.Handle) != original)
                {
                    const string warning = "Returning the staged window to its original desktop failed or could not be verified.";
                    result.Outcome = PlaceOutcome.Failed;
                    result.DesktopFailure = (result.DesktopFailure ?? "The window placement did not complete.") + " " + warning;
                    if (interrupted is not null) throw new InvalidOperationException(warning, interrupted);
                }
            }
        }
    }

    private bool NeedsBackgroundStaging(WindowInfo window, PixelRect target, WindowShow desired)
    {
        if (window.Show == WindowShow.Normal && desired is WindowShow.Normal or WindowShow.Minimized) return false;
        if (window.Show == WindowShow.Minimized && desired == WindowShow.Minimized) return false;
        if (window.Show == WindowShow.Maximized && desired == WindowShow.Maximized)
        {
            // The native placer already treats max-on-the-target-monitor as a no-op. Avoid bringing
            // an already-correct background window here just to discover that nothing needs changing.
            var monitor = windows.GetMonitors().FirstOrDefault(m => m.Device == window.MonitorDevice);
            if (monitor is not null && target.X >= monitor.Bounds.X && target.Y >= monitor.Bounds.Y
                && target.Right <= monitor.Bounds.Right && target.Bottom <= monitor.Bounds.Bottom) return false;
        }
        return true;
    }

    private string? RestoreDesktop(WindowInfo original, SavedWindow saved, TimeSpan createTimeout, CancellationToken ct,
        ref bool creationAttempted, List<int> createdDesktops)
    {
        if (saved.DesktopIndex is null && (saved.DesktopId is null || saved.DesktopId == Guid.Empty)) return null;
        const string prefix = "The window was placed, but its saved desktop could not be restored: ";
        var w = windows.Get(original.Handle);
        if (w is null || w.ProcessId != original.ProcessId || w.AppKey != original.AppKey)
            return prefix + "the window closed or its identity changed.";
        int? actualIndex = desktops?.GetWindowDesktopNumber(w.Handle) ?? w.DesktopIndex;
        Guid? actualId = desktops?.GetWindowDesktopId(w.Handle) ?? w.DesktopId;
        if (saved.DesktopId is { } id && id != Guid.Empty && actualId == id) return null;
        if (saved.DesktopIndex is not { } target)
            return prefix + "only a desktop identity is known; this backend cannot select it by number.";
        if (target < 0) return prefix + "the saved desktop number is invalid.";
        if (actualIndex == target) return null;
        if (desktops?.IsAvailable != true)
        {
            // Without the desktop backend the live desktop number is unknown; desktop 0 is the only one.
            // Zone items always carry a desktop index (0 for the first desktop), which must not fail.
            if (target == 0 && actualIndex is null) return null;
            return prefix + "desktop moves are unavailable (the desktop DLL is missing or incompatible); the window stays on its current desktop.";
        }
        if (desktops.GetCount() is not { } count || count < 1) return prefix + "the desktop list is unavailable.";
        // Restore may recover one missing adjacent desktop, never fill a gap or create one per item.
        // Existing desktops (including the one another item just created) do not consume the budget.
        if (target > count || (target == count && creationAttempted))
            return prefix + $"Desktop {(long)target + 1} does not exist (you have {count}); the window stays on its current desktop. " +
                "Add desktops in Task View to restore it there.";
        if (target == count)
        {
            var timer = Stopwatch.StartNew();
            ct.ThrowIfCancellationRequested();
            if (timer.Elapsed >= createTimeout) return prefix + "creating the missing desktop timed out.";
            creationAttempted = true;
            int? next = desktops.Create();
            if (next is null || next <= count) return prefix + "Windows could not create a missing desktop.";
            createdDesktops.Add(target);
            if (timer.Elapsed >= createTimeout) return prefix + "creating the missing desktop timed out.";
        }
        ct.ThrowIfCancellationRequested();
        if (!desktops.MoveWindow(w.Handle, target)) return prefix + "Windows refused the desktop move.";
        if (desktops.GetWindowDesktopNumber(w.Handle) != target)
            return prefix + "the requested desktop move could not be verified.";
        // Never call GoTo: restore must not change the user's selected desktop.
        return null;
    }

    private static bool Near(PixelRect a, PixelRect b, int tol = 8) =>
        Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol &&
        Math.Abs(a.Width - b.Width) <= tol && Math.Abs(a.Height - b.Height) <= tol;
}
