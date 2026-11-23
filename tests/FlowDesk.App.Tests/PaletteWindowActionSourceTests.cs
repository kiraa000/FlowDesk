namespace FlowDesk.App.Tests;

/// <summary>
/// Source-level wiring checks for the Windows-mode and FlowDesk action catalogues. The switcher owns
/// a WinUI window chain and cannot be hosted headlessly, so this locks the shipped source instead.
/// Behaviour (geometry, target handle, desktop range, refusal) is covered by the Core palette tests.
/// </summary>
public sealed class PaletteWindowActionSourceTests
{
    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", file));

    [Fact]
    public void WindowsResultsOfferEverySnapMonitorDesktopAndEndProcessAction()
    {
        string switcher = Source("PaletteWindowSwitcher.cs");

        foreach (string title in new[]
        {
            "Snap left half", "Snap right half", "Snap top half", "Snap bottom half",
            "Snap top left quarter", "Snap top right quarter", "Snap bottom left quarter", "Snap bottom right quarter",
            "Move to next monitor", "Move to previous monitor", "End process"
        })
            Assert.Contains("(\"" + title + "\"", switcher);

        // Desktop N is generated from the backend count, not hand-written per desktop.
        Assert.Contains("for (int desktop = 0; desktop < desktopCount; desktop++)", switcher);
        Assert.Contains("$\"Move to desktop {desktop + 1}\"", switcher);

        // Every action is bound to the RESULT's handle, never the foreground window.
        Assert.Contains("targeted.Snap(info.Handle", switcher);
        Assert.Contains("targeted.MoveMonitor(info.Handle", switcher);
        Assert.Contains("targeted.MoveDesktop(info.Handle", switcher);

        // End process is Enter-confirmed and reuses the verified-handle terminator.
        Assert.Contains("PaletteProcessTerminator.End(info.ProcessId, created, Valid)", switcher);
        Assert.Contains("NeedsConfirm: true", switcher);
        Assert.Contains("RequiresEnter: true", switcher);

        // The actions reach the Ctrl+K panel through the result's named actions.
        Assert.Contains("NamedActions: named", switcher);
    }

    [Fact]
    public void ServiceAddsTheTableDrivenSettingsWorkspaceAndFocusRows()
    {
        string service = Source("CommandPaletteService.cs");

        Assert.Contains("PaletteSettingToggleCommands.Create(PaletteSettingToggleCatalog.All", service);
        Assert.Contains("PaletteWorkspaceCommands.Create(", service);
        Assert.Contains("RenameWorkspaceAsync, DeleteWorkspaceAsync", service);
        Assert.Contains("PaletteFocusCommands.Create(state", service);
    }
}
