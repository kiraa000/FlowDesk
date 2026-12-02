using System.Xml.Linq;
using FlowDesk.App.Services;
using FlowDesk.Core.Restore;

namespace FlowDesk.App.Tests;

public class WorkspaceEditorTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Fold_notes_are_visible_in_the_restore_summary()
    {
        const string note = "Monitor 2 is not connected: 3 apps moved to Monitor 1.";
        var report = new RestoreReport([], TimeSpan.Zero) { PlacementNotes = [note] };
        Assert.Contains(note, RestoreReportText.Summary("Study", report).Message);
    }

    [Fact]
    public void Navigation_has_no_layout_page_and_workspaces_has_arrange_command()
    {
        var shell = XDocument.Parse(Source("MainWindow.xaml"));
        Assert.DoesNotContain(shell.Descendants(), e => (string?)e.Attribute("Tag") == "Layouts");
        var workspaces = XDocument.Parse(Source("Views", "WorkspacesPage.xaml"));
        Assert.Contains(workspaces.Descendants(), e => (string?)e.Attribute("Content") == "Arrange open windows");
        Assert.Contains("\"Arrange open windows\"", Source("Services", "CommandPaletteService.cs"));
    }

    [Fact]
    public void Delete_in_a_multi_window_zone_removes_the_visible_top_item()
    {
        // The top item (slot 0) is the one the zone shows, drags and was placed last (PlaceOnTop).
        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("Remove(items[0])", code);
        Assert.DoesNotContain("Remove(items[^1])", code);
        Assert.Contains("WorkspacePlanEditor.Move(", code);
        Assert.Contains("WorkspacePlanEditor.Unplace(", code);
        Assert.DoesNotContain("item.Window = null", code);
        // Buttons capture the pointer: zone and tray drags must be started explicitly.
        Assert.Contains("StartDragAsync(point)", code);
        Assert.Contains("EnableButtonDrag(button);", code);
        Assert.Contains("EnableButtonDrag(body);", code);
    }

    [Fact]
    public void Zone_automation_uses_the_friendly_monitor_name()
    {
        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("BuildZone(monitor,", code);
        Assert.Contains("MonitorFold.Label(monitor)}, zone", code);
        Assert.DoesNotContain("{monitorId}, zone", code);
    }

    [Fact]
    public void Add_app_returns_focus_to_the_button_that_opened_the_dialog()
    {
        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("PickAppAsync(sender as Control)", code);
        Assert.Contains("PickAppAsync(anchor, monitorId, zoneIndex)", code);
        Assert.Contains("RestoreFocusAfterDialog(invoker)", code);
        Assert.Contains("DispatcherQueuePriority.Low", code);
        Assert.Contains("Tag = new ZoneKey(monitorId, zoneIndex)", code);
        Assert.Contains("FindZoneButton(key)", code);
    }

    [Fact]
    public void Editor_exposes_keyboard_drag_drop_and_single_primary_action_contracts()
    {
        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        foreach (var contract in new[] { "VirtualKey.Delete", "VirtualKey.Left", "VirtualKey.Right", "VirtualKey.Control",
                     "AutomationProperties.SetName", "DragStarting", "DragOver", "button.Drop", "WorkspacePlanEditor.Place", "Undo_Click" })
            Assert.Contains(contract, code);
        var details = XDocument.Parse(Source("Views", "WorkspaceDetailsPage.xaml"));
        Assert.Single(details.Descendants(), e => (string?)e.Attribute("Style") == "{StaticResource AccentButtonStyle}");
        Assert.Contains(details.Descendants(), e => e.Name.LocalName == "WorkspaceEditor");
        Assert.DoesNotContain(details.Descendants(), e => (string?)e.Attribute("ItemsSource") == "{Binding Workspace.Items}");
    }
}
