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
        Assert.Contains("return Task.FromResult(PaletteShellIndex.TryLaunch(match[0].Uri, report));", source);
    }
}
