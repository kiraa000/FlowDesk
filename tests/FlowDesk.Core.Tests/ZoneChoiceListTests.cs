using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public sealed class ZoneChoiceListTests
{
    private static MonitorInfo Monitor(string stableId, string name) =>
        new("\\\\.\\DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true, 96, name, stableId);

    [Fact]
    public void Lists_zones_of_the_current_desktop_by_friendly_monitor_name_then_the_tray()
    {
        var workspace = new Workspace { Desktops = [new DesktopPlan { Index = 0, Monitors =
        [
            new MonitorPlan { MonitorStableId = "m1", MonitorName = "Saved", Preset = ZonePreset.Halves },
            new MonitorPlan { MonitorStableId = "m2", MonitorName = "No layout", Preset = null },
        ] }] };
        var choices = ZoneChoiceList.Build(workspace, 0, [Monitor("m1", "Dell U2720Q")]);
        Assert.Equal(["Dell U2720Q, zone 1", "Dell U2720Q, zone 2", "Not placed yet"],
            choices.Select(c => c.Label));
        Assert.Equal([0, 1], choices.Where(c => c.IsPlaced).Select(c => c.ZoneIndex));
        Assert.All(choices.Where(c => c.IsPlaced), c => Assert.Equal("m1", c.MonitorStableId));
        Assert.False(choices[^1].IsPlaced);
    }

    [Fact]
    public void Falls_back_to_the_saved_monitor_name_when_it_is_not_connected()
    {
        var workspace = new Workspace { Desktops = [new DesktopPlan { Index = 0, Monitors =
        [
            new MonitorPlan { MonitorStableId = "saved", MonitorName = "Old panel", Preset = ZonePreset.Full },
        ] }] };
        var choice = Assert.Single(ZoneChoiceList.Build(workspace, 0, []), c => c.IsPlaced);
        Assert.Equal("Old panel, zone 1", choice.Label);
        Assert.Equal("saved", choice.MonitorStableId);
    }

    [Fact]
    public void Other_desktops_and_missing_layouts_offer_only_the_tray()
    {
        var workspace = new Workspace { Desktops = [new DesktopPlan { Index = 0, Monitors =
        [
            new MonitorPlan { MonitorStableId = "m1", MonitorName = "Dell", Preset = ZonePreset.Grid },
        ] }] };
        Assert.Equal(["Not placed yet"], ZoneChoiceList.Build(workspace, 1, []).Select(c => c.Label));
    }
}
