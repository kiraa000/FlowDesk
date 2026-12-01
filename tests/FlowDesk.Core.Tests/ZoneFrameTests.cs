using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

/// <summary>
/// A zone describes the VISIBLE frame; SetWindowPos uses the outer frame. Zone restore must add the
/// invisible resize borders so the frame the user sees fills the zone (FINDINGS-A L1).
/// </summary>
public sealed class ZoneFrameTests
{
    private static Workspace Workspace(WorkspaceItem item) => new() { Items = [item] };

    private static PixelRect Visible(PixelRect outer, (int L, int T, int R, int B) b) =>
        new(outer.X + b.L, outer.Y + b.T, outer.Width - b.L - b.R, outer.Height - b.T - b.B);

    private static (FakeWindowSystem Sys, FakeLauncher Launcher, FakeVirtualDesktops Desktops, WindowInfo Window) Setup(
        WindowShow show = WindowShow.Normal)
    {
        var sys = new FakeWindowSystem();
        var window = sys.Add("code.exe", "Project", desktopIndex: 0, show: show);
        var desktops = new FakeVirtualDesktops { Count = 5, Current = 0 };
        desktops.DesktopNumbers[window.Handle] = 0;
        return (sys, new FakeLauncher(sys), desktops, window);
    }

    [Fact]
    public async Task Zone_restore_places_the_visible_frame_exactly_on_the_zone()
    {
        var (sys, launcher, desktops, window) = Setup();
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var zone = ZoneGeometry.Rect(ZonePreset.Halves, 1, sys.Monitors[0].WorkArea);

        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(Workspace(item), Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        var borders = sys.GetInvisibleBorders(window.Handle);
        var outer = Assert.Single(sys.Placed).Rect;
        Assert.Equal(DisplayMapper.ToOuter(zone, borders), outer);
        Assert.Equal(zone, Visible(outer, borders));
    }

    [Fact]
    public async Task Minimized_window_is_restored_once_and_then_re_placed_with_its_borders()
    {
        var sys = new FakeWindowSystem { BordersOnlyWhenNormal = true, InvisibleBorders = (8, 0, 8, 8) };
        var window = sys.Add("code.exe", "Project", desktopIndex: 0, show: WindowShow.Minimized);
        var desktops = new FakeVirtualDesktops { Count = 5, Current = 0 };
        desktops.DesktopNumbers[window.Handle] = 0;
        var launcher = new FakeLauncher(sys);
        var item = Build.App("code.exe", "Project");
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Halves, 1);
        var zone = ZoneGeometry.Rect(ZonePreset.Halves, 1, sys.Monitors[0].WorkArea);

        var report = await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(Workspace(item), Build.Fast());

        Assert.Equal(ItemOutcome.Reused, report.Items[0].Outcome);
        Assert.Equal(WindowShow.Normal, sys.Get(window.Handle)!.Show);
        Assert.Equal(DisplayMapper.ToOuter(zone, (8, 0, 8, 8)), sys.Get(window.Handle)!.NormalRect);
        Assert.Equal(zone, Visible(sys.Get(window.Handle)!.NormalRect, (8, 0, 8, 8)));
    }

    [Fact]
    public async Task Maximized_zone_restores_as_a_normal_window_that_fills_the_zone()
    {
        var (sys, launcher, desktops, window) = Setup();
        var item = Build.App("code.exe", "Project", show: WindowShow.Maximized);
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Full, 0);
        var zone = ZoneGeometry.Rect(ZonePreset.Full, 0, sys.Monitors[0].WorkArea);

        await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(Workspace(item), Build.Fast());

        Assert.Equal(WindowShow.Normal, sys.Get(window.Handle)!.Show);
        Assert.Equal(zone, Visible(sys.Placed.Last().Rect, sys.GetInvisibleBorders(window.Handle)));
    }

    [Fact]
    public async Task Minimized_zone_is_still_minimized_after_placement()
    {
        var (sys, launcher, desktops, window) = Setup();
        var item = Build.App("code.exe", "Project", show: WindowShow.Minimized);
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Full, 0);

        await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(Workspace(item), Build.Fast());

        Assert.Equal(WindowShow.Minimized, sys.Get(window.Handle)!.Show);
        Assert.Equal(WindowShow.Minimized, sys.Placed.Last().Show);
    }

    [Fact]
    public async Task Freeform_window_without_a_zone_keeps_its_saved_outer_rect()
    {
        var (sys, launcher, desktops, window) = Setup();
        var item = Build.App("code.exe", "Project", new PixelRect(40, 50, 800, 600));

        await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(Workspace(item), Build.Fast());

        Assert.Null(item.Window!.Zone);
        Assert.Equal(new PixelRect(40, 50, 800, 600), sys.Get(window.Handle)!.NormalRect);
    }
}
