using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class Task059EditorFlowTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void New_workspace_click_opens_the_editor_and_the_flyout_keeps_capture()
    {
        var page = XDocument.Parse(Source("Views", "WorkspacesPage.xaml"));
        var split = Assert.Single(page.Descendants(), e =>
            e.Name.LocalName == "SplitButton" && (string?)e.Attribute(Xaml + "Name") == "NewWorkspace");
        var flyout = Assert.Single(split.Descendants(), e => e.Name.LocalName == "MenuFlyout");
        var item = Assert.Single(flyout.Descendants(), e => e.Name.LocalName == "MenuFlyoutItem");
        Assert.Equal("From open windows", (string?)item.Attribute("Text"));
        Assert.Equal("{Binding NewFromWindowsCommand}", (string?)item.Attribute("Command"));
        Assert.DoesNotContain(page.Descendants(), e => (string?)e.Attribute("Text") is "Empty workspace" or "Start empty");

        var code = Source("Views", "WorkspacesPage.xaml.cs");
        Assert.Contains("vm.NewEmptyCommand.Execute(null)", code);
        Assert.DoesNotContain("vm.NewFromWindowsCommand.Execute(null)", code);
    }

    [Fact]
    public void New_workspace_gets_its_normal_look_back_when_it_is_enabled_again()
    {
        Assert.Contains("IsEnabledChanged=\"NewWorkspace_IsEnabledChanged\"", Source("Views", "WorkspacesPage.xaml"));
        var code = Source("Views", "WorkspacesPage.xaml.cs");
        Assert.Contains("VisualStateManager.GoToState(NewWorkspace, \"Normal\", false);", code);
        Assert.Contains("NewWorkspace.ClearValue(Control.BackgroundProperty);", code);
        Assert.Contains("else NewWorkspace.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);", code);
    }

    [Fact]
    public void Empty_state_offers_the_editor_first_and_capture_second()
    {
        var page = XDocument.Parse(Source("Views", "WorkspacesPage.xaml"));
        var empty = Assert.Single(page.Descendants(), e =>
            e.Name.LocalName == "Button" && (string?)e.Attribute(Xaml + "Name") == "EmptyStateButton");
        Assert.Equal("New workspace", (string?)empty.Attribute("Content"));
        Assert.Equal("{Binding NewEmptyCommand}", (string?)empty.Attribute("Command"));
        Assert.Equal("{StaticResource AccentButtonStyle}", (string?)empty.Attribute("Style"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "Button" &&
            (string?)e.Attribute("Content") == "Save open windows" &&
            (string?)e.Attribute("Command") == "{Binding NewFromWindowsCommand}");
    }

    [Fact]
    public void Tour_describes_the_editor_instead_of_saving_open_windows()
    {
        var tour = Source("Tour", "TourStateMachine.cs");
        Assert.Contains("\"Create a workspace\"", tour);
        Assert.Contains("Choose a layout for each monitor", tour);
        Assert.Contains("Create a workspace here; Open will bring it back later.", tour);
        Assert.DoesNotContain("Start here: save the windows you have open now", tour);
    }

    [Fact]
    public void Card_click_opens_the_editor_and_a_visible_edit_layout_button_is_keyboard_reachable()
    {
        var page = XDocument.Parse(Source("Views", "WorkspacesPage.xaml"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "Border" &&
            (string?)e.Attribute("Tapped") == "WorkspaceCard_Tapped");
        var edit = Assert.Single(page.Descendants(), e => e.Name.LocalName == "Button" &&
            (string?)e.Attribute("Content") == "Edit layout");
        Assert.Equal("{Binding EditCommand}", (string?)edit.Attribute("Command"));
        Assert.Equal("{x:Bind EditLayoutAutomationName, Mode=OneWay}", (string?)edit.Attribute("AutomationProperties.Name"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "MenuFlyoutItem" &&
            (string?)e.Attribute("Text") == "Edit" && (string?)e.Attribute("Command") == "{Binding EditCommand}");

        var code = Source("Views", "WorkspacesPage.xaml.cs");
        Assert.Contains("WorkspaceCard_Tapped", code);
        Assert.Contains("IsInsideButton", code);
        Assert.Contains("node is Button", code);
        Assert.Contains("workspace.EditCommand.Execute(null)", code);
        Assert.Contains("Edit layout for ", Source("ViewModels", "WorkspaceViewModel.cs"));
    }

    [Fact]
    public void Editor_hosts_the_app_panel_and_new_app_drags_have_their_own_key()
    {
        var page = XDocument.Parse(Source("Views", "WorkspaceEditor.xaml"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "WorkspaceAppSearch");
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "Grid" &&
            (string?)e.Attribute(Xaml + "Name") == "EditorContent" &&
            (string?)e.Attribute("SizeChanged") == "EditorContent_SizeChanged");
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "StackPanel" &&
            (string?)e.Attribute(Xaml + "Name") == "TrayArea" && (string?)e.Attribute("AllowDrop") == "True");

        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("WorkspaceAppSearch.NewAppDragKey", code);
        Assert.Contains("AddNewApp(", code);
        Assert.Contains("ZoneChoiceList.Build(workspace.Model, desktop, monitors)", code);
        Assert.Contains("WorkspaceItemFactory.FromItem(selected)", code);
        Assert.Contains("ApplyLayout(", code);
        Assert.Contains("EditorPanelLayout.ForWidth", code);
        Assert.Contains("SearchPanel.SetListHeight", code);
        Assert.Contains("Grid.SetColumn(SearchPanel", code);
        Assert.Contains("Grid.SetRow(SearchPanel", code);
        Assert.Contains("Tray_Drop", code);
    }

    [Fact]
    public void Search_panel_reuses_picker_sources_and_has_keyboard_drag_and_states()
    {
        var page = XDocument.Parse(Source("Views", "WorkspaceAppSearch.xaml"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "TextBox" &&
            (string?)e.Attribute("AutomationProperties.Name") == "Search apps to add");
        var list = Assert.Single(page.Descendants(), e => e.Name.LocalName == "ListView");
        Assert.Equal("Apps to add", (string?)list.Attribute("AutomationProperties.Name"));
        Assert.Equal("True", (string?)list.Attribute("CanDragItems"));
        Assert.Equal("ResultsDragStarting", (string?)list.Attribute("DragItemsStarting"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "TextBlock" &&
            (string?)e.Attribute("Text") == "{Binding Detail}");

        var code = Source("Views", "WorkspaceAppSearch.xaml.cs");
        foreach (var contract in new[] { "VirtualKey.Down", "VirtualKey.Enter", "NewAppDragKey",
                     "No apps match your search.", "Loading apps", "AutomationProperties.SetName" })
            Assert.Contains(contract, code);
        Assert.Contains("AppPickerKeys.DownSelection", code);
        Assert.Contains("LoadAppSourcesAsync", Source("Services", "UserInteraction.cs"));
        Assert.Contains("AppPickerSources.LoadAllAsync", Source("Services", "UserInteraction.cs"));
        Assert.Contains("OpenWindowAppChoices.Read", Source("Services", "UserInteraction.cs"));
    }
}
