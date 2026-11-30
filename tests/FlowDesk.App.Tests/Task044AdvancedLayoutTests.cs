using System.Xml.Linq;

namespace FlowDesk.App.Tests;

// Source-contract guards for TASK-044; native rendering still needs the supervisor's live run.
public sealed class Task044AdvancedLayoutTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Services = "using:FlowDesk.App.Services";

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void EveryCardHasTheSameFixedIconColumnWithARealIconOrItsOwnGlyph()
    {
        var source = Source("Views", "AdvancedPage.xaml");
        var document = XDocument.Parse(source);
        var template = document.Descendants(X + "DataTemplate")
            .Single(e => e.Descendants().Any(d => d.Name.LocalName == "Image" &&
                d.Attribute(Services + "IconSource.Path") is not null));
        var card = template.Descendants().Single(e => e.Name.LocalName == "SettingsCard");

        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "SettingsCard.HeaderIcon");
        var header = card.Elements().Single(e => e.Name.LocalName == "SettingsCard.Header");
        var column = header.Descendants(X + "Grid").Single(e =>
            (string?)e.Attribute("Width") == "20" && (string?)e.Attribute("Height") == "20");
        var image = column.Elements(X + "Image").Single();
        Assert.Equal("{Binding IconPath}", (string?)image.Attribute(Services + "IconSource.Path"));
        Assert.Equal("{Binding IconExeName}", (string?)image.Attribute(Services + "IconSource.ExeName"));
        Assert.NotNull(image.Attribute(Services + "IconSource.Fallback"));
        var fallback = column.Elements(X + "FontIcon").Single();
        Assert.Equal("{Binding IconGlyph}", (string?)fallback.Attribute("Glyph"));

        // The Toolkit card uses the same 20 px column so all headers start at the same x.
        var headerWidths = document.Descendants(X + "Grid")
            .Where(e => (string?)e.Attribute("Width") == "20" && (string?)e.Attribute("Height") == "20").ToArray();
        Assert.Equal(2, headerWidths.Length);
        Assert.All(headerWidths, grid => Assert.Single(grid.Elements(X + "FontIcon")));

        // A real icon replaces the per-tool glyph; the generic AllApps list glyph must not appear.
        Assert.DoesNotContain("E71D", source);

        var links = document.Descendants(X + "HyperlinkButton")
            .Where(link => link.Attribute("NavigateUri") is not null).ToArray();
        Assert.Equal(2, links.Length);
        Assert.All(links, link =>
        {
            Assert.Equal("0", (string?)link.Attribute("Padding"));
            Assert.Equal("0,-2,0,0", (string?)link.Attribute("Margin"));
        });
    }

    [Fact]
    public void ToolViewModelExposesThePerToolFallbackGlyph()
    {
        Assert.Contains("public string IconGlyph => Tool.Glyph;", Source("ViewModels", "AdvancedViewModel.cs"));
    }

    [Fact]
    public void LayoutTileSelectionChangesOnlyFillAndBorder()
    {
        var document = XDocument.Parse(Source("Views", "ArrangeWindowsView.xaml"));
        var grid = document.Descendants(X + "GridView").Single();
        Assert.Equal("{StaticResource LayoutTileContainerStyle}", (string?)grid.Attribute("ItemContainerStyle"));
        var style = document.Descendants(X + "Style")
            .Single(e => (string?)e.Attribute(Xaml + "Key") == "LayoutTileContainerStyle");
        Assert.Equal("GridViewItem", (string?)style.Attribute("TargetType"));

        var template = style.Descendants(X + "ControlTemplate").Single();
        var selection = template.Elements(X + "Border").Single(e => (string?)e.Attribute(Xaml + "Name") == "SelectionVisual");
        Assert.Equal("2", (string?)selection.Attribute("BorderThickness"));
        Assert.Equal("2", (string?)selection.Attribute("Padding"));

        var content = template.Descendants(X + "ContentPresenter").Single();
        Assert.Equal("{TemplateBinding Content}", (string?)content.Attribute("Content"));
        Assert.Equal("{TemplateBinding HorizontalContentAlignment}", (string?)content.Attribute("HorizontalAlignment"));
        Assert.Equal("{TemplateBinding VerticalContentAlignment}", (string?)content.Attribute("VerticalAlignment"));

        var setters = template.Descendants(X + "Setter").ToArray();
        Assert.NotEmpty(setters);
        foreach (var setter in setters)
        {
            string target = (string?)setter.Attribute("Target") ?? "";
            Assert.StartsWith("SelectionVisual.", target);
            Assert.True(target.EndsWith(".Background", StringComparison.Ordinal)
                || target.EndsWith(".BorderBrush", StringComparison.Ordinal)
                || target.EndsWith(".Opacity", StringComparison.Ordinal), target);
        }
        Assert.Empty(template.Descendants(X + "Storyboard"));
    }

    [Fact]
    public void LayoutTileCaptionHasAFixedTwoLineHeight()
    {
        var document = XDocument.Parse(Source("Views", "ArrangeWindowsView.xaml"));
        var grid = document.Descendants(X + "GridView").Single();
        var caption = grid.Descendants(X + "DataTemplate").Single().Descendants(X + "TextBlock").Single();
        Assert.Equal("40", (string?)caption.Attribute("MinHeight"));
        Assert.Equal("4,0,0,0", (string?)caption.Attribute("Margin"));
    }
}
