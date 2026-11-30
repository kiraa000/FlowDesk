using System.Xml.Linq;

namespace FlowDesk.App.Tests;

// Source-contract guards for TASK-047; the real launch path still needs the supervisor's live run.
public sealed class Task047AutoStartTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void ToolCardHasAnInstalledOnlyToggleLabelledOpenWithFlowDesk()
    {
        var document = XDocument.Parse(Source("Views", "AdvancedPage.xaml"));
        var toggle = document.Descendants(X + "ToggleSwitch").Single();
        Assert.Equal("{Binding StartWithFlowDesk, Mode=TwoWay}", (string?)toggle.Attribute("IsOn"));
        Assert.NotNull(toggle.Attribute("AutomationProperties.Name"));
        Assert.NotNull(toggle.Attribute("AutomationProperties.HelpText"));

        var labels = document.Descendants(X + "TextBlock").Select(t => (string?)t.Attribute("Text")).ToArray();
        Assert.Contains("Open with FlowDesk", labels);

        // It sits in the same action row as Open/Install and only shows once the tool is installed.
        var group = toggle.Parent!;
        Assert.Equal("Horizontal", (string?)group.Attribute("Orientation"));
        Assert.Equal("{Binding Installed, Converter={StaticResource BoolVisibility}}", (string?)group.Attribute("Visibility"));
        var actions = group.Parent!;
        Assert.Equal("Horizontal", (string?)actions.Attribute("Orientation"));
        Assert.Contains(actions.Descendants(X + "Button"), b => (string?)b.Attribute("Content") == "Open");
    }

    [Fact]
    public void StartupLaunchesOnlyWhenAdvancedIsOnWithSavedToggles()
    {
        var main = Source("MainWindow.xaml.cs");
        Assert.Contains("StartAdvancedTools();", main);
        Assert.Contains("if (!settings.AdvancedModeEnabled) return;", main);
        Assert.Contains("settings.AutoStartTools.ToArray()", main);
        Assert.Contains("Task.Run(() => App.ViewModels.Advanced.StartOnLaunchAsync(true, ids))", main);

        var viewModel = Source("ViewModels", "AdvancedViewModel.cs");
        Assert.Contains("public bool StartWithFlowDesk", viewModel);
        Assert.Contains("owner.Services.Settings.SetStartsWithFlowDesk", viewModel);
        Assert.Contains("autoStart.StartOnToggleAsync(true, card.Tool, card.ExePath)", viewModel);
    }
}
