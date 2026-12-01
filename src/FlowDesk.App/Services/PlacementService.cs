using System.Runtime.InteropServices;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using FlowDesk.Core.Placement;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.Services;

/// <summary>
/// Applies the user's placement rules to new top-level windows. The OWNER window behaviour lives in
/// <see cref="PlacementEligibility"/>; this service only collects OS facts, settles once and calls ZoneFrame.
/// </summary>
public sealed class PlacementService : IDisposable
{
    private static readonly TimeSpan SettleStep = TimeSpan.FromMilliseconds(100);
    private const int SettleAttempts = 10;
    private readonly IWindowSystem windows;
    private readonly SessionTracker tracker;
    private readonly Func<IReadOnlyList<Workspace>> workspaces;
    private readonly FocusWatcher focus;
    private readonly Action<string> diagnostic;
    private readonly PlacementLedger ledger = new();
    private readonly HashSet<long> loggedHandles = [];
    private readonly object rulesGate = new();
    private PlacementRule[] rules = [];
    private WindowShowHook? hook;
    private bool disposed;

    public PlacementService(IWindowSystem windows, SessionTracker tracker, Func<IReadOnlyList<Workspace>> workspaces,
        FocusWatcher focus, Action<string> diagnostic)
    {
        this.windows = windows;
        this.tracker = tracker;
        this.workspaces = workspaces;
        this.focus = focus;
        this.diagnostic = diagnostic;
    }

    public void SetRules(IEnumerable<PlacementRule>? source)
    {
        var next = (source ?? []).Where(r => r is not null).Select(r => r.Clone()).ToArray();
        lock (rulesGate) rules = next;
    }

    private PlacementRule[] Snapshot() { lock (rulesGate) return rules.ToArray(); }

    public void Start()
    {
        if (disposed || hook is not null) return;
        hook = new WindowShowHook(OnWindowEvent);
        hook.Start();
    }

    private void OnWindowEvent(long handle, bool destroyed)
    {
        if (disposed) return;
        // A destroyed HWND may be reused by a completely different window; it is no longer "already placed".
        if (destroyed)
        {
            ledger.Forget(handle);
            lock (loggedHandles) loggedHandles.Remove(handle);
            return;
        }
        var snapshot = Snapshot();
        if (snapshot.Length == 0) return;
        _ = Task.Run(() => TryHandleAsync(handle, snapshot, settle: true));
    }

    /// <summary>Places the app's current windows once; returns how many placements Windows accepted.</summary>
    public async Task<int> ApplyNowAsync(PlacementRule rule, CancellationToken token = default)
    {
        var snapshot = Snapshot();
        int index = Array.FindIndex(snapshot, r => SameRule(r, rule));
        var active = index >= 0 ? snapshot[index] : rule.Clone();
        if (!active.Enabled) return 0;
        var monitors = windows.GetMonitors();
        var managed = ManagedHandles();
        int placed = 0;
        foreach (var window in windows.GetAppWindows())
        {
            token.ThrowIfCancellationRequested();
            if (!string.Equals(window.AppKey, active.AppKey, StringComparison.OrdinalIgnoreCase)) continue;
            var result = await ApplyAsync(active, Math.Max(0, index), window.Handle, monitors, managed,
                settle: false, force: true, token: token);
            if (result.Outcome is PlaceOutcome.Ok) placed++;
            LogFinal(window.Handle, result, once: false);
        }
        return placed;
    }

