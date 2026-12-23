using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class PolishStructureTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static XElement Section(XDocument page, string name) =>
        Assert.Single(page.Descendants(), e => (string?)e.Attribute(X + "Name") == name + "Section");
    private static string[] Headers(XElement section) => section.Descendants()
        .Where(e => e.Name.LocalName is "SettingsCard" or "SettingsLinkCard" or "SettingsExpander").Select(e => (string?)e.Attribute("Header") ?? "").Where(h => h.Length > 0).ToArray();

    [Fact] public void FirstSettingsScreenStaysShortAndLeadsToEverySection()
    {
        var page = XDocument.Parse(Source("Views", "SettingsPage.xaml"));
        var main = Section(page, "Main");
        Assert.True(Headers(main).Length <= 12, "Put new settings in a feature section or in More settings.");
        var tags = main.Descendants().Where(e => (string?)e.Attribute("Selected") == "Section_Click").Select(e => (string)e.Attribute("Tag")!).ToArray();
        Assert.Equal(["Shortcuts", "Palette", "Ai", "Clipboard", "More"], tags);
        string code = Source("Views", "SettingsPage.xaml.cs");
        foreach (string tag in tags)
        {
            Assert.Equal("Collapsed", (string?)Section(page, tag).Attribute("Visibility"));
            Assert.Contains($"(\"{tag}\", ", code);
        }
    }
    [Fact] public void RareSettingsAreUnderMoreSettingsOnly()
    {
        var page = XDocument.Parse(Source("Views", "SettingsPage.xaml"));
        var more = Section(page, "More"); var main = Headers(Section(page, "Main"));
        foreach (string header in new[] { "Quick Look", "Hot corners", "Game mode", "Launch timeout", "Custom commands", "Back up or move FlowDesk", "Data folder", "Advanced mode", "Onboarding tour" })
        {
            Assert.Contains(header, Headers(more));
            Assert.DoesNotContain(header, main);
        }
        Assert.Contains(more.Descendants(), e => e.Name.LocalName == "PlacementRulesPanel");
        Assert.Contains(more.Descendants(), e => e.Name.LocalName == "ContentSettingsPanel");
        Assert.DoesNotContain("PlacementExpander", Source("Views", "WorkspacesPage.xaml"));
    }
    [Fact] public void AdvancedModeCanBeFocusedAndExpandersHoldOnlyCards()
    {
        var page = XDocument.Parse(Source("Views", "SettingsPage.xaml"));
        var advanced = Assert.Single(page.Descendants(), e => (string?)e.Attribute(X + "Name") == "AdvancedModeSwitch");
        Assert.DoesNotContain(advanced.Ancestors(), e => e.Name.LocalName == "SettingsExpander");
        string focus = Source("Views", "SettingsPage.xaml.cs").Split("public void FocusAdvancedSetting()")[1];
        Assert.InRange(focus.IndexOf("ShowSection(\"More\")", StringComparison.Ordinal), 0, focus.IndexOf("AdvancedModeCard.StartBringIntoView", StringComparison.Ordinal));
        // SettingsExpander styles each item as a SettingsCard; a nested SettingsExpander item crashes on expand
        // (COMException 0x800F1000 in ItemsRepeater_ElementPrepared, live test 2026-11-18).
        foreach (var items in page.Descendants().Where(e => e.Name.LocalName == "SettingsExpander.Items"))
            Assert.All(items.Elements(), item => Assert.Equal("SettingsCard", item.Name.LocalName));
    }
    [Fact] public void SettingsSearchNeedsEveryWordAndPrefersTitles()
    {
        FlowDesk.App.Services.SettingsEntry[] all =
        [
            new("Search engine", "Used by the web search row.", "Command palette", 1),
            new("File search", "Search files and folders.", "Command palette", 2),
            new("Hot corners", "Rest in a screen corner to run an action.", "More settings", 3),
        ];
        string[] Titles(string q) => FlowDesk.App.Services.SettingsSearch.Find(all, q).Select(e => e.Title).ToArray();
        Assert.Equal(["Search engine", "File search"], Titles("SEARCH"));
        Assert.Equal(["Hot corners"], Titles("corner action"));
        Assert.Empty(Titles("corner files")); Assert.Empty(Titles("  "));
    }
    [Fact] public void ActiveMarkerUsesStateNotTagColour()
    {
        var document = XDocument.Parse(Source("Views", "WorkspacesPage.xaml"));
        var active = Assert.Single(document.Descendants(), e => (string?)e.Attribute("Text") == "Active");
        Assert.Contains("IsActive", (string)active.Attribute("Visibility")!);
    }
}
