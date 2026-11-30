using System.Text.Json;
using System.Xml.Linq;
using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class ShortcutDiagnosticSettingsTests
{
    [Fact]
    public void DiagnosticsAreOffForNewAndOlderSettingsAndPersistOnlyWhenChosen()
    {
        Assert.False(new AppSettings().ShortcutDiagnostics);
        Assert.False(AppSettings.FromJson("{}").ShortcutDiagnostics);
        var settings = new AppSettings { ShortcutDiagnostics = true };
        Assert.True(AppSettings.FromJson(JsonSerializer.Serialize(settings)).ShortcutDiagnostics);
    }

    [Fact]
    public void ToggleAndFolderLinkUseBindingsAndAccessiblePlainLabels()
    {
        var xaml = PaletteMarkupFixture.Xaml;
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HotkeysPage.xaml"));
        var toggle = document.Descendants(xaml + "ToggleSwitch").Single(e => (string?)e.Attribute("Header") == "Record shortcut diagnostics");
        Assert.Equal("{Binding RecordDiagnostics, Mode=TwoWay}", (string?)toggle.Attribute("IsOn"));
        Assert.Equal("Record shortcut diagnostics", (string?)toggle.Attribute("AutomationProperties.Name"));
        var link = toggle.Parent!.Elements(xaml + "HyperlinkButton").Single();
        Assert.Equal("Open log folder", (string?)link.Attribute("Content"));
        Assert.Equal("{Binding OpenDiagnosticFolderCommand}", (string?)link.Attribute("Command"));
    }
}