    private async Task TryHandleAsync(long handle, PlacementRule[] snapshot, bool settle)
    {
        if (disposed) return;
        var window = windows.Get(handle);
        if (window is null) return;
        var matching = snapshot.Where(r => r.Enabled &&
            string.Equals(r.AppKey, window.AppKey, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matching.Length == 0) return;
        var monitors = windows.GetMonitors();
        var managed = ManagedHandles();
        var final = new ApplyResult(0, null, PlacementSkip.None);
        foreach (var rule in matching)
        {
            int index = Array.FindIndex(snapshot, r => ReferenceEquals(r, rule));
            final = await ApplyAsync(rule, index, handle, monitors, managed, settle, force: false, token: CancellationToken.None);
            if (final.Outcome is PlaceOutcome.Ok or PlaceOutcome.AccessDenied or PlaceOutcome.Failed) break;
        }
        LogFinal(handle, final, once: true);
    }

    private readonly record struct ApplyResult(int RuleIndex, PlaceOutcome? Outcome, PlacementSkip Skip);

    /// <summary>None means no rule monitor was usable or the window was not ready; the caller may try another rule.</summary>
    private async Task<ApplyResult> ApplyAsync(PlacementRule rule, int index, long handle,
        IReadOnlyList<MonitorInfo> monitors, HashSet<long> managed, bool settle, bool force, CancellationToken token)
    {
        ledger.Prune(windows.IsAlive);
        for (int attempt = 0; ; attempt++)
        {
            var window = windows.Get(handle);
            if (window is null) return new(index, null, PlacementSkip.None);
            var facts = Facts(window, managed, force);
            var monitor = PlacementMonitor.Resolve(rule, monitors);
            var skip = PlacementEligibility.Check(rule, facts, monitor, force);
            if (skip == PlacementSkip.None)
            {
                if (disposed) return new(index, null, PlacementSkip.None);
                if (!force && !ledger.TryMark(handle)) return new(index, null, PlacementSkip.AlreadyPlaced);
                if (force) ledger.TryMark(handle);
                var live = windows.Get(handle);
                if (live is null) { ledger.Forget(handle); return new(index, null, PlacementSkip.None); }
                var rect = PlacementZones.Rect(rule.Zone, monitor!.WorkArea);
                var outcome = ZoneFrame.PlaceVisible(windows, live, rect, WindowShow.Normal,
                    (h, target, show) => windows.PlaceNoActivate(h, target, show));
                if (outcome == PlaceOutcome.Ok) return new(index, outcome, PlacementSkip.None);
                ledger.Forget(handle);
                return new(index, outcome, PlacementSkip.None);
            }
            if (settle && attempt < SettleAttempts &&
                skip is PlacementSkip.NotVisible or PlacementSkip.Minimized or PlacementSkip.NoTitle)
            {
                try { await Task.Delay(SettleStep, token); }
                catch (OperationCanceledException) { return new(index, null, PlacementSkip.None); }
                continue;
            }
            return new(index, null, skip);
        }
    }

    /// <summary>One line per window handle on the automatic path; structural child/popup skips never log.</summary>
    private void LogFinal(long handle, ApplyResult result, bool once)
    {
        if (result.Outcome is null && !IsLoggable(result.Skip)) return;
        if (once)
        {
            lock (loggedHandles)
            {
                if (loggedHandles.Count >= 512) loggedHandles.Clear();
                if (!loggedHandles.Add(handle)) return;
            }
        }
        string text = result.Outcome switch
        {
            PlaceOutcome.Ok => "placed",
            { } outcome => outcome.ToString(),
            null => result.Skip.ToString(),
        };
        Log(result.RuleIndex, text);
    }

    private static bool IsLoggable(PlacementSkip skip) => skip is not (
        PlacementSkip.None or PlacementSkip.ChildWindow or PlacementSkip.ToolWindow or
        PlacementSkip.OwnedWindow or PlacementSkip.Dialog or PlacementSkip.NotVisible or PlacementSkip.NoTitle);

    private PlacementWindowFacts Facts(WindowInfo window, HashSet<long> managed, bool force)
    {
        nint h = (nint)window.Handle;
        long style = GetWindowLongPtr(h, GWL_STYLE);
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE);
        nint owner = GetWindow(h, GW_OWNER);
        return new PlacementWindowFacts(
            Handle: window.Handle,
            ProcessId: window.ProcessId,
            AppKey: window.AppKey,
            Title: window.Title,
            ClassName: window.ClassName,
            IsVisible: IsWindowVisible(h),
            IsChild: (style & WS_CHILD) != 0,
            HasOwner: owner != 0 && owner != h,
            IsToolWindow: (ex & WS_EX_TOOLWINDOW) != 0,
            IsMinimized: IsIconic(h),
            IsDialog: string.Equals(window.ClassName, "#32770", StringComparison.OrdinalIgnoreCase),
            ManagedByWorkspace: managed.Contains(window.Handle),
            FocusBlocked: focus.BlocksRoaming(window),
            AlreadyPlaced: !force && ledger.Contains(window.Handle));
    }

