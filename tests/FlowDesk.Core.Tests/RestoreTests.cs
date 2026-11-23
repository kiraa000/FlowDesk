using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public class RestoreTests
{
    private readonly FakeWindowSystem _sys = new();
    private readonly SessionTracker _tracker = new();
    private readonly FakeLauncher _launcher;
    private readonly WorkspaceRestorer _restorer;

    public RestoreTests()
    {
        _launcher = new FakeLauncher(_sys);
        _restorer = new WorkspaceRestorer(_sys, _launcher, _tracker, _launcher.Delay, () => @"C:\b\chrome.exe");
    }

    [Fact]
    public async Task Reuses_open_window_and_moves_it_without_launching()
    {
        var w = _sys.Add(@"C:\apps\code.exe", "proj - Visual Studio Code");
        var item = Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(200, 50, 1000, 800));
        var report = await _restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast());

        Assert.Empty(_launcher.Launched);
        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Contains(_sys.Placed, p => p.Handle == w.Handle && p.Rect == new PixelRect(200, 50, 1000, 800));
        Assert.Equal(w.Handle, _sys.Activated);
    }

    [Fact]
    public async Task Packaged_aumid_window_is_restored_through_the_common_place_path_without_a_bypass()
    {
        // The frame is owned by ApplicationFrameHost; WindowInfo.ProcessId/Aumid identify the packaged app.
        // Restore must still call IWindowSystem.Place for it (no AUMID-only launch/leave bypass).
        var frame = _sys.Add(@"C:\Windows\System32\ApplicationFrameHost.exe", "Calculator", "ApplicationFrameWindow",
            show: WindowShow.Minimized, aumid: "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", pid: 7164);
        var item = Build.App("", "Calculator", new(1400, 120, 418, 635), aumid: "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App");

        var report = await _restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast());

        Assert.Empty(_launcher.Launched);
        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Contains(_sys.Placed, p => p.Handle == frame.Handle && p.Rect == new PixelRect(1400, 120, 418, 635)
                                          && p.Show == WindowShow.Normal);
        Assert.Equal(WindowShow.Normal, _sys.Get(frame.Handle)!.Show);
    }

    [Fact]
    public async Task Launches_missing_app_waits_for_its_window_then_places_it()
    {
        var item = Build.App(@"C:\apps\notes.exe", "Notes", new(0, 0, 640, 480));
        _launcher.Behaviour[item.Id] = (@"C:\apps\notes.exe", "Notes", 3);
        var report = await _restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast());

        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        Assert.Single(_sys.Placed);
        Assert.Equal(new PixelRect(0, 0, 640, 480), _sys.Placed[0].Rect);
    }

    [Fact]
    public async Task Reports_failures_and_timeouts_per_item()
    {
        var bad = Build.App(@"C:\gone.exe", "Gone");
        var slow = Build.App(@"C:\apps\slow.exe", "Slow");
        _launcher.Failing.Add(bad.Id);
        _launcher.Behaviour[slow.Id] = (@"C:\apps\slow.exe", "Slow", 999);
        var report = await _restorer.RestoreAsync(new Workspace { Items = [bad, slow] }, Build.Fast(maxPolls: 5));

        Assert.Equal(ItemOutcome.LaunchFailed, report.Items[0].Outcome);
        Assert.Equal("Program not found", report.Items[0].Detail);
        Assert.Equal(ItemOutcome.LaunchedNoWindow, report.Items[1].Outcome);
        Assert.False(report.AllPlaced);
    }

    [Fact]
    public async Task Two_windows_of_one_app_go_to_the_right_items_by_title()
    {
        var a = _sys.Add(@"C:\apps\code.exe", "alpha - Visual Studio Code");
        var b = _sys.Add(@"C:\apps\code.exe", "beta - Visual Studio Code");
        var ia = Build.App(@"C:\apps\code.exe", "alpha - Visual Studio Code", new(0, 0, 500, 500));
        var ib = Build.App(@"C:\apps\code.exe", "beta - Visual Studio Code", new(600, 0, 500, 500));
        await _restorer.RestoreAsync(new Workspace { Items = [ib, ia] }, Build.Fast());

        Assert.Contains(_sys.Placed, p => p.Handle == a.Handle && p.Rect.X == 0);
        Assert.Contains(_sys.Placed, p => p.Handle == b.Handle && p.Rect.X == 600);
    }

    [Fact]
    public async Task Website_never_hijacks_an_existing_browser_window()
    {
        var existing = _sys.Add(@"C:\b\chrome.exe", "Mail - Chrome");
        var site = new WorkspaceItem { Kind = ItemKind.Website, Name = "Docs", Urls = ["https://example.com"], Window = Build.App("x", "Docs").Window };
        _launcher.Behaviour[site.Id] = (@"C:\b\chrome.exe", "Example Domain - Chrome", 2);
        var report = await _restorer.RestoreAsync(new Workspace { Items = [site] }, Build.Fast());

        Assert.Single(_launcher.Launched);
        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        Assert.DoesNotContain(_sys.Placed, p => p.Handle == existing.Handle);
    }

    [Fact]
    public async Task Timed_out_placement_is_reported_denied_and_not_counted_as_placed()
    {
        // A bounded/asynchronous placement that never observed the requested state returns Failed.
        // That is a real placement failure, not success: it must not raise Placed/AllPlaced.
        var w = _sys.Add(@"C:\apps\code.exe", "proj - Visual Studio Code");
        _sys.Failed.Add(w.Handle);
        var item = Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(200, 50, 1000, 800));

        var report = await _restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast());

        Assert.Equal(ItemOutcome.PlaceDenied, report.Items[0].Outcome);
        Assert.Equal("The app did not accept the requested window placement", report.Items[0].Detail);
        Assert.Equal(0, report.Placed);
        Assert.False(report.AllPlaced);
        Assert.DoesNotContain(_sys.Placed, p => p.Handle == w.Handle);
    }

    [Fact]
    public async Task Admin_window_is_reported_not_silently_ignored()
    {
        var w = _sys.Add(@"C:\apps\regedit.exe", "Registry Editor");
        _sys.Denied.Add(w.Handle);
        var report = await _restorer.RestoreAsync(new Workspace { Items = [Build.App(@"C:\apps\regedit.exe", "Registry Editor")] }, Build.Fast());
        Assert.Equal(ItemOutcome.PlaceDenied, report.Items[0].Outcome);
    }

    [Fact]
    public async Task Folder_needs_explorer_window_with_its_name()
    {
        _sys.Add(@"C:\Windows\explorer.exe", "Downloads", "CabinetWClass");
        var target = _sys.Add(@"C:\Windows\explorer.exe", "Projects", "CabinetWClass");
        var folder = new WorkspaceItem { Kind = ItemKind.Folder, Name = "Projects", Path = @"D:\Projects", Window = Build.App("x", "Projects").Window };
        await _restorer.RestoreAsync(new Workspace { Items = [folder] }, Build.Fast());
        Assert.Contains(_sys.Placed, p => p.Handle == target.Handle);
        Assert.Single(_sys.Placed);
    }

    [Fact]
    public async Task Switch_A_B_A_restores_A_as_it_was_left_and_tucks_away_A_only_windows()
    {
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        var code = _sys.Add(@"C:\apps\code.exe", "proj - Visual Studio Code");
        var spotify = _sys.Add(@"C:\apps\spotify.exe", "Spotify");
        var a = new Workspace { Name = "A", Items = [Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(0, 0, 900, 900)), Build.App(@"C:\apps\spotify.exe", "Spotify", new(1000, 0, 600, 600))] };
        var b = new Workspace { Name = "B", Items = [Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(500, 500, 400, 400))] };

        await switcher.SwitchToAsync(a, null, ct: default);
        // The user moves Code while in A.
        _sys.Place(code.Handle, new PixelRect(42, 42, 999, 777), WindowShow.Normal);

        await switcher.SwitchToAsync(b, a);
        Assert.Contains(spotify.Handle, _sys.Minimized);      // A-only window tucked away
        Assert.DoesNotContain(code.Handle, _sys.Minimized);   // shared window just moved
        Assert.Equal(new PixelRect(500, 500, 400, 400), _sys.Get(code.Handle)!.NormalRect);

        await switcher.SwitchToAsync(a, b);
        Assert.Equal(new PixelRect(42, 42, 999, 777), _sys.Get(code.Handle)!.NormalRect); // as left, not as saved
        Assert.Equal(WindowShow.Normal, _sys.Get(spotify.Handle)!.Show);
        Assert.Equal(new PixelRect(1000, 0, 600, 600), _sys.Get(spotify.Handle)!.NormalRect);
    }

    [Fact]
    public async Task Switch_passes_caller_launch_timeout_to_the_restorer()
    {
        var switcher = new WorkspaceSwitcher(_sys, _tracker, new WorkspaceCapture(_sys, _tracker, new NoFolders()), _restorer);
        var slow = Build.App(@"C:\apps\slow.exe", "Slow");
        _launcher.Behaviour[slow.Id] = (@"C:\apps\slow.exe", "Slow", 4); // window appears on poll 4
        var shortWait = await switcher.SwitchToAsync(new Workspace { Items = [slow] }, null,
            options: Build.Fast(maxPolls: 2));
        Assert.Equal(ItemOutcome.LaunchedNoWindow, shortWait.Items[0].Outcome);
    }

    [Fact]
    public void MarkActive_only_sets_the_active_id_and_ClearActive_forgets_it()
    {
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        _tracker.SetSession("a", new Dictionary<string, SavedWindow> { ["item"] = Build.App("x", "x").Window! });

        Assert.Throws<ArgumentException>(() => switcher.MarkActive(" "));
        switcher.MarkActive("a");

        Assert.Equal("a", switcher.ActiveWorkspaceId);
        Assert.NotNull(_tracker.GetSession("a"));
        Assert.Empty(_sys.Placed);
        Assert.Empty(_sys.Minimized);

        switcher.ClearActive();
        Assert.Null(switcher.ActiveWorkspaceId);
        Assert.NotNull(_tracker.GetSession("a"));
    }

    [Fact]
    public async Task MarkActive_makes_a_later_switch_treat_the_stored_workspace_as_previous()
    {
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        var code = _sys.Add(@"C:\apps\code.exe", "proj - Visual Studio Code");
        var spotify = _sys.Add(@"C:\apps\spotify.exe", "Spotify");
        var a = new Workspace
        {
            Id = "a", Name = "A",
            Items =
            [
                Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(0, 0, 900, 900)),
                Build.App(@"C:\apps\spotify.exe", "Spotify", new(1000, 0, 600, 600)),
            ],
        };
        var b = new Workspace
        {
            Id = "b", Name = "B",
            Items = [Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code", new(500, 500, 400, 400))],
        };

        switcher.MarkActive(a.Id);
        Assert.Empty(_sys.Minimized); // marking alone does not touch windows
        capture.LiveWindowsFor(a);    // autosave binds the open windows lazily after startup
        // Mirrors AppViewModels.OpenAsync: the stored active id supplies the previous workspace.
        var previous = new[] { a, b }.First(w => w.Id == switcher.ActiveWorkspaceId);

        await switcher.SwitchToAsync(b, previous, LeaveAction.Minimize);

        Assert.Contains(spotify.Handle, _sys.Minimized);
        Assert.DoesNotContain(code.Handle, _sys.Minimized);
        Assert.Equal("b", switcher.ActiveWorkspaceId);
    }

    [Fact]
    public async Task Switch_AB_A_keeps_identical_title_windows_in_their_own_workspaces()
    {
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        var paintA = _sys.Add(@"C:\apps\mspaint.exe", "Untitled - Paint");
        var paintB = _sys.Add(@"C:\apps\mspaint.exe", "Untitled - Paint");
        var a = new Workspace
        {
            Id = "a", Name = "A",
            Items = [Build.App(@"C:\apps\mspaint.exe", "Untitled - Paint", new(0, 0, 800, 600))],
        };
        var b = new Workspace
        {
            Id = "b", Name = "B",
            Items = [Build.App(@"C:\apps\mspaint.exe", "Untitled - Paint", new(500, 400, 800, 600))],
        };

        await switcher.SwitchToAsync(a, null);
        Assert.Contains(_sys.Placed, p => p.Handle == paintA.Handle && p.Rect == new PixelRect(0, 0, 800, 600));

        await switcher.SwitchToAsync(b, a);
        Assert.Contains(_sys.Placed, p => p.Handle == paintB.Handle && p.Rect == new PixelRect(500, 400, 800, 600));
        Assert.Contains(paintA.Handle, _sys.Minimized); // A's own window is tucked away, not shared

        await switcher.SwitchToAsync(a, b);
        Assert.Contains(paintB.Handle, _sys.Minimized); // B's window, not A's, is minimized on return
        Assert.Equal(WindowShow.Normal, _sys.Get(paintA.Handle)!.Show);
        Assert.Equal(new PixelRect(0, 0, 800, 600), _sys.Get(paintA.Handle)!.NormalRect);
    }

    [Fact]
    public async Task Switch_shared_single_instance_window_is_still_reused_by_both_workspaces()
    {
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        var spotify = _sys.Add(@"C:\apps\spotify.exe", "Spotify");
        var a = new Workspace
        {
            Id = "a", Name = "A",
            Items = [Build.App(@"C:\apps\spotify.exe", "Spotify", new(0, 0, 600, 600))],
        };
        var b = new Workspace
        {
            Id = "b", Name = "B",
            Items = [Build.App(@"C:\apps\spotify.exe", "Spotify", new(1000, 0, 600, 600))],
        };

        await switcher.SwitchToAsync(a, null);
        await switcher.SwitchToAsync(b, a);

        // The only window is bound to A, but B must still use it (no unbound alternative).
        Assert.Empty(_launcher.Launched);
        Assert.Contains(_sys.Placed, p => p.Handle == spotify.Handle && p.Rect == new PixelRect(1000, 0, 600, 600));
        Assert.DoesNotContain(spotify.Handle, _sys.Minimized);
    }

    [Fact]
    public void ForgetWorkspace_clears_ownership_and_session_for_only_that_workspace()
    {
        var window = _sys.Add(@"C:\apps\code.exe", "proj - Visual Studio Code");
        var item = Build.App(@"C:\apps\code.exe", "proj - Visual Studio Code");
        var placement = new Dictionary<string, SavedWindow> { [item.Id] = item.Window! };
        _tracker.Bind("a", item.Id, window);
        _tracker.SetSession("a", placement);
        _tracker.Bind("b", item.Id, window);
        _tracker.SetSession("b", placement);

        _tracker.ForgetWorkspace("a");

        Assert.Null(_tracker.Live(_sys, "a", item.Id));
        Assert.Empty(_tracker.HandlesOf("a"));
        Assert.Null(_tracker.GetSession("a"));
        Assert.NotNull(_tracker.Live(_sys, "b", item.Id));
        Assert.NotNull(_tracker.GetSession("b"));
        Assert.False(_tracker.IsBoundToOtherWorkspace("b", window));
    }

    [Fact]
    public void IsBoundToOtherWorkspace_ignores_a_recycled_handle()
    {
        var tracker = new SessionTracker();
        var old = new WindowInfo
        {
            Handle = 100, ProcessId = 11, ExePath = @"C:\apps\code.exe", Title = "proj - Visual Studio Code",
            ClassName = "Win", NormalRect = new(0, 0, 800, 600), Show = WindowShow.Normal,
        };
        tracker.Bind("a", "item", old);

        Assert.True(tracker.IsBoundToOtherWorkspace("b", old));
        Assert.False(tracker.IsBoundToOtherWorkspace("a", old));
        // Windows recycles handles: a new window with the old handle but another PID must not count.
        Assert.False(tracker.IsBoundToOtherWorkspace("b", old with { ProcessId = 12 }));
        Assert.False(tracker.IsBoundToOtherWorkspace("b", old with { ExePath = @"C:\apps\other.exe" }));
    }

    [Fact]
    public async Task Website_with_no_new_window_never_takes_an_existing_browser_window()
    {
        const string chrome = @"C:\b\chrome.exe";
        var existing = _sys.Add(chrome, "Mail - Chrome");
        _tracker.Bind("other", "other-item", existing);
        var site = new WorkspaceItem
        {
            Kind = ItemKind.Website, Name = "Mail", Urls = ["https://mail.example"],
            Window = new SavedWindow
            {
                Rect = new PixelRect(300, 200, 900, 700), Show = WindowShow.Normal,
                MonitorDevice = "\\\\.\\DISPLAY1", MonitorBounds = new(0, 0, 1920, 1080),
                MonitorWorkArea = new(0, 0, 1920, 1040), Title = "Mail - Chrome",
            },
        };

        // The site's launch never produces a window; the existing Chrome window must stay untouched.
        var report = await _restorer.RestoreAsync(new Workspace { Id = "a", Items = [site] }, Build.Fast());

        Assert.Equal(ItemOutcome.LaunchedNoWindow, report.Items[0].Outcome);
        Assert.Equal(0, report.Placed);
        Assert.DoesNotContain(existing.Handle, _sys.Placed.Select(p => p.Handle));
        Assert.Equal(existing.Handle, _tracker.Live(_sys, "other", "other-item")!.Handle);
    }

    [Fact]
    public async Task Saved_positions_replace_a_stale_session_snapshot()
    {
        const string code = @"C:\apps\code.exe";
        const string title = "proj - Visual Studio Code";
        var live = _sys.Add(code, title);
        var item = Build.App(code, title, new(900, 300, 500, 400));
        var a = new Workspace { Id = "a", Name = "A", Items = [item] };
        _tracker.Bind(a.Id, item.Id, live);
        // Taken when A was left earlier; A's window has since been saved at another position.
        _tracker.SetSession(a.Id, new Dictionary<string, SavedWindow> { [item.Id] = item.Window! });
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);

        // "Save current positions" writes the just-saved layout back into the workspace model.
        a.Items[0].Window = new SavedWindow
        {
            Rect = new PixelRect(40, 20, 640, 480), Show = WindowShow.Normal,
            MonitorDevice = "\\\\.\\DISPLAY1", MonitorBounds = new(0, 0, 1920, 1080),
            MonitorWorkArea = new(0, 0, 1920, 1040), Title = title,
        };
        switcher.RefreshSessionFromLayout(a);

        await switcher.SwitchToAsync(a, new Workspace { Id = "b", Name = "B" });

        Assert.Contains(_sys.Placed, p => p.Handle == live.Handle && p.Rect == new PixelRect(40, 20, 640, 480));
    }

    [Fact]
    public async Task Same_title_windows_are_kept_by_their_saved_position_not_by_z_order()
    {
        const string paint = @"C:\apps\mspaint.exe";
        const string title = "Untitled - Paint";
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        // B's window is frontmost but sits where B was saved; A's own window is behind it.
        var bPaint = _sys.Add(paint, title);
        var aPaint = _sys.Add(paint, title);
        SetRect(bPaint, new PixelRect(500, 400, 800, 600));
        SetRect(aPaint, new PixelRect(0, 0, 800, 600));
        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(paint, title, new(0, 0, 800, 600))] };
        var b = new Workspace { Id = "b", Name = "B", Items = [Build.App(paint, title, new(500, 400, 800, 600))] };

        await switcher.SwitchToAsync(a, null);

        Assert.Equal(aPaint.Handle, _tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);
        Assert.DoesNotContain(bPaint.Handle, _sys.Placed.Select(p => p.Handle));

        await switcher.SwitchToAsync(b, a);

        Assert.Equal(bPaint.Handle, _tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);

        await switcher.SwitchToAsync(a, b);

        Assert.Equal(aPaint.Handle, _tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);
        Assert.Equal(bPaint.Handle, _tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);
    }

    [Fact]
    public async Task A_reused_single_window_moves_ownership_to_the_workspace_that_took_it()
    {
        const string paint = @"C:\apps\mspaint.exe";
        const string title = "Untitled - Paint";
        var capture = new WorkspaceCapture(_sys, _tracker, new NoFolders());
        var switcher = new WorkspaceSwitcher(_sys, _tracker, capture, _restorer);
        var only = _sys.Add(paint, title);
        var a = new Workspace { Id = "a", Name = "A", Items = [Build.App(paint, title, new(0, 0, 800, 600))] };
        var b = new Workspace { Id = "b", Name = "B", Items = [Build.App(paint, title, new(500, 400, 800, 600))] };

        await switcher.SwitchToAsync(a, null);
        Assert.Equal(only.Handle, _tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);

        await switcher.SwitchToAsync(b, a);

        // B had no Paint window of its own, so it reuses A's: only B may own it now.
        Assert.Equal(only.Handle, _tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);
        Assert.Null(_tracker.Live(_sys, "a", a.Items[0].Id));

        // A new Paint window appears while B owns the old one; A must take the unowned one.
        var replacement = _sys.Add(paint, title);
        await switcher.SwitchToAsync(a, b);

        Assert.Equal(replacement.Handle, _tracker.Live(_sys, "a", a.Items[0].Id)!.Handle);
        Assert.Equal(only.Handle, _tracker.Live(_sys, "b", b.Items[0].Id)!.Handle);
    }

    private void SetRect(WindowInfo window, PixelRect rect)
    {
        int i = _sys.Windows.FindIndex(w => w.Handle == window.Handle);
        _sys.Windows[i] = _sys.Windows[i] with { NormalRect = rect };
    }

    private sealed class NoFolders : IFolderPathSource
    {
        public IReadOnlyDictionary<long, string> GetOpenFolders() => new Dictionary<long, string>();
    }
}
