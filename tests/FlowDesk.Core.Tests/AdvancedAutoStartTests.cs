using FlowDesk.Core.Advanced;

namespace FlowDesk.Core.Tests;

public sealed class AdvancedAutoStartTests
{
    private static AutoStartCandidate Candidate(string id, bool toggleOn = true, bool installed = true, bool running = false) =>
        new(AdvancedTools.Get(id), toggleOn, installed, running);

    [Fact]
    public void SelectsOnlyToggleOnInstalledAndNotRunningTools()
    {
        var chosen = AdvancedAutoStart.Select(true,
        [
            Candidate("Microsoft.PowerToys"),
            Candidate("voidtools.Everything", toggleOn: false),
            Candidate("ShareX.ShareX", installed: false),
            Candidate("RamenSoftware.Windhawk", running: true)
        ]);
        Assert.Equal(["Microsoft.PowerToys"], chosen.Select(t => t.Id));
    }

    [Fact]
    public void AdvancedModeOffStartsNothing()
    {
        Assert.Empty(AdvancedAutoStart.Select(false, [Candidate("Microsoft.PowerToys")]));
    }

    [Fact]
    public void AllEligibleToolsAreReturnedInListOrder()
    {
        var chosen = AdvancedAutoStart.Select(true, AdvancedTools.All.Select(t => new AutoStartCandidate(t, true, true, false)));
        Assert.Equal(AdvancedTools.All.Select(t => t.Id), chosen.Select(t => t.Id));
    }

    [Theory]
    [InlineData(true, true, true, false, true)]
    [InlineData(false, true, true, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, true, false)]
    public void StartOnToggleNeedsEveryCondition(bool advanced, bool toggleOn, bool installed, bool running, bool expected) =>
        Assert.Equal(expected, AdvancedAutoStart.StartOnToggle(advanced, Candidate("ShareX.ShareX", toggleOn, installed, running)));

    [Fact]
    public void SecondActivationNeverStartsToolsAgain()
    {
        var gate = new AdvancedAutoStartGate();
        Assert.True(gate.TryClaimStartup());
        Assert.False(gate.TryClaimStartup());
        Assert.False(gate.TryClaimStartup());
    }

    [Theory]
    [InlineData("Microsoft.PowerToys", "")]
    [InlineData("voidtools.Everything", "-startup")]
    [InlineData("ShareX.ShareX", "-silent")]
    [InlineData("RamenSoftware.Windhawk", "-tray-only")]
    public void StartupSwitchIsTheDocumentedOne(string id, string expected) =>
        Assert.Equal(expected, AdvancedTools.Get(id).StartArguments);

    [Fact]
    public void WindhawkHasTheInstallerShapeOfTheOtherTools()
    {
        var tool = AdvancedTools.Get("RamenSoftware.Windhawk");
        Assert.Equal("Windhawk", tool.Name);
        Assert.Equal("Ramen Software", tool.Publisher);
        Assert.Equal("Customize Windows with small mods.", tool.Description);
        Assert.Equal("https://windhawk.net/", tool.Website);
        Assert.Equal("windhawk.exe", tool.Executable);
        Assert.Contains("Windhawk", tool.RelativeFolders);
        Assert.Contains("Windhawk", tool.DisplayNames);
        Assert.Equal("-tray-only", tool.StartArguments);
        Assert.DoesNotContain(tool.Glyph, AdvancedTools.All.Where(t => t.Id != tool.Id).Select(t => t.Glyph));
    }
}
