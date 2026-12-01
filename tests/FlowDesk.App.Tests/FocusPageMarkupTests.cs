using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class FocusPageMarkupTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static XDocument Page() => XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "FocusPage.xaml"));

    [Fact]
    public void Page_is_stretched_for_the_viewport_so_the_side_margin_survives()
    {
        var root = Page().Root!;
        var scroll = root.Descendants(Xaml + "ScrollViewer").Single();
        Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollMode"));
        Assert.Equal("Stretch", (string?)scroll.Attribute("HorizontalContentAlignment"));
        var panel = Assert.Single(scroll.Elements(), e => e.Name.LocalName == "PageScrollPanel");
        Assert.Equal("Stretch", (string?)panel.Attribute("HorizontalAlignment"));
        var stack = Assert.Single(panel.Elements(Xaml + "StackPanel"));
        Assert.Equal("32,24", (string?)stack.Attribute("Margin"));
        Assert.Equal("1000", (string?)stack.Attribute("MaxWidth"));
    }

    [Fact]
    public void Blocked_apps_and_websites_have_their_help_text()
    {
        var texts = Page().Descendants(Xaml + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToList();
        Assert.Contains("FlowDesk closes these apps during a Focus session.", texts);
        Assert.Contains("Blocked websites", texts);
        Assert.Contains("Tabs on these sites close during a Focus session. Works in Chrome, Edge, Brave, Vivaldi, Opera and Firefox.", texts);
        var box = Page().Descendants(Xaml + "TextBox").Single(e => (string?)e.Attribute("KeyDown") == "SiteBox_KeyDown");
        Assert.Equal("youtube.com", (string?)box.Attribute("PlaceholderText"));
        Assert.Contains(Page().Descendants(Xaml + "Button"),
            e => (string?)e.Attribute("Command") == "{Binding AddSiteCommand}");
        Assert.Contains(Page().Descendants(Xaml + "Button"),
            e => (string?)e.Attribute("Click") == "RemoveSite_Click");
    }

    [Fact]
    public void Focus_history_card_has_the_metrics_bars_and_empty_state()
    {
        var page = Page();
        var texts = page.Descendants(Xaml + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToList();
        Assert.Contains("Your focus", texts);
        Assert.Contains("No Focus sessions yet.", texts);
        Assert.Contains("Streak", texts);
        Assert.Contains("Blocked today", texts);
        Assert.Contains(page.Descendants(Xaml + "ItemsControl"),
            e => (string?)e.Attribute("ItemsSource") == "{Binding FocusBars}");
        var automation = page.Descendants()
            .Select(e => (string?)e.Attribute("AutomationProperties.Name"))
            .Where(name => name is not null).ToList();
        Assert.Contains("{Binding AutomationName}", automation);
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "FocusPage.xaml.cs"));
        Assert.Contains("RefreshStats();", code);
    }
}
