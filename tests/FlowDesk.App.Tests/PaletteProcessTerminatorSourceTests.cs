namespace FlowDesk.App.Tests;

/// <summary>
/// Source-level safety guards for destructive process code. No process is opened, queried or ended here.
/// </summary>
public sealed class PaletteProcessTerminatorSourceTests
{
    private static string ServiceSource(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", file));

    [Fact]
    public void EndUsesOneVerifiedProcessHandleForCreationElevationCriticalAndTermination()
    {
        string source = ServiceSource("PaletteProcessTerminator.cs");
        int endStart = source.IndexOf("internal static string? End", StringComparison.Ordinal);
        Assert.True(endStart >= 0);
        string end = source[endStart..];

        Assert.DoesNotContain("GetProcessById", end); // never reopen the PID between checks and termination
        Assert.DoesNotContain(".Kill(", end);
        Assert.Contains("OpenProcess(0x1001, false, processId)", end);
        Assert.Contains("GetProcessTimes(process, out long created", end);
        Assert.Contains("if (!IsProcessCritical(process, out bool critical) || critical", end);
        Assert.Contains("if (IsShellImage(process))", end); // explorer.exe also runs the taskbar and desktop
        Assert.Contains("OpenProcessToken(process, 8, out var token)", end);
        Assert.Contains("GetTokenInformation(token, 20, out int elevated", end);
        Assert.Contains("elevated != 0", end);
        Assert.Contains("identity.User != current.User || identity.IsSystem", end);
        Assert.Contains("processId <= 4 || processId == Environment.ProcessId", end);
        Assert.Contains("if (!stillSameWindow())", end);
        Assert.Contains("TerminateProcess(process, 1)", end);
        Assert.Contains("Cannot end elevated, system, protected, or another user's process.", source);
    }

    [Fact]
    public void CreationTimeIsOnlyReadAndNeverAuthorisesTerminationByItself()
    {
        string source = ServiceSource("PaletteProcessTerminator.cs");
        int creationStart = source.IndexOf("internal static long? CreationTime", StringComparison.Ordinal);
        int endStart = source.IndexOf("internal static string? End", StringComparison.Ordinal);
        Assert.True(creationStart >= 0 && endStart > creationStart);
        string creation = source[creationStart..endStart];

        Assert.Contains("OpenProcess(0x1000, false, processId)", creation); // same FILETIME source as End()
        Assert.Contains("GetProcessTimes(process, out long created", creation);
        Assert.DoesNotContain("StartTime", creation); // Process.StartTime goes through local time (DST)
        Assert.DoesNotContain("TerminateProcess", creation);
    }

    [Fact]
    public void UwpFrameHostsAreNeverKilledAndEndingNeedsAnExplicitEnterConfirmation()
    {
        string switcher = ServiceSource("PaletteWindowSwitcher.cs");

        Assert.Contains("ApplicationFrameHost", switcher);
        Assert.Contains("if (!info.Unresolved && info.ClassName != \"ApplicationFrameWindow\" && info.ProcessId == owner && info.ExeName != \"explorer\")", switcher);
        Assert.Contains("PaletteProcessTerminator.End(info.ProcessId, created, Valid)", switcher);
        Assert.Contains("NeedsConfirm: true", switcher);
        Assert.Contains("RequiresEnter: true", switcher);
        Assert.Contains("ConfirmationPrompt: \"End this process? Unsaved work may be lost. Press Enter to confirm.\"", switcher);
        string endAction = switcher[switcher.IndexOf("new(\"End process\"", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Task.Run(() => PaletteProcessTerminator.End(info.Handle", endAction);
    }
}
