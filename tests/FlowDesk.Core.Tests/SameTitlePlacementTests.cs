using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

/// <summary>
/// Same-title windows of the same app on the same desktop must match by saved monitor and placement
/// before z-order, preventing cross-workspace swaps on restore, capture, and startup resume.
/// </summary>
public sealed class SameTitlePlacementTests
{
    private const string NotepadExe = @"C:\WindowsApps\Notepad\Notepad.exe";
    private const string NotepadAumid = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
    private const string NotepadTitle = "Untitled - Notepad";
    private static readonly PixelRect RectA = new(80, 90, 620, 480);
    private static readonly PixelRect RectB = new(960, 120, 680, 520);

    private readonly FakeWindowSystem _sys = new();

    [Fact]
    public async Task Switch_AB_A_after_restart_keeps_same_title_windows_in_own_workspaces_despite_reverse_z_order()
    {
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var capture = new WorkspaceCapture(_sys, tracker, new NoFolders());
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);
        var switcher = new WorkspaceSwitcher(_sys, tracker, capture, restorer);

        // Windows 11 Notepad runs both windows in one process; B's window is frontmost in z-order.
        var winB = AddNotepad(RectB, pid: 76208);
        var winA = AddNotepad(RectA, pid: 76208);

        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(NotepadExe, NotepadTitle, RectA, aumid: NotepadAumid)] };
        var b = new Workspace { Id = "b", Name = "B", Items = [Build.App(NotepadExe, NotepadTitle, RectB, aumid: NotepadAumid)] };

        await switcher.SwitchToAsync(a, null, options: Build.Fast());
        Assert.Equal(winA.Handle, tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);
        Assert.Equal(RectA, _sys.Get(winA.Handle)!.NormalRect);
        Assert.Equal(RectB, _sys.Get(winB.Handle)!.NormalRect);

        await switcher.SwitchToAsync(b, a, options: Build.Fast());
        Assert.Equal(winB.Handle, tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);
        Assert.Contains(winA.Handle, _sys.Minimized);
        Assert.DoesNotContain(winB.Handle, _sys.Minimized);

        await switcher.SwitchToAsync(a, b, options: Build.Fast());
        Assert.Contains(winB.Handle, _sys.Minimized);
        Assert.Equal(WindowShow.Normal, _sys.Get(winA.Handle)!.Show);
        Assert.Equal(RectA, _sys.Get(winA.Handle)!.NormalRect);
    }

    [Fact]
    public async Task Restore_prefers_minimized_window_at_saved_rect_over_frontmost_normal_twin()
    {
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);

        var winB = AddNotepad(RectB, show: WindowShow.Normal);
        var winA = AddNotepad(RectA, show: WindowShow.Minimized);
        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(NotepadExe, NotepadTitle, RectA, WindowShow.Normal, aumid: NotepadAumid)] };

        var report = await restorer.RestoreAsync(a, Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(winA.Handle, tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);
        Assert.Equal(WindowShow.Normal, _sys.Get(winA.Handle)!.Show);
        Assert.Equal(RectB, _sys.Get(winB.Handle)!.NormalRect);
    }

    [Fact]
    public async Task Same_workspace_capture_and_restore_keep_two_same_title_windows_by_position()
    {
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var capture = new WorkspaceCapture(_sys, tracker, new NoFolders());
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);

        var winB = AddNotepad(RectB);
        var winA = AddNotepad(RectA);
        var itemA = Build.App(NotepadExe, NotepadTitle, RectA, aumid: NotepadAumid);
        var itemB = Build.App(NotepadExe, NotepadTitle, RectB, aumid: NotepadAumid);
        var ws = new Workspace { Id = "ws", Items = [itemA, itemB] };

        var snapshot = capture.SnapshotSession(ws);
        Assert.Equal(RectA, snapshot[itemA.Id].Rect);
        Assert.Equal(RectB, snapshot[itemB.Id].Rect);

        await restorer.RestoreAsync(ws, Build.Fast());
        Assert.Equal(winA.Handle, tracker.Live(_sys, "ws", itemA.Id)!.Handle);
        Assert.Equal(winB.Handle, tracker.Live(_sys, "ws", itemB.Id)!.Handle);

        tracker.ForgetWorkspace("ws");
        capture.SaveLayout(ws);
        Assert.Equal(winA.Handle, tracker.Live(_sys, "ws", itemA.Id)!.Handle);
        Assert.Equal(winB.Handle, tracker.Live(_sys, "ws", itemB.Id)!.Handle);
    }

    [Fact]
    public async Task Restore_prefers_matching_monitor_over_closer_coordinates_on_other_monitor()
    {
        _sys.Monitors.Add(new("\\\\.\\DISPLAY2", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1040), false, 96));
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);

        // Frontmost window on DISPLAY2 sits near the monitor seam (X=1930, close to X=1400),
        // while the DISPLAY1 window was nudged to X=100 (further in raw pixels, same monitor).
        var onDisplay2 = AddNotepad(new(1930, 100, 500, 400), monitor: "\\\\.\\DISPLAY2");
        var onDisplay1 = AddNotepad(new(100, 100, 500, 400), monitor: "\\\\.\\DISPLAY1");

        var item = Build.App(NotepadExe, NotepadTitle, new(1400, 100, 500, 400), aumid: NotepadAumid);
        item.Window!.MonitorDevice = "\\\\.\\DISPLAY1";
        var ws = new Workspace { Id = "ws", Items = [item] };

        await restorer.RestoreAsync(ws, Build.Fast());

        Assert.Equal(onDisplay1.Handle, tracker.Live(_sys, "ws", item.Id)!.Handle);
        Assert.Equal("\\\\.\\DISPLAY2", _sys.Get(onDisplay2.Handle)!.MonitorDevice);
    }

    [Fact]
    public async Task Startup_resume_without_autosave_minimizes_outgoing_same_title_window_on_switch()
    {
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var capture = new WorkspaceCapture(_sys, tracker, new NoFolders());
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);
        var switcher = new WorkspaceSwitcher(_sys, tracker, capture, restorer);

        var winB = AddNotepad(RectB, pid: 76208);
        var winA = AddNotepad(RectA, pid: 76208);
        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(NotepadExe, NotepadTitle, RectA, aumid: NotepadAumid)] };
        var b = new Workspace { Id = "b", Name = "B", Items = [Build.App(NotepadExe, NotepadTitle, RectB, aumid: NotepadAumid)] };

        switcher.MarkActive(a.Id);
        // Simulate the user moving A's window slightly before switching to B with autosave disabled.
        var movedA = new PixelRect(120, 110, 620, 480);
        _sys.Place(winA.Handle, movedA, WindowShow.Normal);

        await switcher.SwitchToAsync(b, a, LeaveAction.Minimize, options: Build.Fast());
        Assert.Contains(winA.Handle, _sys.Minimized);
        Assert.DoesNotContain(winB.Handle, _sys.Minimized);
        Assert.Equal(winB.Handle, tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);

        await switcher.SwitchToAsync(a, b, LeaveAction.Minimize, options: Build.Fast());
        Assert.Contains(winB.Handle, _sys.Minimized);
        Assert.Equal(movedA, _sys.Get(winA.Handle)!.NormalRect);
        Assert.Equal(WindowShow.Normal, _sys.Get(winA.Handle)!.Show);
    }

    [Fact]
    public async Task Startup_resume_switch_does_not_minimize_window_bound_to_third_workspace()
    {
        var tracker = new SessionTracker();
        var launcher = new FakeLauncher(_sys);
        var capture = new WorkspaceCapture(_sys, tracker, new NoFolders());
        var restorer = new WorkspaceRestorer(_sys, launcher, tracker, launcher.Delay);
        var switcher = new WorkspaceSwitcher(_sys, tracker, capture, restorer);

        var winC = AddNotepad(RectA);
        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(NotepadExe, NotepadTitle, RectA, aumid: NotepadAumid)] };
        var b = new Workspace { Id = "b", Name = "B", Items = [] };
        var c = new Workspace { Id = "c", Name = "C", Items = [Build.App(NotepadExe, NotepadTitle, RectA, aumid: NotepadAumid)] };
        tracker.Bind(c.Id, c.Items[0].Id, winC);

        switcher.MarkActive(a.Id);
        await switcher.SwitchToAsync(b, a, LeaveAction.Minimize, options: Build.Fast());

        Assert.DoesNotContain(winC.Handle, _sys.Minimized);
    }

    [Fact]
    public void PlacementPreference_orders_monitor_then_rect_distance_then_show_state()
    {
        var saved = new SavedWindow
        {
            Rect = new(100, 100, 600, 400),
            Show = WindowShow.Normal,
            MonitorDevice = "\\\\.\\DISPLAY1",
        };
        var baseWin = new WindowInfo
        {
            Handle = 1, ProcessId = 10, ExePath = NotepadExe, Aumid = NotepadAumid, Title = NotepadTitle,
            ClassName = "Notepad", NormalRect = new(100, 100, 600, 400), Show = WindowShow.Normal, MonitorDevice = "\\\\.\\DISPLAY1",
        };

        long exact = WindowMatcher.PlacementPreference(baseWin, saved);
        long minSameRect = WindowMatcher.PlacementPreference(baseWin with { Show = WindowShow.Minimized }, saved);
        long movedSameMonitor = WindowMatcher.PlacementPreference(baseWin with { NormalRect = new(120, 100, 600, 400) }, saved);
        long otherMonitor = WindowMatcher.PlacementPreference(baseWin with { MonitorDevice = "\\\\.\\DISPLAY2" }, saved);

        Assert.Equal(0, WindowMatcher.PlacementPreference(baseWin, null));
        Assert.Equal(0, WindowMatcher.PlacementPreference(baseWin, new SavedWindow()));
        Assert.True(exact > minSameRect);
        Assert.True(minSameRect > movedSameMonitor);
        Assert.True(movedSameMonitor > otherMonitor);
    }

    private WindowInfo AddNotepad(PixelRect rect, WindowShow show = WindowShow.Normal, int pid = 0, string? monitor = null)
    {
        var w = _sys.Add(NotepadExe, NotepadTitle, cls: "Notepad", show: show, aumid: NotepadAumid, pid: pid);
        int i = _sys.Windows.FindIndex(x => x.Handle == w.Handle);
        _sys.Windows[i] = _sys.Windows[i] with { NormalRect = rect, MonitorDevice = monitor ?? _sys.Monitors[0].Device };
        return _sys.Get(w.Handle)!;
    }

    private sealed class NoFolders : IFolderPathSource
    {
        public IReadOnlyDictionary<long, string> GetOpenFolders() => new Dictionary<long, string>();
    }
}
