using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public class WorkspaceMoveTests
{
    private static readonly MonitorInfo Monitor =
        new("display", new(0, 0, 1000, 800), new(0, 0, 1000, 760), true, 96, "Main", "A");

    private static (Workspace Ws, WorkspaceItem[] Items) Grid(int count)
    {
        var items = Enumerable.Range(0, count).Select(n => { var i = Build.App("app.exe", "App " + n); i.Window = null; return i; }).ToArray();
        var ws = new Workspace { Items = [.. items] };
        WorkspacePlanEditor.SetPreset(ws, 0, Monitor, ZonePreset.Grid);
        for (int n = 0; n < count; n++) WorkspacePlanEditor.Place(ws, items[n], 0, "A", n);
        return (ws, items);
    }

    private static int ZoneOf(WorkspaceItem item) => item.Window!.Zone!.ZoneIndex;

    [Fact]
    public void Dropping_on_an_occupied_zone_swaps_the_two_apps()
    {
        var (ws, items) = Grid(4);
        WorkspacePlanEditor.Move(ws, items[0], 0, "A", 3);
        Assert.Equal(3, ZoneOf(items[0]));
        Assert.Equal(0, ZoneOf(items[3]));
        Assert.Equal(1, ZoneOf(items[1]));
        Assert.Equal(2, ZoneOf(items[2]));
    }

    [Fact]
    public void Dropping_on_its_own_zone_changes_nothing()
    {
        var (ws, items) = Grid(2);
        var before = items[1].Window!.Zone;
        WorkspacePlanEditor.Move(ws, items[1], 0, "A", 1);
        Assert.Equal(before, items[1].Window!.Zone);
    }

    [Fact]
    public void An_app_from_the_tray_goes_on_top_of_an_occupied_zone()
    {
        var (ws, items) = Grid(1);
        var extra = Build.App("chat.exe", "Chat"); extra.Window = null; ws.Items.Add(extra);
        WorkspacePlanEditor.Move(ws, extra, 0, "A", 0);
        Assert.Equal(0, ZoneOf(extra));
        Assert.Equal(0, extra.Window!.Zone!.Slot);
        Assert.Equal(0, ZoneOf(items[0]));
        Assert.Equal(1, items[0].Window!.Zone!.Slot);
    }

    [Fact]
    public void Unplace_keeps_a_real_position_and_drops_an_empty_one()
    {
        var placed = Build.App("app.exe", "Placed", new(100, 100, 400, 300));
        placed.Window!.Zone = new(0, "A", ZonePreset.Grid, 2);
        WorkspacePlanEditor.Unplace(placed);
        Assert.NotNull(placed.Window);
        Assert.Null(placed.Window!.Zone);
        Assert.Equal(new PixelRect(100, 100, 400, 300), placed.Window.Rect);

        var never = Build.App("app.exe", "Never");
        never.Window = new SavedWindow { Zone = new(0, "A", ZonePreset.Grid, 1) };
        WorkspacePlanEditor.Unplace(never);
        Assert.Null(never.Window);
    }

    [Fact]
    public void Changing_layout_spreads_apps_to_the_nearest_empty_zones()
    {
        var (ws, items) = Grid(4);
        // Grid -> Halves: left column (0, 2) goes left, right column (1, 3) goes right.
        WorkspacePlanEditor.SetPreset(ws, 0, Monitor, ZonePreset.Halves);
        Assert.Equal(0, ZoneOf(items[0]));
        Assert.Equal(1, ZoneOf(items[1]));
        Assert.Equal(0, ZoneOf(items[2]));
        Assert.Equal(1, ZoneOf(items[3]));
        // Halves -> Thirds: the two apps that shared a zone now get their own when one is free.
        WorkspacePlanEditor.SetPreset(ws, 0, Monitor, ZonePreset.Thirds);
        Assert.Equal(3, items.Select(ZoneOf).Distinct().Count());
    }
}
