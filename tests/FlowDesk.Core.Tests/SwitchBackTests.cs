using FlowDesk.Core.Capture;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

/// <summary>
/// Teammate report (2026-12-01): "open a workspace, switch to another, switch back: sometimes the apps do not
/// come back to their position or do not come up at all; or an app does not come up because it is already open."
/// Each test is one concrete sequence of user actions that caused it.
/// </summary>
public sealed class SwitchBackTests
{
    private readonly FakeWindowSystem _sys = new();
    private readonly SessionTracker _tracker = new();
    private readonly FakeLauncher _launcher;
    private readonly WorkspaceCapture _capture;
    private readonly WorkspaceSwitcher _switcher;

    public SwitchBackTests()
    {
        _launcher = new FakeLauncher(_sys);
        _capture = new WorkspaceCapture(_sys, _tracker);
        _switcher = new WorkspaceSwitcher(_sys, _tracker, _capture, new WorkspaceRestorer(_sys, _launcher, _tracker, _launcher.Delay));
    }

    private void SetWindow(long handle, Func<WindowInfo, WindowInfo> change)
    {
        int i = _sys.Windows.FindIndex(w => w.Handle == handle);
        _sys.Windows[i] = change(_sys.Windows[i]);
    }

    // Sequence 1: Keep up to date is on, the user minimizes a free window for a moment, autosave runs.
    // Before: the saved layout said Show=Minimized, so every later open / Put back started it minimized.
    [Fact]
    public async Task Autosave_of_a_passing_minimize_does_not_become_the_start_state()
    {
        var window = _sys.Add("editor.exe", "Editor");
        var item = Build.App("editor.exe", "Editor");
        var a = new Workspace { Items = [item] };
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        var placed = _sys.Get(window.Handle)!.NormalRect;

        _sys.Minimize(window.Handle);
        _capture.SaveLayout(a); // what Keep up to date does on its next tick

        Assert.Equal(WindowShow.Normal, item.Window!.Show);
        Assert.Equal(placed, item.Window.Rect);
        await _switcher.SwitchToAsync(a, a, options: Build.Fast()); // Put back
        Assert.Equal(WindowShow.Normal, _sys.Get(window.Handle)!.Show);
    }

    [Fact]
    public void A_minimized_maximized_window_is_saved_as_maximized()
    {
        var window = _sys.Add("editor.exe", "Editor");
        SetWindow(window.Handle, w => w with { Show = WindowShow.Minimized, RestoresMaximized = true });
        var item = Build.App("editor.exe", "Editor");
        var a = new Workspace { Items = [item] };
        _tracker.Bind(a.Id, item.Id, _sys.Get(window.Handle)!);

        _capture.SaveLayout(a);

        Assert.Equal(WindowShow.Maximized, item.Window!.Show);
        Assert.Equal(WindowShow.Maximized, _capture.SnapshotSession(a)[item.Id].Show);
    }

    // Sequence 2: the user minimizes a window in A, switches to B and back to A. The A -> B -> A snapshot
    // replayed Minimized, so the window stayed down although the user opened A to work in it.
    [Fact]
    public async Task A_window_minimized_by_the_user_comes_back_up_on_switch_back_in_its_place()
    {
        var window = _sys.Add("editor.exe", "Editor");
        var item = Build.App("editor.exe", "Editor");
        var a = new Workspace { Items = [item] };
        var b = new Workspace();
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        var moved = new PixelRect(300, 200, 640, 480);
        _sys.Place(window.Handle, moved, WindowShow.Normal); // the user moves it
        _sys.Minimize(window.Handle);                         // and tucks it away

        await _switcher.SwitchToAsync(b, a, options: Build.Fast());
        await _switcher.SwitchToAsync(a, b, options: Build.Fast());

        var live = _sys.Get(window.Handle)!;
        Assert.Equal(WindowShow.Normal, live.Show);
        Assert.Equal(moved, live.NormalRect); // A as it was left, only brought up
        Assert.Empty(_launcher.Launched);
    }

    // Older saved data (and saves made before this fix) can still say Minimized for a free item.
    [Fact]
    public async Task A_saved_minimized_free_item_opens_normal_when_launched_and_when_reused()
    {
        var item = Build.App("editor.exe", "Editor", show: WindowShow.Minimized);
        var a = new Workspace { Items = [item] };
        _launcher.Behaviour[item.Id] = ("editor.exe", "Editor", 1);

        var report = await _switcher.SwitchToAsync(a, null, options: Build.Fast());

        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        var window = _sys.Windows.Single();
        Assert.Equal(WindowShow.Normal, window.Show);
        _sys.Minimize(window.Handle);
        await _switcher.SwitchToAsync(a, a, options: Build.Fast());
        Assert.Equal(WindowShow.Normal, _sys.Get(window.Handle)!.Show);
        Assert.Contains(window.Handle, _sys.Fronted);
    }

