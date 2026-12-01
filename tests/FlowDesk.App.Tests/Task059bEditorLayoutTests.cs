using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class Task059bEditorLayoutTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Monitor_canvas_never_reports_child_extents_as_its_desired_width()
    {
        var page = XDocument.Parse(Source("Views", "WorkspaceEditor.xaml"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "MonitorCanvas");
        Assert.DoesNotContain(page.Descendants(), e => e.Name.LocalName == "Canvas");
        var canvas = Source("Views", "MonitorCanvas.cs");
        Assert.Contains("MeasureOverride", canvas);
        Assert.Contains("return new Size(0,", canvas);
    }

    [Fact]
    public void Panel_layout_comes_from_the_pure_helper_not_a_fixed_breakpoint()
    {
        var code = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("EditorPanelLayout.ForWidth(width)", code);
        Assert.Contains("panelLayout.CanvasWidth", code);
        Assert.Contains("SearchPanel.SetListHeight(layout.AppListHeight)", code);
        Assert.DoesNotContain("width < 900", code);
        Assert.DoesNotContain("new GridLength(narrow ? 0 : 300)", code);
    }

    [Fact]
    public void Enter_on_a_result_opens_the_zone_menu_even_when_the_item_handles_it()
    {
        var view = Source("Views", "WorkspaceAppSearch.xaml.cs");
        Assert.Contains("Results.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(ResultsKeyDown), handledEventsToo: true)", view);
        Assert.Contains("VirtualKey.Enter", view);
        Assert.Contains("ZoneChoiceRequested?.Invoke", view);
        Assert.Contains("FocusChoice", view);
        var editor = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("menu.ShowAt(anchor)", editor);
        Assert.Contains("SearchPanel.FocusChoice(choice.Id)", editor);
        var page = XDocument.Parse(Source("Views", "WorkspaceAppSearch.xaml"));
        var list = Assert.Single(page.Descendants(), e => e.Name.LocalName == "ListView");
        Assert.Null(list.Attribute("KeyDown"));
        Assert.Null(list.Attribute("IsItemClickEnabled"));
        Assert.DoesNotContain("ItemClick", view);
    }
}
