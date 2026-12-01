using System.Globalization;
using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class PageScrollPanelTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Every_max_width_page_panel_is_wrapped_for_the_viewport()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views"), "*.xaml");
        int checkedPanels = 0;
        foreach (var file in files)
        {
            var doc = XDocument.Load(file);
            foreach (var stack in doc.Descendants().Where(e => e.Name.LocalName == "StackPanel" &&
                         double.TryParse((string?)e.Attribute("MaxWidth"), NumberStyles.Float,
                             CultureInfo.InvariantCulture, out var width) && width >= 900))
            {
                checkedPanels++;
                var host = stack.Parent;
                Assert.NotNull(host);
                Assert.Equal("PageScrollPanel", host!.Name.LocalName);
                var scroll = host.Parent;
                Assert.NotNull(scroll);
                Assert.Equal("ScrollViewer", scroll!.Name.LocalName);
                Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollBarVisibility"));
                Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollMode"));
            }
        }
        Assert.True(checkedPanels >= 9, $"Expected at least 9 page panels, found {checkedPanels}.");
    }

    [Fact]
    public void Host_reports_the_viewport_width_and_centres_the_max_width_child()
    {
        var code = Source("Views", "PageScrollPanel.cs");
        Assert.Contains("availableSize.Width", code);
        Assert.Contains("ViewportWidth()", code);
        Assert.Contains("ScrollViewer", code);
        Assert.Contains("PageScrollLayout.SlotWidth", code);
        Assert.Contains("PageScrollLayout.Left", code);
        Assert.Contains("MeasureOverride", code);
        Assert.Contains("ArrangeOverride", code);
    }
}