    // The editor's explicit "Start minimized" (zoned apps only) still starts minimized, also from a snapshot.
    [Fact]
    public async Task Explicit_start_minimized_stays_minimized()
    {
        var window = _sys.Add("chat.exe", "Chat");
        var item = Build.App("chat.exe", "Chat", show: WindowShow.Minimized);
        item.Window!.Zone = new ZoneRef(0, "A", ZonePreset.Halves, 1);
        var a = new Workspace { Items = [item] };
        _tracker.Bind(a.Id, item.Id, window);
        _sys.Minimize(window.Handle);

        var snapshot = _capture.SnapshotSession(a)[item.Id];
        Assert.Equal(WindowShow.Minimized, snapshot.Show);
        _capture.SaveLayout(a);
        Assert.Equal(WindowShow.Minimized, item.Window!.Show);

        await new WorkspaceRestorer(_sys, _launcher, _tracker, _launcher.Delay).RestoreAsync(a,
            new RestoreOptions { SettleDelay = TimeSpan.Zero, Overrides = new Dictionary<string, SavedWindow> { [item.Id] = snapshot } });
        Assert.Equal(WindowShow.Minimized, _sys.Get(window.Handle)!.Show);
        Assert.DoesNotContain(window.Handle, _sys.Fronted);
    }

