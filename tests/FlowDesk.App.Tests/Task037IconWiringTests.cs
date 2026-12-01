using System.Xml.Linq;
using FlowDesk.App.ViewModels;

namespace FlowDesk.App.Tests;

// Source-contract guards for TASK-037 icon wiring; native rendering still needs the supervisor's live run.
public sealed class Task037IconWiringTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Services = "using:FlowDesk.App.Services";

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void EveryAppIconGridHidesItsLabelledFallbackWhenTheImageLoads()
    {
        var pages = new (string[] Path, int Images)[]
        {
            (new[] { "Views", "FocusPage.xaml" }, 3),
            (new[] { "Views", "ArrangeWindowsView.xaml" }, 1),
            (new[] { "Views", "SaveOpenWindowsPage.xaml" }, 1),
            (new[] { "Views", "CalmPage.xaml" }, 1),
            (new[] { "Views", "CommandPaletteWindow.xaml" }, 1)
        };
        foreach (var (path, expected) in pages)
        {
            var document = XDocument.Parse(Source(path));
            var images = document.Descendants()
                .Where(e => e.Attribute(Services + "IconSource.Path") is not null).ToArray();
            Assert.Equal(expected, images.Length);
            foreach (var image in images)
            {
                string? binding = (string?)image.Attribute(Services + "IconSource.Fallback");
                Assert.False(string.IsNullOrWhiteSpace(binding));
                const string prefix = "{Binding ElementName=";
                Assert.StartsWith(prefix, binding!);
                string name = binding![prefix.Length..^1];
                var fallback = document.Descendants().Single(e => (string?)e.Attribute(X + "Name") == name);
                Assert.Equal("FontIcon", fallback.Name.LocalName);
                Assert.Same(image.Parent, fallback.Parent);
            }
        }
    }

    [Fact]
    public void DialogIconsUseTheSameFallbackToggleAsXamlRows()
    {
        var source = Source("Services", "UserInteraction.cs");
        Assert.Contains("private static Grid IconWithFallback(string glyph, Image image)", source);
        var method = source.IndexOf("private static Grid IconWithFallback", StringComparison.Ordinal);
        Assert.Contains("IconSource.SetFallback(image, fallback);", source[method..]);
        var editor = Source("Views", "WorkspaceEditor.xaml.cs");
        Assert.Contains("IconSource.SetFallback(image, fallback);", editor);
        Assert.Contains("IconSource.SetAumid(image, item.App?.Aumid", editor);
    }

    [Fact]
    public void IconIdentityNotificationsAreRaisedWhenRowsChange()
    {
        var advanced = Source("ViewModels", "AdvancedViewModel.cs");
        Assert.Contains("OnPropertyChanged(nameof(IconPath));", advanced);

        var item = Source("ViewModels", "WorkspaceViewModel.cs");
        Assert.DoesNotContain("internal void Update(WorkspaceItem updated)", item);
        int edit = item.IndexOf("private async Task EditAsync()", StringComparison.Ordinal);
        Assert.Contains("workspace.ReloadItems(); owner.Services.Changed(); owner.RefreshBrowserNotice(workspace);",
            item[edit..]);
        Assert.Contains("public string IconPath => model.App?.ExePath is { } exe && !string.IsNullOrWhiteSpace(exe)",
            item);

        var calm = Source("ViewModels", "CalmRows.cs");
        Assert.Contains("OnPropertyChanged(nameof(IconPath)); OnPropertyChanged(nameof(IconExeName));", calm);
    }

    [Fact]
    public void PaletteRowsResolveBareExeNamesButNotGlyphsOrShellIdentities()
    {
        var source = Source("Views", "CommandPaletteWindow.xaml.cs");
        Assert.Contains("Path.IsPathFullyQualified(icon)", source);
        Assert.Contains("Path.GetFileNameWithoutExtension(icon)", source);
        Assert.Contains("!icon.StartsWith(\"shell:\", StringComparison.OrdinalIgnoreCase)", source);
        Assert.DoesNotContain("public string IconExeName => \"\";", source);
        Assert.DoesNotContain("Glyph first so the real app icon, once loaded, covers it.", source);
    }

    [Fact]
    public void PaletteWindowRowsFallBackToBareExeNamesBeforeTheGlyph()
    {
        var source = Source("Services", "PaletteWindowSwitcher.cs");
        Assert.Contains("!string.IsNullOrWhiteSpace(info.ExeName) ? info.ExeName : \"\\uE737\"", source);
    }

    [Fact]
    public void StartupResolverSkipsHostVersionTextAndResolvesSquirrelProcess()
    {
        var source = Source("Services", "StartupAppResolver.cs");
        Assert.Contains("StartupNaming.IsHost(exeName)", source);
        Assert.Contains("if (!host && exePath.Length > 0) VersionText", source);
        Assert.Contains("StartupNaming.SquirrelProcessName(entry.Command)", source);
        Assert.Contains("FindSquirrelAppExe", source);
        Assert.Contains("app-*", source);
        Assert.Contains("StartupNaming.Clean(squirrelProcess!)", source);
    }

    [Fact]
    public void CalmStartupIconIdentityExpandsVariablesAndKeepsQuotedArguments()
    {
        string expected = Path.Combine(Environment.ExpandEnvironmentVariables("%ProgramFiles%"), "App", "app.exe");
        var quoted = CalmStartupRow.IconIdentity("\"%ProgramFiles%\\App\\app.exe\" --profile \"a b\"");
        Assert.Equal(expected, quoted.Path);
        Assert.Equal("app", quoted.Name);

        var plain = CalmStartupRow.IconIdentity("\"C:\\Apps\\My App\\tool.exe\" --flag \"a b\"");
        Assert.Equal("C:\\Apps\\My App\\tool.exe", plain.Path);
        Assert.Equal("tool", plain.Name);
    }
}
