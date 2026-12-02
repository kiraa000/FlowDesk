using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public class WindowResizeTests
{
    private static readonly PixelRect Wide = new(0, 0, 2560, 1400);
    private static readonly PixelRect Small = new(0, 0, 1920, 1040);

    [Fact]
    public void A_floating_window_keeps_its_size_and_relative_place_on_a_new_screen()
    {
        var r = DisplayMapper.Relocate(new(1000, 400, 800, 600), Wide, Small);
        Assert.Equal(800, r.Width);
        Assert.Equal(600, r.Height);
        // Same center fraction: (1400/2560, 700/1400) -> (1050, 520).
        Assert.Equal(1050, r.X + r.Width / 2);
        Assert.Equal(520, r.Y + r.Height / 2);
    }

    [Fact]
    public void A_DPI_change_keeps_the_window_the_same_real_size()
    {
        var r = DisplayMapper.Relocate(new(100, 100, 800, 600), Wide, Small, fromDpi: 144, toDpi: 96);
        Assert.Equal(533, r.Width);
        Assert.Equal(400, r.Height);
    }

    [Fact]
    public void Snapped_and_full_windows_keep_their_share_of_the_screen()
    {
        var third = DisplayMapper.Relocate(new(0, 0, 853, 1400), Wide, Small);
        Assert.Equal(640, third.Width);
        Assert.Equal(1040, third.Height);
        var full = DisplayMapper.Relocate(new(10, 0, 2540, 1400), Wide, Small);
        Assert.InRange(full.Width, 1900, 1920);
    }

    [Fact]
    public async Task A_window_with_a_minimum_size_stays_on_screen_in_a_small_right_zone()
    {
        var sys = new FakeWindowSystem();
        var window = sys.Add("chat.exe", "Chat", desktopIndex: 0);
        var desktops = new FakeVirtualDesktops { Count = 5, Current = 0 };
        desktops.DesktopNumbers[window.Handle] = 0;
        sys.MinSize[window.Handle] = (940, 500);
        var launcher = new FakeLauncher(sys);
        var item = Build.App("chat.exe", "Chat");
        var work = sys.Monitors[0].WorkArea;
        item.Window!.Zone = new(0, sys.Monitors[0].Device, ZonePreset.Thirds, 2);

        await new WorkspaceRestorer(sys, launcher, new(), launcher.Delay, desktops: desktops)
            .RestoreAsync(new Workspace { Items = [item] }, Build.Fast());

        var final = sys.Get(window.Handle)!.NormalRect;
        Assert.Equal(940, final.Width);
        Assert.True(final.Right <= work.Right + 16, $"window spills off screen: {final}");
    }
}
