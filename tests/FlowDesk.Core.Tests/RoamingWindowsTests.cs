using System.Text.Json;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Storage;
using FlowDesk.Core.Windows;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

public class RoamingWindowsTests
{
    private const string Exe = @"D:\Apps\Music.exe";
    private static Workspace Plan(OneWindowMode mode = OneWindowMode.Auto)
    {
        var a = Build.App(Exe, "Music"); var b = a.Clone(); b.Id = WorkspaceItem.NewId();
        a.Window!.Zone = new(0, "\\\\.\\DISPLAY1", ZonePreset.Halves, 0); b.Window!.Zone = new(1, "\\\\.\\DISPLAY1", ZonePreset.Halves, 1);
        a.OneWindowAcrossDesktops = b.OneWindowAcrossDesktops = mode;
        return new() { Items = [a, b] };
    }
    private static Dictionary<int, SavedWindow> Placements() => new()
    {
        [0] = new() { Rect = new(0, 0, 900, 1000), MonitorDevice = "\\\\.\\DISPLAY1" },
        [1] = new() { Rect = new(900, 0, 900, 1000), MonitorDevice = "\\\\.\\DISPLAY1" },
    };

    private static Dictionary<int, SavedWindow> ZoneFrames(FakeWindowSystem sys)
    {
        var monitor = sys.Monitors[0];
        SavedWindow Saved(int desktop, int zone) => new()
        {
            Rect = ZoneGeometry.Rect(ZonePreset.Halves, zone, monitor.WorkArea), Show = WindowShow.Normal,
            MonitorDevice = monitor.Device, MonitorBounds = monitor.Bounds, MonitorWorkArea = monitor.WorkArea,
            Zone = new(desktop, monitor.Device, ZonePreset.Halves, zone),
        };
        return new() { [0] = Saved(0, 0), [1] = Saved(1, 1) };
    }

    [Fact]
    public void Policy_requires_same_identity_distinct_desktops_and_no_off_override()
    {
        var ws = Plan(); Assert.Single(RoamingWindows.Groups(ws));
        ws.Items[1].OneWindowAcrossDesktops = OneWindowMode.Off; Assert.Empty(RoamingWindows.Groups(ws));
        ws = Plan(); ws.Items[1].App!.Arguments = "--other-profile"; Assert.Empty(RoamingWindows.Groups(ws));
        ws = Plan(); ws.Items[1].Window!.Zone = ws.Items[0].Window!.Zone; Assert.Empty(RoamingWindows.Groups(ws));
        ws = Plan(); ws.Items[1].Window = null; Assert.Empty(RoamingWindows.Groups(ws));
        ws = Plan(); ws.Items[0].Kind = ItemKind.File; Assert.Empty(RoamingWindows.Groups(ws));
        ws = Plan(); foreach (var i in ws.Items) i.App!.ExePath = @"D:\Apps\chrome.exe";
        Assert.Empty(RoamingWindows.Groups(ws));
    }