    // Sequence 3: a tray app (Discord, Slack, Teams) is in A. The user closes its window with X: the app keeps
    // running with its window HIDDEN (not minimized). Switching back to A, or Put back, reused the still-bound
    // hidden window, "placed" it with SetWindowPos and reported success, but it never became visible.
    [Theory]
    [InlineData(false)] // A -> B, close to tray, B -> A
    [InlineData(true)]  // close to tray, Put back on the active A
    public async Task A_tray_app_closed_with_X_comes_back_up(bool putBack)
    {
        var window = _sys.Add(@"C:\Apps\Discord\Discord.exe", "Discord");
        var item = Build.App(@"C:\Apps\Discord\Discord.exe", "Discord");
        var a = new Workspace { Items = [item] };
        var b = new Workspace();
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        if (!putBack) await _switcher.SwitchToAsync(b, a, options: Build.Fast());
        int i = _sys.Windows.FindIndex(w => w.Handle == window.Handle);
        _sys.Windows[i] = _sys.Windows[i] with { Show = WindowShow.Normal }; // the user restored it in B
        _sys.HideWindow(window.Handle);                                       // and closed it to the tray

        var report = await _switcher.SwitchToAsync(a, putBack ? a : b, options: Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Contains(window.Handle, _sys.ShownNoActivate);
        var live = _sys.Get(window.Handle)!;
        Assert.False(live.IsHidden);
        Assert.Equal(WindowShow.Normal, live.Show);
        Assert.Contains(_sys.GetAllAppWindows(), w => w.Handle == window.Handle);
        Assert.Empty(_launcher.Launched); // the hidden window is reused, never relaunched
    }

    // Leaving A must not minimize a hidden tray window: SW_SHOWMINNOACTIVE would SHOW it in the taskbar.
    [Fact]
    public async Task Leaving_a_workspace_does_not_minimize_a_hidden_tray_window()
    {
        var window = _sys.Add(@"C:\Apps\Discord\Discord.exe", "Discord");
        var item = Build.App(@"C:\Apps\Discord\Discord.exe", "Discord");
        var a = new Workspace { Items = [item] };
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        _sys.HideWindow(window.Handle);

        await _switcher.SwitchToAsync(new Workspace(), a, options: Build.Fast());

        Assert.DoesNotContain(window.Handle, _sys.Minimized);
    }

    // Sequence 4 (found in the live check): A and B each have a window of the SAME program started differently
    // (other arguments: VS Code on two folders, two documents). Opening B took A's open window, moved it to B's
    // spot and never started B's own window; back in A that window was pulled back again.
    [Fact]
    public async Task Another_workspaces_window_of_the_same_program_but_another_item_is_not_taken()
    {
        var item = Build.App(@"C:\Apps\editor.exe", "Project A"); item.App!.Arguments = @"D:\a";
        var other = Build.App(@"C:\Apps\editor.exe", "Project B", rect: new(900, 500, 600, 400)); other.App!.Arguments = @"D:\b";
        var a = new Workspace { Items = [item] };
        var b = new Workspace { Items = [other] };
        var windowA = _sys.Add(@"C:\Apps\editor.exe", "Project A");
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        var placedA = _sys.Get(windowA.Handle)!.NormalRect;
        _launcher.Behaviour[other.Id] = (@"C:\Apps\editor.exe", "Project B", 1);

        var report = await _switcher.SwitchToAsync(b, a, options: Build.Fast());

        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        var windowB = _sys.Windows.Single(w => w.Handle != windowA.Handle);
        Assert.Equal(new PixelRect(900, 500, 600, 400), windowB.NormalRect);
        Assert.Equal(placedA, _sys.Get(windowA.Handle)!.NormalRect); // left where A had it, only minimized
        Assert.Contains(windowA.Handle, _sys.Minimized);

        await _switcher.SwitchToAsync(a, b, options: Build.Fast());
        Assert.Equal(WindowShow.Normal, _sys.Get(windowA.Handle)!.Show);
        Assert.Equal(placedA, _sys.Get(windowA.Handle)!.NormalRect);
        Assert.Contains(windowB.Handle, _sys.Minimized);
    }

    // Same, right after FlowDesk starts: the resumed workspace (MarkActive) has no bindings yet.
    [Fact]
    public async Task After_startup_the_resumed_workspaces_window_is_not_taken_by_another_item()
    {
        var item = Build.App(@"C:\Apps\editor.exe", "Project A"); item.App!.Arguments = @"D:\a";
        var other = Build.App(@"C:\Apps\editor.exe", "Project B"); other.App!.Arguments = @"D:\b";
        var a = new Workspace { Items = [item] };
        var b = new Workspace { Items = [other] };
        var windowA = _sys.Add(@"C:\Apps\editor.exe", "Project A");
        _switcher.MarkActive(a.Id);
        _launcher.Behaviour[other.Id] = (@"C:\Apps\editor.exe", "Project B", 1);

        var report = await _switcher.SwitchToAsync(b, a, options: Build.Fast());

        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        Assert.Contains(windowA.Handle, _sys.Minimized);
        Assert.Equal(2, _sys.Windows.Count);
    }

    // A shared app item (same program, same arguments) is still one window that follows the open workspace.
    [Fact]
    public async Task A_shared_app_item_still_moves_between_workspaces()
    {
        var item = Build.App(@"C:\Apps\chat.exe", "Chat");
        var same = Build.App(@"C:\Apps\chat.exe", "Chat", rect: new(900, 500, 600, 400));
        var a = new Workspace { Items = [item] };
        var b = new Workspace { Items = [same] };
        var window = _sys.Add(@"C:\Apps\chat.exe", "Chat");
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());

        var report = await _switcher.SwitchToAsync(b, a, options: Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(new PixelRect(900, 500, 600, 400), _sys.Get(window.Handle)!.NormalRect);
        Assert.DoesNotContain(window.Handle, _sys.Minimized);
        Assert.Empty(_launcher.Launched);
    }

    // Checked, not a bug: a browser whose bound window was lost is still reused (step 2) and placed, never skipped.
    [Fact]
    public async Task An_open_browser_is_reused_and_placed_when_its_binding_was_lost()
    {
        var item = Build.App(@"C:\Chrome\chrome.exe", "Docs - Google Chrome");
        item.ReopenLastTabs = true;
        var a = new Workspace { Items = [item] };
        var window = _sys.Add(@"C:\Chrome\chrome.exe", "Mail - Google Chrome", show: WindowShow.Minimized);

        var report = await _switcher.SwitchToAsync(a, null, options: Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(WindowShow.Normal, _sys.Get(window.Handle)!.Show);
        Assert.Empty(_launcher.Launched);
    }

    // Checked, not a bug: an app closed while away is started again and placed where A left it.
    [Fact]
    public async Task An_app_closed_while_away_is_started_again_where_A_left_it()
    {
        var window = _sys.Add("editor.exe", "Editor");
        var item = Build.App("editor.exe", "Editor");
        var a = new Workspace { Items = [item] };
        var b = new Workspace();
        await _switcher.SwitchToAsync(a, null, options: Build.Fast());
        var moved = new PixelRect(300, 200, 640, 480);
        _sys.Place(window.Handle, moved, WindowShow.Normal);
        await _switcher.SwitchToAsync(b, a, options: Build.Fast());
        _sys.CloseWindow(window.Handle);
        _launcher.Behaviour[item.Id] = ("editor.exe", "Editor", 1);

        var report = await _switcher.SwitchToAsync(a, b, options: Build.Fast());

        Assert.Equal(ItemOutcome.Launched, report.Items[0].Outcome);
        var reopened = _sys.Windows.Single();
        Assert.Equal(moved, reopened.NormalRect);
        Assert.Equal(WindowShow.Normal, reopened.Show);
    }
}
