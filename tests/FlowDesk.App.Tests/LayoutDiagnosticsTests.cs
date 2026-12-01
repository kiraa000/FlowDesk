using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class LayoutDiagnosticsTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Layout_dump_is_env_gated_and_debounced()
    {
        var code = Source("Services", "LayoutDiagnostics.cs");
        Assert.Contains("FLOWDESK_LAYOUT_DIAGNOSTICS_LOG", code);
        Assert.Contains("Environment.GetEnvironmentVariable", code);
        Assert.Contains("TimeSpan.FromMilliseconds(300)", code);
        Assert.Contains("File.AppendAllText", code);
        Assert.Contains("if (layoutDiagnostics is null) return;", Source("MainWindow.Layout.cs"));
        Assert.Contains("Root.SizeChanged += (_, _) => layoutDiagnostics?.Schedule(\"size\")", Source("MainWindow.Layout.cs"));
    }

    [Fact]
    public void Layout_dump_reports_the_required_elements_and_numbers()
    {
        var code = Source("Services", "LayoutDiagnostics.cs");
        foreach (var contract in new[] { "ActualOffset", "TransformToVisual", "ViewportWidth", "ExtentWidth",
                     "ScrollableWidth", "HorizontalOffset", "RasterizationScale", "DisplayMode", "IsPaneOpen",
                     "AutoRow", "PageFrame", "PageScrollViewer", "PageRootStackPanel" })
            Assert.Contains(contract, code);
        var shell = XDocument.Parse(Source("MainWindow.xaml"));
        Assert.Contains(shell.Descendants(), e => e.Name.LocalName == "Grid" &&
            (string?)e.Attribute(Xaml + "Name") == "NavigationContent");
        Assert.Contains("ScheduleLayoutDump(\"navigate\")", Source("MainWindow.xaml.cs"));
    }
}