    [Fact]
    public void Override_and_detection_record_are_conservative_and_survive_clone_json()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var memory = new SingleWindowMemory();
        using var roam = new RoamingWindows(sys, new Backend(), memory);
        var ws = Plan(); var group = RoamingWindows.Groups(ws)[0];
        Assert.False(roam.ShouldUseOne(group));
        memory.Observe(RoamingWindows.Identity(ws.Items[0])!, w, w, false, false);
        memory.Observe(RoamingWindows.Identity(ws.Items[0])!, w, w, true, true);
        memory.Observe(RoamingWindows.Identity(ws.Items[0])!, w, w with { ProcessId = 5 }, true, false);
        Assert.False(roam.ShouldUseOne(group));
        memory.Observe(RoamingWindows.Identity(ws.Items[0])!, w, w, true, false);
        Assert.True(roam.ShouldUseOne(group));
        ws = Plan(OneWindowMode.On); Assert.True(roam.ShouldUseOne(RoamingWindows.Groups(ws)[0]));
        var copy = JsonSerializer.Deserialize<Workspace>(JsonSerializer.Serialize(ws.Clone(), JsonStore.Options), JsonStore.Options)!;
        Assert.All(copy.Items, i => Assert.Equal(OneWindowMode.On, i.OneWindowAcrossDesktops));
    }

    [Fact]
    public void Detection_record_survives_restart_without_storing_launch_arguments()
    {
        string folder = Path.Combine(TestPaths.Root, "TASK-051", "memory");
        string path = System.IO.Path.Combine(folder, "single-window-apps.json");
        Directory.CreateDirectory(folder);
        try
        {
            var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var ws = Plan();
            ws.Items[0].App!.Arguments = "--private-profile";
            string key = RoamingWindows.Identity(ws.Items[0])!;
            var memory = new SingleWindowMemory(path); memory.Observe(key, w, w, true, false);
            Assert.True(new SingleWindowMemory(path).Contains(key));
            Assert.DoesNotContain("private-profile", File.ReadAllText(path));
            File.WriteAllText(path, "broken"); Assert.False(new SingleWindowMemory(path).Contains(key));
        }
        finally { File.Delete(path); File.Delete(path + ".tmp"); Directory.Delete(folder); }
    }

    [Fact]
    public void Crash_record_unpins_only_the_same_live_window_on_the_next_start()
    {
        string folder = Path.Combine(TestPaths.Root, "TASK-051", "pins");
        string path = System.IO.Path.Combine(folder, "pinned-crash-test.json");
        Directory.CreateDirectory(folder);
        if (File.Exists(path)) File.Delete(path);
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var registry = new PinnedWindowRegistry(path, pid => pid == w.ProcessId ? 42L : null);
        var crashed = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: registry); // never stopped
        Assert.Null(crashed.Add(w, Placements()));
        Assert.Contains(w.Handle, backend.Pinned);
        Assert.True(File.Exists(path));

        var next = new PinnedWindowRegistry(path, pid => pid == w.ProcessId ? 42L : null);
        var restarted = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: next);
        Assert.Equal(1, restarted.ReleasePreviousRunWindows());
        Assert.Contains(w.Handle, backend.Unpins);
        Assert.Empty(backend.Pinned);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Crash_record_is_ignored_when_the_process_start_time_no_longer_matches()
    {
        string folder = Path.Combine(TestPaths.Root, "TASK-051", "pins");
        string path = System.IO.Path.Combine(folder, "pinned-reused-test.json");
        Directory.CreateDirectory(folder);
        if (File.Exists(path)) File.Delete(path);
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var registry = new PinnedWindowRegistry(path, pid => pid == w.ProcessId ? 42L : null);
        var crashed = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: registry);
        Assert.Null(crashed.Add(w, Placements()));

        var next = new PinnedWindowRegistry(path, pid => pid == w.ProcessId ? 99L : null);
        var restarted = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: next);
        Assert.Equal(0, restarted.ReleasePreviousRunWindows());
        Assert.Empty(backend.Unpins);
        Assert.Contains(w.Handle, backend.Pinned);
    }

    [Fact]
    public void Normal_release_removes_the_crash_record()
    {
        string folder = Path.Combine(TestPaths.Root, "TASK-051", "pins");
        string path = System.IO.Path.Combine(folder, "pinned-release-test.json");
        Directory.CreateDirectory(folder);
        if (File.Exists(path)) File.Delete(path);
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var registry = new PinnedWindowRegistry(path, pid => pid == w.ProcessId ? 42L : null);
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: registry);
        Assert.Null(roam.Add(w, Placements()));
        Assert.True(File.Exists(path));
        roam.Stop();
        Assert.Empty(backend.Pinned);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(false)] // UnpinWindow reports failure
    [InlineData(true)]  // UnpinWindow returns true but the pin survived (timeout too late)
    public void Failed_or_unconfirmed_unpin_keeps_the_crash_record_for_the_next_start(bool ignored)
    {
        string folder = Path.Combine(TestPaths.Root, "task-055", "roaming");
        string path = System.IO.Path.Combine(folder, $"pinned-failed-{ignored}.json");
        Directory.CreateDirectory(folder);
        if (File.Exists(path)) File.Delete(path);
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var registry = new PinnedWindowRegistry(path, _ => 42L);
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false, pinnedWindows: registry);
        Assert.Null(roam.Add(w, Placements()));
        Assert.True(File.Exists(path));

        if (ignored) backend.UnpinIgnored = true; else backend.UnpinOk = false;
        roam.Stop();
        Assert.True(File.Exists(path)); // the record must outlive a failed/unconfirmed release
        Assert.Contains(w.Handle, backend.Pinned);

        backend.UnpinOk = true; backend.UnpinIgnored = false;
        var next = new PinnedWindowRegistry(path, _ => 42L);
        Assert.Equal(1, next.UnpinOrphans(sys, backend));
        Assert.False(File.Exists(path));
        File.Delete(path);
    }

    [Fact]
    public void Unchanged_desktop_skips_window_and_pin_queries_between_sweeps_without_idle_traces()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend(); var clock = new ManualClock();
        var decisions = new List<RoamingDiagnostic>();
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false, time: clock, diagnostic: decisions.Add);
        Assert.Null(roam.Add(w, Placements()));
        Assert.Contains(decisions, d => d.Decision == RoamingDecision.Pinned);
        int gets = sys.GetCalls, pins = backend.PinQueries;
        roam.Tick(); roam.Tick(); roam.Tick();
        Assert.Equal(gets, sys.GetCalls);
        Assert.Equal(pins, backend.PinQueries);
        Assert.DoesNotContain(decisions, d => d.Decision == RoamingDecision.Idle);
        clock.Now += TimeSpan.FromSeconds(3);
        roam.Tick();
        Assert.True(sys.GetCalls > gets);
        Assert.True(backend.PinQueries > pins);
        Assert.DoesNotContain(decisions, d => d.Decision == RoamingDecision.Idle);
    }

    [Fact]
    public void Switch_edges_place_minimize_and_leave_user_edits_alone_without_focus()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music", show: WindowShow.Minimized);
        var backend = new Backend(); using var roam = new RoamingWindows(sys, backend);
        Assert.Null(roam.Add(w, Placements())); Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
        Assert.Single(sys.Placed);
        sys.Place(w.Handle, new(40, 50, 800, 600), WindowShow.Normal); int count = sys.Placed.Count;
        roam.Tick(); Assert.Equal(count, sys.Placed.Count); // do not undo resize
        backend.Current = 1; roam.Tick(); Assert.Equal(900, sys.Placed.Last().Rect.X);
        backend.Current = 2; roam.Tick(); Assert.Equal(WindowShow.Minimized, sys.Get(w.Handle)!.Show);
        sys.UnMinimize(w.Handle); roam.Tick(); Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
        Assert.Single(sys.Minimized); // do not fight manual un-minimize on an empty desktop
        backend.Current = 3; roam.Tick(); Assert.Equal(2, sys.Minimized.Count);
        backend.Current = 0; roam.Tick(); Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
        Assert.Null(sys.Activated); Assert.Empty(sys.Fronted); Assert.Empty(backend.Gotos);
    }

    [Fact]
    public void Stop_unpins_on_current_desktop_and_does_not_restore_or_resize()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend); roam.Add(w, Placements());
        int count = sys.Placed.Count; backend.Current = 3; roam.Stop();
        Assert.Empty(backend.Pinned); Assert.Equal([(w.Handle, 3)], backend.Moves);
        Assert.Equal(count, sys.Placed.Count); backend.Current = 1; roam.Tick(); Assert.Equal(count, sys.Placed.Count);
        roam.Stop(); Assert.Single(backend.Unpins);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closed_or_recycled_handles_are_never_touched(bool recycled)
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend); roam.Add(w, Placements());
        sys.CloseWindow(w.Handle); if (recycled) sys.Windows.Add(w with { ProcessId = w.ProcessId + 1 });
        backend.Current = 1; roam.Tick(); roam.Stop();
        Assert.Single(sys.Placed); Assert.Empty(backend.Unpins); Assert.Empty(backend.Moves);
    }

    [Fact]
    public void Game_mode_holds_the_switch_and_resumes_after_it_is_switched_off()
    {
        bool game = true;
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend, gameMode: () => game, watchAutomatically: false);
        Assert.Null(roam.Add(w, Placements()));
        int placed = sys.Placed.Count;
        backend.Current = 1; roam.Tick(); Assert.Equal(placed, sys.Placed.Count); // edge held while gaming
        game = false; roam.Tick(); Assert.Equal(placed + 1, sys.Placed.Count); // resumes at the current desktop
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("allow")]
    [InlineData("end")]
    public void Focus_block_keeps_the_roaming_entry_and_resumes_without_reopening(string unblock)
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var focus = new FocusWatcher(sys, time);
        using var roam = new RoamingWindows(sys, backend, blocked: focus.BlocksRoaming, watchAutomatically: false);
        Assert.Null(roam.Add(w, Placements()));
        int placed = sys.Placed.Count;
        focus.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = FocusStrictness.Normal,
            Blocked = [new FocusAppRule { Name = "Music", ExeName = "music" }],
        }, TimeSpan.FromHours(1));

        backend.Current = 1; roam.Tick(); // Focus blocks the move, but must not release the pin or drop the entry
        Assert.Equal(placed, sys.Placed.Count);
        Assert.Contains(w.Handle, backend.Pinned);
        Assert.Empty(backend.Unpins);

        switch (unblock)
        {
            case "pause": focus.Pause(); break;
            case "allow": Assert.True(focus.AllowTemporarily(w)); break;
            default: Assert.True(focus.Stop()); break;
        }
        roam.Tick(); // the pending desktop edge is applied
        Assert.Equal(placed + 1, sys.Placed.Count);
    }

    [Fact]
    public void Missing_exports_failed_pins_and_existing_user_pins_are_not_owned()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend { SupportsWindowPinning = false };
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        Assert.Contains("unavailable", roam.Add(w, Placements()));
        backend.SupportsWindowPinning = true; backend.PinOk = false;
        Assert.Contains("could not pin", roam.Add(w, Placements())); Assert.Empty(sys.Placed);
        backend.PinOk = true; backend.Pinned.Add(w.Handle); int count = backend.Unpins.Count;
        Assert.Null(roam.Add(w, Placements())); roam.Stop(); Assert.Equal(count, backend.Unpins.Count);
        Assert.Contains(w.Handle, backend.Pinned);
    }

    [Fact]
    public async Task Override_launches_once_binds_all_items_and_another_restore_stops_roaming()
    {
        var sys = new FakeWindowSystem(); var launcher = new FakeLauncher(sys); var tracker = new SessionTracker(); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend);
        var restorer = new WorkspaceRestorer(sys, launcher, tracker, launcher.Delay, desktops: backend, roaming: roam);
        var ws = Plan(OneWindowMode.On); launcher.Behaviour[ws.Items[0].Id] = (Exe, "Music", 1);
        var progress = new List<ItemResult>();
        var report = await restorer.RestoreAsync(ws, Build.Fast(4), new ProgressSink(progress));
        Assert.Single(launcher.Launched); Assert.True(report.AllPlaced); Assert.Equal(2, report.Items.Count);
        Assert.Equal(2, progress.Count(r => r.Outcome != ItemOutcome.Pending));
        Assert.Equal(tracker.Live(sys, ws.Id, ws.Items[0].Id)!.Handle, tracker.Live(sys, ws.Id, ws.Items[1].Id)!.Handle);
        Assert.Single(backend.Pinned); Assert.Null(sys.Activated); Assert.Empty(sys.Fronted);
        await restorer.RestoreAsync(new Workspace(), Build.Fast()); Assert.Empty(backend.Pinned);
    }

    [Fact]
    public async Task Auto_learns_only_successful_extra_launch_with_one_window_and_reuses_on_next_restore()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys);
        var tracker = new SessionTracker(); var backend = new Backend(); var memory = new SingleWindowMemory();
        using var roam = new RoamingWindows(sys, backend, memory);
        var restorer = new WorkspaceRestorer(sys, launcher, tracker, launcher.Delay, desktops: backend, roaming: roam);
        var ws = Plan(); var progress = new List<ItemResult>();
        var report = await restorer.RestoreAsync(ws, Build.Fast(4), new ProgressSink(progress));
        Assert.True(report.AllPlaced); Assert.Single(launcher.Launched); Assert.True(memory.Contains(RoamingWindows.Identity(ws.Items[0])!));
        Assert.Equal(2, progress.Count(r => r.Outcome != ItemOutcome.Pending)); Assert.Contains(w.Handle, backend.Pinned);
        await restorer.RestoreAsync(ws, Build.Fast(4)); Assert.Single(launcher.Launched);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_launch_or_real_second_window_never_records_single_window(bool fails)
    {
        var sys = new FakeWindowSystem(); sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend);
        var ws = Plan();
        foreach (var item in ws.Items)
            if (fails) launcher.Failing.Add(item.Id); else launcher.Behaviour[item.Id] = (Exe, "Music", 1);
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        var report = await restorer.RestoreAsync(ws, Build.Fast(4));
        Assert.False(roam.Memory.Contains(RoamingWindows.Identity(ws.Items[0])!)); Assert.Empty(backend.Pinned);
        if (fails) Assert.Contains(report.Items, i => i.Outcome == ItemOutcome.LaunchFailed);
        else Assert.True(report.AllPlaced);
    }

    [Fact]
    public async Task Unavailable_pinning_notes_report_and_off_keeps_normal_restore()
    {
        var sys = new FakeWindowSystem(); sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys);
        var backend = new Backend { SupportsWindowPinning = false }; using var roam = new RoamingWindows(sys, backend);
        var ws = Plan(OneWindowMode.On); var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        var report = await restorer.RestoreAsync(ws, Build.Fast(4));
        Assert.Contains(report.PlacementNotes, n => n.Contains("missing pinning")); Assert.Single(launcher.Launched); Assert.Empty(backend.Pinned);
        backend.SupportsWindowPinning = true; foreach (var item in ws.Items) item.OneWindowAcrossDesktops = OneWindowMode.Off;
        report = await restorer.RestoreAsync(ws, Build.Fast(4)); Assert.Empty(backend.Pinned);
        Assert.Contains(report.Items, i => i.Outcome == ItemOutcome.LaunchedNoWindow);
    }

    [Fact]
    public async Task Clear_active_workspace_stops_and_unpins()
    {
        var sys = new FakeWindowSystem(); sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys); var tracker = new SessionTracker(); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend);
        var restorer = new WorkspaceRestorer(sys, launcher, tracker, launcher.Delay, desktops: backend, roaming: roam);
        var switcher = new WorkspaceSwitcher(sys, tracker, new WorkspaceCapture(sys, tracker), restorer);
        await switcher.SwitchToAsync(Plan(OneWindowMode.On), null, options: Build.Fast()); Assert.Single(backend.Pinned);
        switcher.ClearActive(); Assert.Empty(backend.Pinned); Assert.Null(switcher.ActiveWorkspaceId);
    }

    [Fact]
    public async Task Editing_the_active_workspace_refreshes_roaming_zones_then_stops_on_off()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys);
        var backend = new Backend(); using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var ws = Plan(OneWindowMode.On);
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        await restorer.RestoreAsync(ws, Build.Fast());
        Assert.Single(backend.Pinned);

        // Desktop 1 now uses the full zone: the running roamer must use it without reopening.
        ws.Items[1].Window!.Zone = new(1, sys.Monitors[0].Device, ZonePreset.Full, 0);
        restorer.RefreshRoaming(ws);
        backend.Current = 1; roam.Tick();
        var zone = ZoneGeometry.Rect(ZonePreset.Full, 0, sys.Monitors[0].WorkArea);
        Assert.Equal(DisplayMapper.ToOuter(zone, sys.GetInvisibleBorders(w.Handle)), sys.Get(w.Handle)!.NormalRect);

        // Turning "One window across desktops" Off stops following and releases FlowDesk's own pin.
        ws.Items[1].OneWindowAcrossDesktops = OneWindowMode.Off;
        restorer.RefreshRoaming(ws);
        Assert.Empty(backend.Pinned); Assert.Single(backend.Unpins);
    }

    [Fact]
    public async Task Refresh_starts_following_an_open_window_and_never_releases_a_user_pin()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys);
        var tracker = new SessionTracker(); var backend = new Backend(); backend.Pinned.Add(w.Handle); // the user pinned it
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var ws = Plan(OneWindowMode.Off);
        var restorer = new WorkspaceRestorer(sys, launcher, tracker, launcher.Delay, desktops: backend, roaming: roam);
        await restorer.RestoreAsync(ws, Build.Fast());
        Assert.Contains(w.Handle, backend.Pinned);

        foreach (var item in ws.Items) item.OneWindowAcrossDesktops = OneWindowMode.On;
        restorer.RefreshRoaming(ws);
        Assert.Contains(w.Handle, backend.Pinned); Assert.Equal(0, backend.PinCalls); // adopted, not owned

        ws.Items[1].OneWindowAcrossDesktops = OneWindowMode.Off;
        restorer.RefreshRoaming(ws);
        Assert.Contains(w.Handle, backend.Pinned); Assert.Empty(backend.Unpins); // user pin kept
    }

    [Fact]
    public async Task Settle_pass_places_a_launched_roaming_window_again_on_its_zone()
    {
        var sys = new FakeWindowSystem(); var launcher = new FakeLauncher(sys); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var ws = Plan(OneWindowMode.On);
        launcher.Behaviour[ws.Items[0].Id] = (Exe, "Music", 1);
        int delays = 0; bool selfResized = false;
        Task Delay(TimeSpan _, CancellationToken ct)
        {
            var d = launcher.Delay(TimeSpan.Zero, ct);
            if (++delays == 3 && sys.Windows.FirstOrDefault(x => x.ExePath == Exe) is { } live)
            {
                sys.Place(live.Handle, new(7, 9, 320, 200), WindowShow.Normal); // the app restores its own bounds
                selfResized = true;
            }
            return d;
        }
        var restorer = new WorkspaceRestorer(sys, launcher, new(), Delay, desktops: backend, roaming: roam);
        var options = new RestoreOptions { LaunchTimeout = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            SettleDelay = TimeSpan.FromSeconds(1) };
        var report = await restorer.RestoreAsync(ws, options);

        Assert.True(report.AllPlaced); Assert.True(selfResized);
        var w = Assert.Single(sys.Windows, x => x.ExePath == Exe);
        var zone = ZoneGeometry.Rect(ZonePreset.Halves, 0, sys.Monitors[0].WorkArea);
        Assert.Equal(DisplayMapper.ToOuter(zone, sys.GetInvisibleBorders(w.Handle)), sys.Get(w.Handle)!.NormalRect);
        Assert.Null(sys.Activated); Assert.Empty(sys.Fronted);
    }

    [Fact]
    public async Task Settle_pass_minimizes_a_launched_roaming_window_on_a_desktop_without_a_zone()
    {
        var sys = new FakeWindowSystem(); var launcher = new FakeLauncher(sys);
        var backend = new Backend { Current = 2 };
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var ws = Plan(OneWindowMode.On);
        launcher.Behaviour[ws.Items[0].Id] = (Exe, "Music", 1);
        int delays = 0; bool reshowed = false;
        Task Delay(TimeSpan _, CancellationToken ct)
        {
            var d = launcher.Delay(TimeSpan.Zero, ct);
            if (++delays == 3 && sys.Windows.FirstOrDefault(x => x.ExePath == Exe) is { } live)
            {
                sys.UnMinimize(live.Handle); // the app shows itself again
                reshowed = true;
            }
            return d;
        }
        var restorer = new WorkspaceRestorer(sys, launcher, new(), Delay, desktops: backend, roaming: roam);
        var options = new RestoreOptions { LaunchTimeout = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            SettleDelay = TimeSpan.FromSeconds(1) };
        await restorer.RestoreAsync(ws, options);

        Assert.True(reshowed);
        var w = Assert.Single(sys.Windows, x => x.ExePath == Exe);
        Assert.Equal(WindowShow.Minimized, sys.Get(w.Handle)!.Show);
    }

    [Fact]
    public void Roaming_start_from_minimized_compensates_borders_after_the_window_is_restored()
    {
        var sys = new FakeWindowSystem { BordersOnlyWhenNormal = true, InvisibleBorders = (8, 0, 8, 8) };
        var w = sys.Add(Exe, "Music", show: WindowShow.Minimized);
        var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var placements = ZoneFrames(sys);

        Assert.Null(roam.Add(w, placements));

        var zone = ZoneGeometry.Rect(ZonePreset.Halves, 0, sys.Monitors[0].WorkArea);
        Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
        Assert.Equal(DisplayMapper.ToOuter(zone, (8, 0, 8, 8)), sys.Get(w.Handle)!.NormalRect);
        Assert.Null(sys.Activated);
    }

    [Fact]
    public void Roaming_tick_from_minimized_compensates_borders_after_the_window_is_restored()
    {
        var sys = new FakeWindowSystem { BordersOnlyWhenNormal = true, InvisibleBorders = (8, 0, 8, 8) };
        var w = sys.Add(Exe, "Music", show: WindowShow.Normal);
        var backend = new Backend { Current = 2 }; // no zone here: the shared window gets minimized
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        Assert.Null(roam.Add(w, ZoneFrames(sys)));
        Assert.Equal(WindowShow.Minimized, sys.Get(w.Handle)!.Show);

        backend.Current = 1; roam.Tick();

        var zone = ZoneGeometry.Rect(ZonePreset.Halves, 1, sys.Monitors[0].WorkArea);
        Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
        Assert.Equal(DisplayMapper.ToOuter(zone, (8, 0, 8, 8)), sys.Get(w.Handle)!.NormalRect);
        Assert.Null(sys.Activated);
    }

    [Fact]
    public void Placement_denial_unpins_and_reports_failure_instead_of_claiming_success()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); sys.Denied.Add(w.Handle);
        var backend = new Backend(); using var roam = new RoamingWindows(sys, backend);
        Assert.Contains("did not accept", roam.Add(w, Placements())); Assert.Empty(backend.Pinned);
        backend.Current = 1; roam.Tick(); Assert.Empty(sys.Placed);
    }

    [Fact]
    public void User_unpin_stops_without_moving_window_again()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend); roam.Add(w, Placements());
        backend.Pinned.Clear(); backend.Current = 1; roam.Tick(); roam.Stop();
        Assert.Empty(backend.Moves); Assert.Empty(backend.Unpins); Assert.Single(sys.Placed);
    }

    [Theory]
    [InlineData(OneWindowMode.On)]
    [InlineData(OneWindowMode.Auto)]
    public async Task Empty_current_desktop_minimizes_and_session_snapshots_do_not_replace_distinct_zones(OneWindowMode mode)
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys);
        var backend = new Backend { Current = 3 }; using var roam = new RoamingWindows(sys, backend, watchAutomatically: false);
        var ws = Plan(mode);
        var options = new RestoreOptions { SettleDelay = TimeSpan.Zero, LaunchTimeout = TimeSpan.FromSeconds(4), PollInterval = TimeSpan.FromSeconds(1),
            Overrides = ws.Items.ToDictionary(i => i.Id, _ => new SavedWindow { Rect = new(42, 42, 800, 600) }) };
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        var report = await restorer.RestoreAsync(ws, options);
        Assert.True(report.AllPlaced); Assert.Equal(WindowShow.Minimized, sys.Get(w.Handle)!.Show);
        Assert.Null(sys.Activated); Assert.Empty(sys.Fronted);
        backend.Current = 1; roam.Tick(); Assert.Equal(953, sys.Get(w.Handle)!.NormalRect.X); // zone + 7px invisible border
        backend.Current = 0; roam.Tick(); Assert.Equal(-7, sys.Get(w.Handle)!.NormalRect.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Normal_items_restore_identically_with_or_without_roaming_service(bool zones)
    {
        var ws = Plan(); ws.Items[1].App!.ExePath = @"D:\Apps\Editor.exe";
        if (!zones) foreach (var item in ws.Items) item.Window!.Zone = null;
        var first = new FakeWindowSystem(); var second = new FakeWindowSystem();
        foreach (var sys in new[] { first, second }) foreach (var item in ws.Items) sys.Add(item.App!.ExePath, "Music");
        var a = new Backend(); var b = new Backend();
        using var roam = new RoamingWindows(second, b, watchAutomatically: false);
        var launcherA = new FakeLauncher(first); var launcherB = new FakeLauncher(second);
        var without = new WorkspaceRestorer(first, launcherA, new(), launcherA.Delay, desktops: a);
        var with = new WorkspaceRestorer(second, launcherB, new(), launcherB.Delay, desktops: b, roaming: roam);
        var ra = await without.RestoreAsync(ws.Clone(), Build.Fast()); var rb = await with.RestoreAsync(ws.Clone(), Build.Fast());
        Assert.Equal(ra.Items, rb.Items); Assert.Equal(ra.PlacementNotes, rb.PlacementNotes);
        Assert.Equal(first.Placed, second.Placed); Assert.Equal(first.Fronted, second.Fronted); Assert.Equal(first.Activated, second.Activated);
        Assert.Equal(a.Moves, b.Moves); Assert.Empty(b.Pinned); Assert.Equal(launcherA.Launched, launcherB.Launched);
    }

    [Fact]
    public async Task Failed_roaming_placement_is_honest_in_restore_report()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); sys.Denied.Add(w.Handle);
        var launcher = new FakeLauncher(sys); var backend = new Backend(); using var roam = new RoamingWindows(sys, backend);
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        var report = await restorer.RestoreAsync(Plan(OneWindowMode.On), Build.Fast());
        Assert.False(report.AllPlaced); Assert.All(report.Items, i => Assert.Equal(ItemOutcome.PlaceDenied, i.Outcome));
        Assert.Contains(report.PlacementNotes, n => n.Contains("did not accept")); Assert.Empty(backend.Pinned);
    }

    private sealed class ProgressSink(List<ItemResult> results) : IProgress<ItemResult>
    { public void Report(ItemResult value) => results.Add(value); }
    private sealed class ActionProgress(Action<ItemResult> action) : IProgress<ItemResult>
    { public void Report(ItemResult value) => action(value); }

    [Fact]
    public async Task Cancellation_after_pinning_cleans_up_before_returning()
    {
        var sys = new FakeWindowSystem(); sys.Add(Exe, "Music"); var launcher = new FakeLauncher(sys); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false); using var cancel = new CancellationTokenSource();
        var ws = Plan(OneWindowMode.On);
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restorer.RestoreAsync(ws, Build.Fast(),
            new ActionProgress(r => { if (r.ItemId == ws.Items[1].Id) cancel.Cancel(); }), cancel.Token));
        Assert.Empty(backend.Pinned); Assert.Single(backend.Unpins);
    }

    [Fact]
    public void Dispose_releases_owned_pin_and_stops_future_switches()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var roam = new RoamingWindows(sys, backend); roam.Add(w, Placements()); roam.Dispose();
        Assert.Empty(backend.Pinned); backend.Current = 1; roam.Tick(); Assert.Single(sys.Placed);
        roam.Dispose(); Assert.Single(backend.Unpins);
    }

    [Fact]
    public void Native_missing_library_and_shared_service_keep_optional_exports_safe()
    {
        using var missing = VirtualDesktopAccessor.Load([]);
        Assert.False(missing.SupportsWindowPinning); Assert.False(missing.PinWindow(100));
        Assert.False(missing.UnpinWindow(100)); Assert.Null(missing.IsPinnedWindow(100));
        var backend = new Backend(); using var service = new VirtualDesktopService(backend, missing);
        Assert.True(service.SupportsWindowPinning); Assert.True(service.PinWindow(100)); Assert.True(service.IsPinnedWindow(100));
        Assert.True(service.UnpinWindow(100)); Assert.False(service.IsPinnedWindow(100));
        backend.SupportsWindowPinning = false; Assert.False(service.SupportsWindowPinning);
    }

    [Theory]
    [InlineData(WindowShow.Normal, false)]
    [InlineData(WindowShow.Minimized, false)]
    [InlineData(WindowShow.Normal, true)]
    [InlineData(WindowShow.Minimized, true)]
    public async Task Minimized_discord_restores_and_watcher_drives_0_1_2_0_without_taking_user_pin_ownership(WindowShow savedShow, bool userPinned)
    {
        string path = Path.Combine(TestPaths.Root, "TASK-051", "ownership", $"pins-{savedShow}-{userPinned}.json");
        var sys = new FakeWindowSystem();
        sys.Monitors.Add(new("secondary", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1040), false, 96));
        var ws = Plan();
        foreach (var item in ws.Items) { item.App!.ExePath = @"D:\Apps\Discord\Discord.exe"; item.Name = "Discord"; item.Window!.Show = savedShow; }
        ws.Items[1].OneWindowAcrossDesktops = OneWindowMode.On;
        var w = sys.Add(ws.Items[0].App!.ExePath, "Discord", cls: "Chrome_WidgetWin_1", show: WindowShow.Minimized);
        var backend = new Backend(); if (userPinned) backend.Pinned.Add(w.Handle);
        var clock = new ManualClock(); var decisions = new List<RoamingDiagnostic>();
        var registry = new PinnedWindowRegistry(path, _ => 42);
        using var roam = new RoamingWindows(sys, backend, time: clock, pinnedWindows: registry, diagnostic: decisions.Add);
        var launcher = new FakeLauncher(sys);
        var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        try
        {
            var report = await restorer.RestoreAsync(ws, Build.Fast());
            Assert.True(report.AllPlaced); Assert.Empty(launcher.Launched);
            Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
            Assert.Equal(new PixelRect(-7, 0, 974, 1047), sys.Get(w.Handle)!.NormalRect); // visible frame fills the zone
            Assert.NotNull(clock.Timer); Assert.Contains(decisions, d => d.Decision == RoamingDecision.Watching);
            Assert.Equal(!userPinned, File.Exists(path)); Assert.Equal(userPinned ? 0 : 1, backend.PinCalls);
            foreach (int desktop in new[] { 1, 2, 0 })
            {
                backend.Current = desktop; clock.Timer.Fire();
                Assert.Equal(desktop == 2 ? WindowShow.Minimized : WindowShow.Normal, sys.Get(w.Handle)!.Show);
                if (desktop != 2) Assert.Equal(desktop == 1 ? 953 : -7, sys.Get(w.Handle)!.NormalRect.X);
            }
            int count = sys.Placed.Count; clock.Timer.Fire(); Assert.Equal(count, sys.Placed.Count);
            Assert.Null(sys.Activated); Assert.Empty(sys.Fronted); Assert.Empty(backend.Gotos);
            Assert.Equal(new[] { 0, 1, 0 }, decisions.Where(d => d.Decision == RoamingDecision.Place).Select(d => d.Desktop!.Value));
            Assert.Contains(decisions, d => d.Decision == RoamingDecision.Minimize && d.Desktop == 2);
            if (userPinned)
            {
                // Recovery while the original owner is still running models the same absent
                // crash record as a process that was killed without calling Stop.
                Assert.Equal(0, new PinnedWindowRegistry(path, _ => 42).UnpinOrphans(sys, backend));
                Assert.Empty(backend.Unpins);
            }
            roam.Stop(); roam.Dispose();
            Assert.Equal(userPinned, backend.Pinned.Contains(w.Handle));
            if (userPinned)
            {
                Assert.Empty(backend.Unpins); Assert.Empty(backend.Moves); Assert.False(File.Exists(path));
                // Simulated next-run recovery cannot find or unpin an unrecorded user pin.
                Assert.Equal(0, new PinnedWindowRegistry(path, _ => 42).UnpinOrphans(sys, backend));
                Assert.Empty(backend.Unpins); Assert.Contains(w.Handle, backend.Pinned);
            }
            else Assert.Single(backend.Unpins);
        }
        finally { roam.Dispose(); if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData(0, ItemOutcome.Reused)]
    [InlineData(1, ItemOutcome.Reused)]
    [InlineData(2, ItemOutcome.Skipped)]
    public async Task Unknown_pin_state_places_only_current_zone_with_one_note_and_no_pin_ownership(int desktop, ItemOutcome expected)
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music", show: WindowShow.Minimized);
        var backend = new Backend { Current = desktop, ReadPinState = false }; var clock = new ManualClock();
        using var roam = new RoamingWindows(sys, backend, time: clock);
        var launcher = new FakeLauncher(sys); var restorer = new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: backend, roaming: roam);
        var report = await restorer.RestoreAsync(Plan(OneWindowMode.On), Build.Fast());
        Assert.All(report.Items, r => Assert.Equal(expected, r.Outcome)); Assert.Single(report.PlacementNotes);
        Assert.Contains("Pin state unavailable", report.PlacementNotes[0]); Assert.Null(clock.Timer);
        Assert.Equal(0, backend.PinCalls); Assert.Empty(backend.Unpins); Assert.Empty(backend.Moves);
        if (desktop < 2)
        {
            Assert.Equal(WindowShow.Normal, sys.Get(w.Handle)!.Show);
            Assert.Equal(desktop * 960 - 7, sys.Get(w.Handle)!.NormalRect.X);
            Assert.Single(sys.Placed);
        }
        else Assert.Empty(sys.Placed);
        Assert.Null(sys.Activated); Assert.Empty(sys.Fronted);
    }

    [Fact]
    public void Diagnostic_failure_cannot_break_roaming()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        using var roam = new RoamingWindows(sys, backend, diagnostic: _ => throw new IOException());
        Assert.Null(roam.Add(w, Placements())); backend.Current = 1; roam.Tick();
        Assert.Equal(900, sys.Get(w.Handle)!.NormalRect.X);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void User_pin_survives_focus_block_or_placement_failure(bool focus)
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend(); backend.Pinned.Add(w.Handle);
        bool blocked = false;
        using var roam = new RoamingWindows(sys, backend, blocked: _ => blocked);
        Assert.Null(roam.Add(w, Placements()));
        if (focus) blocked = true; else { sys.Denied.Add(w.Handle); backend.Current = 1; }
        roam.Tick(); roam.Stop();
        Assert.Contains(w.Handle, backend.Pinned); Assert.Empty(backend.Unpins); Assert.Empty(backend.Moves);
        Assert.Equal(0, backend.PinCalls);
    }

    [Fact]
    public void Unchanged_desktop_hint_skips_desktop_calls_but_a_switch_and_the_sweep_still_ask()
    {
        var sys = new FakeWindowSystem(); var w = sys.Add(Exe, "Music"); var backend = new Backend();
        var clock = new ManualClock(); string hint = "one";
        using var roam = new RoamingWindows(sys, backend, watchAutomatically: false, time: clock, desktopHint: () => hint);
        Assert.Null(roam.Add(w, Placements()));
        for (int i = 0; i < 6; i++) roam.Tick();
        int quiet = backend.CurrentCalls;
        for (int i = 0; i < 5; i++) roam.Tick();
        Assert.Equal(quiet, backend.CurrentCalls);

        // Windows announces the switch one tick before the backend reports it: still picked up.
        hint = "two"; roam.Tick();
        backend.Current = 1; int moves = sys.Placed.Count; roam.Tick();
        Assert.True(sys.Placed.Count > moves);

        for (int i = 0; i < 6; i++) roam.Tick();
        int before = backend.CurrentCalls;
        clock.Now += TimeSpan.FromSeconds(3); roam.Tick();
        Assert.True(backend.CurrentCalls > before);
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public ManualTimer? Timer { get; private set; }
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(TimeSpan.FromMilliseconds(250), dueTime);
            Assert.Equal(TimeSpan.FromMilliseconds(250), period);
            return Timer = new(callback, state);
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
    {
        private bool disposed;
        public void Fire() { if (!disposed) callback(state); }
        public bool Change(TimeSpan dueTime, TimeSpan period) => !disposed;
        public void Dispose() => disposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    private sealed class Backend : IVirtualDesktops
    {
        public bool IsAvailable => true;
        public string Status => "Ready";
        public bool SupportsWindowPinning { get; set; } = true;
        public bool PinOk { get; set; } = true;
        public bool UnpinOk { get; set; } = true;
        /// <summary>Report success but leave the pin in place (models an unpin that timed out after returning).</summary>
        public bool UnpinIgnored { get; set; }
        public bool ReadPinState { get; set; } = true;
        public int PinCalls { get; private set; }
        public int Current { get; set; }
        public HashSet<long> Pinned { get; } = [];
        public List<long> Unpins { get; } = [];
        public List<int> Gotos { get; } = [];
        public List<(long, int)> Moves { get; } = [];
        private readonly Dictionary<long, int> numbers = [];
        public int? GetCount() => 5;
        public int CurrentCalls { get; private set; }
        public int? GetCurrent() { CurrentCalls++; return Current; }
        public bool GoTo(int index) { Gotos.Add(index); return true; }
        public bool MoveWindow(long handle, int index) { Moves.Add((handle, index)); numbers[handle] = index; return true; }
        public int? GetWindowDesktopNumber(long handle) => numbers.GetValueOrDefault(handle);
        public bool? IsWindowOnCurrent(long handle) => Pinned.Contains(handle) || GetWindowDesktopNumber(handle) == Current;
        public bool PinWindow(long handle) { PinCalls++; if (PinOk) Pinned.Add(handle); return PinOk; }
        public bool UnpinWindow(long handle)
        {
            Unpins.Add(handle);
            if (!UnpinOk) return false;
            if (!UnpinIgnored) Pinned.Remove(handle);
            return true;
        }
        public bool? IsPinnedWindow(long handle) { PinQueries++; return ReadPinState ? Pinned.Contains(handle) : null; }
        public int PinQueries { get; private set; }
        public int? Create() => null;
        public void Dispose() { }
    }
}