    private HashSet<long> ManagedHandles()
    {
        var result = new HashSet<long>();
        foreach (var workspace in workspaces().ToArray())
            foreach (long handle in tracker.HandlesOf(workspace.Id)) result.Add(handle);
        return result;
    }

    private static bool SameRule(PlacementRule a, PlacementRule b) =>
        string.Equals(a.AppKey, b.AppKey, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.MonitorId, b.MonitorId, StringComparison.OrdinalIgnoreCase) &&
        a.MonitorIndex == b.MonitorIndex && a.Zone == b.Zone;

    private void Log(int index, string result)
    {
        // Rule index and result only: never app names, titles or paths.
        try { diagnostic($"placement rule={index} result={result}"); } catch (Exception) { /* diagnostics are optional */ }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ledger.Clear();
        hook?.Dispose();
        hook = null;
    }

    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_CHILD = 0x40000000, WS_EX_TOOLWINDOW = 0x00000080;
    private const uint GW_OWNER = 4;
    [DllImport("user32.dll")] private static extern long GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
}

/// <summary>DESTROY/SHOW on its own message thread: OUTOFCONTEXT | SKIPOWNPROCESS, window objects only.</summary>
internal sealed class WindowShowHook : IDisposable
{
    private const uint EventObjectDestroy = 0x8001, EventObjectShow = 0x8002, WM_QUIT = 0x0012;
    private const uint WineventOutOfContext = 0, WineventSkipOwnProcess = 0x0002;
    private readonly Action<long, bool> changed;
    private readonly ManualResetEventSlim ready = new(false);
    private Thread? thread;
    private WinEventProc? callback;
    private nint hook;
    private volatile uint threadId;
    private volatile bool stopped;

    public WindowShowHook(Action<long, bool> changed) => this.changed = changed;

    public void Start()
    {
        if (thread is not null) return;
        thread = new Thread(Run) { IsBackground = true, Name = "FlowDesk placement hook" };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        threadId = GetCurrentThreadId();
        callback = (_, eventId, hwnd, objectId, childId, _, _) =>
        {
            if (hwnd == 0 || objectId != 0 || childId != 0) return;
            if (eventId != EventObjectShow && eventId != EventObjectDestroy) return;
            try { changed((long)hwnd, eventId == EventObjectDestroy); }
            catch (Exception) { /* never unwind through a native callback */ }
        };
        // Force the thread queue before Dispose can post WM_QUIT; SetWinEventHook does not create one.
        PeekMessageW(out _, 0, 0, 0, 0);
        try
        {
            hook = SetWinEventHook(EventObjectDestroy, EventObjectShow, 0, callback, 0, 0,
                WineventOutOfContext | WineventSkipOwnProcess);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { ready.Set(); return; }
        ready.Set();
        if (hook == 0) return;
        try
        {
            while (!stopped && GetMessageW(out var message, 0, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { /* no hook */ }
        if (hook != 0) { UnhookWinEvent(hook); hook = 0; }
    }

    public void Dispose()
    {
        stopped = true;
        if (hook != 0) { UnhookWinEvent(hook); hook = 0; }
        ready.Wait(TimeSpan.FromSeconds(1));
        if (threadId != 0) PostThreadMessageW(threadId, WM_QUIT, 0, 0);
        try { thread?.Join(TimeSpan.FromSeconds(1)); } catch (Exception) { /* already exited */ }
        thread = null;
    }

    private delegate void WinEventProc(nint hook, uint eventId, nint hwnd, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public POINT point;
        public uint lPrivate;
    }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern bool PostThreadMessageW(uint threadId, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG message, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG message);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG message, nint hwnd, uint min, uint max, uint remove);
}
