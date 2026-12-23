using System.Text.Json;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public class WorkspaceZoneTests
{
    [Fact]
    public void Position_capture_preserves_zone_without_sharing_mutable_window_state()
    {
        var sys = new FakeWindowSystem();
        var window = sys.Add("code.exe", "Project");
        var previous = new SavedWindow { Zone = new(1, "A", ZonePreset.Thirds, 2) };
        var saved = FlowDesk.Core.Capture.WorkspaceCapture.ToSaved(window, 0, sys.Monitors, previous);
        Assert.Equal(previous.Zone, saved.Zone);
        Assert.NotSame(previous.Zone, saved.Zone);
    }
    [Fact]
    public void The_editor_starts_on_the_first_desktop_with_an_app()
    {
        var third = Build.App("code.exe", "Project"); third.Window!.DesktopIndex = 2;
        var fourth = Build.App("chat.exe", "Chat"); fourth.Window!.DesktopIndex = 0; fourth.Window.Zone = new(3, "A", ZonePreset.Halves, 0);
        var unplaced = Build.App("notes.exe", "Notes"); unplaced.Window = null;
        Assert.Equal(2, WorkspacePlanEditor.FirstUsedDesktop(new Workspace { Items = [unplaced, fourth, third] }));
        Assert.Equal(3, WorkspacePlanEditor.FirstUsedDesktop(new Workspace { Items = [fourth] }));
        Assert.Equal(0, WorkspacePlanEditor.FirstUsedDesktop(new Workspace { Items = [unplaced] }));
        Assert.Equal(0, WorkspacePlanEditor.FirstUsedDesktop(new Workspace()));
    }
    [Fact]
    public void Editing_is_layout_first_allows_duplicate_apps_and_only_explicitly_snaps_legacy_items()
    {
        var monitor = new MonitorInfo("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");
        var legacy = Build.App("code.exe", "Project", new(600, 0, 400, 760));
        legacy.Window!.MonitorDevice = "display";
        var duplicate = Build.App("code.exe", "Other"); duplicate.Window = null;
        var ws = new Workspace { Items = [legacy, duplicate] };
        Assert.Throws<InvalidOperationException>(() => WorkspacePlanEditor.Place(ws, duplicate, 0, "A", 0));
        WorkspacePlanEditor.SetPreset(ws, 0, monitor, ZonePreset.Halves);
        Assert.Equal(1, legacy.Window.Zone!.ZoneIndex);
        WorkspacePlanEditor.Place(ws, duplicate, 0, "A", 1);
        Assert.Equal(1, duplicate.Window!.Zone!.Slot);
        Assert.NotEqual(legacy.Id, duplicate.Id);
        WorkspacePlanEditor.SetPreset(ws, 0, monitor, ZonePreset.Full);
        Assert.All(ws.Items, i => Assert.Equal(0, i.Window!.Zone!.ZoneIndex));
        Assert.NotEqual(ws.Items[0].Window!.Zone!.Slot, ws.Items[1].Window!.Zone!.Slot);
    }

    [Fact]
    public void Capture_fits_windows_without_changing_other_workspaces()
    {
        var monitor = new MonitorInfo("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");
        var a = Build.App("code.exe", "One", new(0, 0, 500, 760));
        var b = Build.App("code.exe", "Two", new(500, 0, 500, 760));
        var c = Build.App("chat.exe", "Tiny", new(10, 10, 30, 30));
        foreach (var i in new[] { a, b, c }) i.Window!.MonitorDevice = monitor.Device;
        var ws = new Workspace { Items = [a, b, c] };
        WorkspacePlanEditor.FitCaptured(ws, [monitor]);
        Assert.Equal(ZonePreset.Halves, ws.Desktops[0].Monitors[0].Preset);
        Assert.Equal(0, a.Window!.Zone!.ZoneIndex); Assert.Equal(1, b.Window!.Zone!.ZoneIndex);
        // A freeform window keeps its captured pixels and monitor, but gets no zone.
        Assert.NotNull(c.Window);
        Assert.Null(c.Window!.Zone);
        Assert.Equal(new PixelRect(10, 10, 30, 30), c.Window.Rect);
        Assert.Equal(monitor.Device, c.Window.MonitorDevice);
    }

    [Fact]
    public void Fit_reuses_the_desktop_monitor_plan_instead_of_adding_a_duplicate()
    {
        var monitor = new MonitorInfo("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");
        var a = Build.App("code.exe", "One", new(0, 0, 500, 760));
        a.Window!.MonitorDevice = monitor.Device;
        var ws = new Workspace { Items = [a] };
        WorkspacePlanEditor.FitCaptured(ws, [monitor]);
        WorkspacePlanEditor.FitCaptured(ws, [monitor]);
        Assert.Single(ws.Desktops[0].Monitors);
        Assert.Equal("A", ws.Desktops[0].Monitors[0].MonitorStableId);
        Assert.Equal(ZonePreset.Halves, ws.Desktops[0].Monitors[0].Preset);
    }
    [Fact]
    public void Legacy_json_remains_pixel_based_and_clone_is_independent()
    {
        var ws = JsonSerializer.Deserialize<Workspace>("""{"Name":"Old","Items":[{"Window":{"Rect":{"X":10,"Y":20,"Width":800,"Height":600}}}]}""")!;
        Assert.Empty(ws.Desktops);
        Assert.Null(ws.Items[0].Window!.Zone);
        Assert.Equal(new PixelRect(10, 20, 800, 600), ws.Clone().Items[0].Window!.Rect);
        ws.Desktops.Add(new() { Index = 0, Monitors = [new() { MonitorStableId = "A", Preset = ZonePreset.Halves }] });
        ws.Items[0].Window!.Zone = new(0, "A", ZonePreset.Halves, 1);
        var copy = JsonSerializer.Deserialize<Workspace>(JsonSerializer.Serialize(ws))!.Clone();
        copy.Desktops[0].Monitors[0].Preset = ZonePreset.Grid;
        Assert.Equal(ZonePreset.Halves, ws.Desktops[0].Monitors[0].Preset);
        Assert.Equal(ws.Items[0].Window!.Zone, copy.Items[0].Window!.Zone);
        Assert.NotSame(ws.Items[0].Window!.Zone, copy.Items[0].Window!.Zone);
    }

    [Theory]
    [InlineData(ZonePreset.Full)]
    [InlineData(ZonePreset.Halves)]
    [InlineData(ZonePreset.Thirds)]
    [InlineData(ZonePreset.MainSide)]
    [InlineData(ZonePreset.Grid)]
    public void Zones_partition_odd_negative_work_area(ZonePreset preset)
    {
        var area = new PixelRect(-1919, -200, 1919, 1039);
        var zones = Enumerable.Range(0, ZoneGeometry.Count(preset)).Select(i => ZoneGeometry.Rect(preset, i, area)).ToList();
        Assert.Equal(area.Area, zones.Sum(z => z.Area));
        foreach (var zone in zones) Assert.Equal(zone, zone.Intersect(area));
        for (int i = 0; i < zones.Count; i++)
            for (int j = i + 1; j < zones.Count; j++) Assert.Equal(0, zones[i].Intersect(zones[j]).Area);
        Assert.Throws<ArgumentOutOfRangeException>(() => ZoneGeometry.Rect(preset, zones.Count, area));
    }

    [Theory]
    [InlineData(ZonePreset.Full)]
    [InlineData(ZonePreset.Halves)]
    [InlineData(ZonePreset.Thirds)]
    [InlineData(ZonePreset.MainSide)]
    [InlineData(ZonePreset.Grid)]
    public void Fit_recognizes_each_preset_and_leaves_tiny_windows_unplaced(ZonePreset preset)
    {
        var area = new PixelRect(0, 0, 1920, 1040);
        var rects = Enumerable.Range(0, ZoneGeometry.Count(preset)).Select(i => ZoneGeometry.Rect(preset, i, area)).ToList();
        rects.Add(new(20, 20, 40, 40));
        var fit = PresetFit.Best(rects, area);
        Assert.Equal(preset, fit.Preset);
        Assert.Equal(Enumerable.Range(0, rects.Count - 1).Select(i => (int?)i).Append(null), fit.Zones);
    }

    [Theory]
    [InlineData(ZonePreset.Full)]
    [InlineData(ZonePreset.Halves)]
    [InlineData(ZonePreset.Thirds)]
    [InlineData(ZonePreset.MainSide)]
    [InlineData(ZonePreset.Grid)]
    public void Fit_recognizes_snapped_windows_with_invisible_borders(ZonePreset preset)
    {
        // Captured rectangles include the invisible resize borders: they reach over the neighbour and the screen edge.
        foreach (var area in new[] { new PixelRect(0, 0, 1366, 728), new PixelRect(-2560, 0, 2560, 1380) })
        {
            var rects = Enumerable.Range(0, ZoneGeometry.Count(preset)).Select(i => ZoneGeometry.Rect(preset, i, area))
                .Select(r => new PixelRect(r.X - 8, r.Y, r.Width + 16, r.Height + 8)).ToList();
            var fit = PresetFit.Best(rects, area);
            Assert.Equal(preset, fit.Preset);
            Assert.Equal(Enumerable.Range(0, rects.Count).Select(i => (int?)i), fit.Zones);
        }
    }

    [Fact]
    public void Capture_keeps_a_quarter_beside_a_half_at_its_own_size()
    {
        var monitor = new MonitorInfo("display", new(0, 0, 2560, 1440), new(0, 0, 2560, 1440), true, 96, "Main", "A");
        var half = Build.App("code.exe", "Half", new(0, 0, 1280, 1440));
        var quarter = Build.App("chat.exe", "Quarter", new(1280, 0, 1280, 720));
        foreach (var i in new[] { half, quarter }) i.Window!.MonitorDevice = monitor.Device;
        var ws = new Workspace { Items = [half, quarter] };
        WorkspacePlanEditor.FitCaptured(ws, [monitor]);
        Assert.Equal(ZonePreset.Halves, ws.Desktops[0].Monitors[0].Preset);
        Assert.Equal(0, half.Window!.Zone!.ZoneIndex);
        Assert.Null(quarter.Window!.Zone);
        Assert.Equal(new PixelRect(1280, 0, 1280, 720), quarter.Window.Rect);
    }

    [Theory]
    [InlineData(1000, true)] // 83% of the left half
    [InlineData(900, false)] // 75%
    public void Fit_needs_a_window_that_nearly_fills_the_zone(int height, bool placed)
    {
        var fit = PresetFit.Best([new(0, 0, 1000, height)], new PixelRect(0, 0, 2000, 1200));
        Assert.Equal(placed ? 0 : (int?)null, fit.Zones[0]);
    }

    [Fact]
    public void Fold_uses_free_zones_keeps_order_and_does_not_mutate_saved_zones()
    {
        var live = new MonitorInfo("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");
        List<DesktopPlan> plans = [new() { Monitors = [new() { MonitorStableId = "A", Preset = ZonePreset.Thirds }, new() { MonitorStableId = "B", MonitorName = "Monitor 2", Preset = ZonePreset.Halves }] }];
        ZoneRef[] zones = [new(0, "A", ZonePreset.Thirds, 0), new(0, "B", ZonePreset.Halves, 1), new(0, "B", ZonePreset.Halves, 0)];
        var fold = MonitorFold.Map(plans, [live], zones);
        Assert.Equal(new[] { 0, 1, 2 }, fold.Zones.Select(z => z.ZoneIndex));
        Assert.Equal(0, fold.Zones[1].Source.ZoneIndex);
        Assert.Contains("Monitor 2 is not connected: 2 apps moved to Main.", fold.Notes);
        Assert.Equal("B", zones[1].MonitorStableId);
    }

    [Fact]
    public void Fold_tolerates_two_live_monitors_with_the_same_identity()
    {
        var first = new MonitorInfo("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");
        var clone = new MonitorInfo("display2", new(1000, 0, 1000, 800), new(1000, 0, 1000, 760), false, 96, "Clone", "A");
        List<DesktopPlan> plans = [new() { Monitors = [new() { MonitorStableId = "A", Preset = ZonePreset.Halves }] }];
        ZoneRef[] zones = [new(0, "A", ZonePreset.Halves, 1)];
        var fold = MonitorFold.Map(plans, [first, clone], zones);
        Assert.Single(fold.Zones);
        Assert.Equal(first.Device, fold.Zones[0].Monitor.Device);
        Assert.Empty(fold.Notes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restore_creates_desktops_in_order_or_folds_to_last_without_switching(bool createFails)
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        var vd = new FakeVirtualDesktops { CreateFails = createFails };
        var w = sys.Add("code.exe", "Project", desktopIndex: 0);
        vd.DesktopNumbers[w.Handle] = 0;
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(3, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var oldRect = item.Window.Rect;
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: vd)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        Assert.Equal(createFails ? 1 : 3, vd.CreateCalls);
        Assert.Equal(createFails ? 0 : 3, vd.DesktopNumbers[w.Handle]);
        Assert.Equal(DisplayMapper.ToOuter(ZoneGeometry.Rect(ZonePreset.Halves, 1, sys.Monitors[0].WorkArea),
            sys.GetInvisibleBorders(w.Handle)), sys.Placed.Last().Rect);
        Assert.Equal(oldRect, item.Window.Rect);
        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(createFails, report.PlacementNotes.Any());
        Assert.Empty(vd.Gotos);
    }

    [Fact]
    public async Task Huge_zone_desktop_index_creates_at_most_the_small_cap()
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        var vd = new FakeVirtualDesktops { Count = 1 };
        var w = sys.Add("code.exe", "Project", desktopIndex: 0);
        vd.DesktopNumbers[w.Handle] = 0;
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(1000, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: vd)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        // One open never creates more than the small cap, even though stored indexes may go up to 19.
        Assert.Equal(WorkspaceLimits.MaxCreatedDesktops, vd.CreateCalls);
        Assert.True(vd.DesktopNumbers[w.Handle] <= WorkspaceLimits.MaxCreatedDesktops,
            $"window moved to desktop {vd.DesktopNumbers[w.Handle]}");
        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Zone_on_desktop_0_succeeds_when_desktop_backend_is_unavailable(bool provideUnavailableBackend)
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        var w = sys.Add("code.exe", "Project");
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        FakeVirtualDesktops? fake = provideUnavailableBackend ? new FakeVirtualDesktops { Available = false } : null;
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: fake)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(1, report.Placed);
        Assert.Empty(report.PlacementNotes);
        Assert.Contains(sys.Placed, p => p.Handle == w.Handle);
    }

    [Fact]
    public async Task Zone_on_a_later_desktop_still_reports_the_missing_desktop_backend()
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        sys.Add("code.exe", "Project");
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(1, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        Assert.Equal(ItemOutcome.PlaceDenied, report.Items[0].Outcome);
        Assert.Contains("desktop moves are unavailable", report.Items[0].Detail);
    }

    [Fact]
    public async Task Zone_on_desktop_0_denies_a_window_known_to_be_on_another_desktop_without_backend()
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        sys.Add("code.exe", "Project", desktopIndex: 2);
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        Assert.Equal(ItemOutcome.PlaceDenied, report.Items[0].Outcome);
        Assert.Contains("desktop moves are unavailable", report.Items[0].Detail);
    }

    [Fact]
    public async Task Failed_zone_open_removes_desktops_created_by_this_open()
    {
        var sys = new FakeWindowSystem();
        var launcher = new FakeLauncher(sys);
        var vd = new FakeVirtualDesktops { Count = 1, MoveFails = true };
        var w = sys.Add("code.exe", "Project", desktopIndex: 0);
        vd.DesktopNumbers[w.Handle] = 0;
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(3, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: vd)
            .RestoreAsync(new() { Items = [item] }, Build.Fast());
        Assert.Equal(3, vd.CreateCalls);
        Assert.Equal(ItemOutcome.PlaceDenied, report.Items[0].Outcome);
        Assert.Equal([3, 2, 1], vd.Removed.Select(r => r.Index).ToArray());
        Assert.Equal(1, vd.Count);
    }
}
