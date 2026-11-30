using System.ComponentModel;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class PaletteLaunchFailureTests
{
    [Fact] public void CancelledLaunchIsSilentAndNotLogged()
    {
        string? notified = null; int logged = 0;
        Assert.False(PaletteShellIndex.TryStart(() => throw new Win32Exception(1223), text => notified = text, _ => logged++));
        Assert.Null(notified); Assert.Equal(0, logged);
    }
    [Theory] [InlineData(2)] [InlineData(3)]
    public void MissingAppNotifiesItsOwnMessageAndIsLogged(int code)
    {
        string? notified = null; Win32Exception? logged = null;
        Assert.False(PaletteShellIndex.TryStart(() => throw new Win32Exception(code), text => notified = text, ex => logged = ex));
        Assert.Equal(PaletteLaunchRules.NotFound, notified);
        Assert.Equal(code, logged?.NativeErrorCode);
    }
    [Fact] public void OtherFailureNotifiesTheGenericMessageAndIsLogged()
    {
        string? notified = null; Win32Exception? logged = null;
        Assert.False(PaletteShellIndex.TryStart(() => throw new Win32Exception(5), text => notified = text, ex => logged = ex));
        Assert.Equal(PaletteLaunchRules.Failed, notified); Assert.Equal(5, logged?.NativeErrorCode);
    }
    [Fact] public void SuccessfulLaunchReportsNothing()
    {
        string? notified = null; int logged = 0;
        Assert.True(PaletteShellIndex.TryStart(() => null, text => notified = text, _ => logged++));
        Assert.Null(notified); Assert.Equal(0, logged);
    }
    [Fact]
    public void SafeActionOpenSettingsReturnsTheLaunchResult()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", "AiSafeActionExecutor.cs"));
        Assert.Contains("SettingsPageCatalog.Targets.Where(page => page.Title == title).Take(2)", source);
        Assert.Contains("AiGuidance.LaunchInfo(match[0].Id, Environment.SystemDirectory)", source);
        Assert.Contains("return Task.FromResult(start is not null && LaunchPage(start));", source);
        Assert.Contains("report(\"I can't open that page.\"); return Task.FromResult(false);", source);
        Assert.Contains("AiGuidance.Open(guide, Environment.SystemDirectory, LaunchPage)", source);
    }
    [Fact]
    public void GuidanceStaysInTheLiteralTextPreviewWithoutCreatingLinks()
    {
        string service = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", "CommandPaletteService.Content.cs"));
        string preview = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "CommandPaletteWindow.ContentAi.cs"));
        Assert.Contains("string guidance = AiGuidance.Display(outcomes);", service);
        Assert.Contains("guidance, \"Esc · Close\", null, KeepVisibleOnDeactivation: true", service);
        Assert.Contains("new Run { Text = line }", preview);
        Assert.DoesNotContain("new Hyperlink", preview);
        Assert.Contains("if (!e.KeyStatus.WasKeyDown) CloseContentPreview();", preview);
    }
}
