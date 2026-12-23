namespace FlowDesk.App.Tests;

public sealed class PaletteQuickLookSourceTests
{
    private static string Source(string folder, string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", folder, file));
    [Fact] public void PreviewUsesExistingServiceKeepsPaletteOpenAndNeverReadsExplorerForExplicitPath()
    {
        string files = Source("Services", "PaletteFileSource.cs");
        Assert.Contains("new(\"Quick Look\", () => preview(path)", files);
        Assert.Contains("\"Ctrl+Y\", KeepsPaletteOpen: true", files);
        string service = Source("Services", "CommandPaletteService.cs");
        Assert.Contains("services.QuickLook.ShowPath(path, window.Handle)", service);
        Assert.Contains("Turn on Quick Look in Settings > More settings", service);
        Assert.Contains("if (pathSession.Active) return", Source("Services", "QuickLookService.cs"));
        string window = Source("Views", "CommandPaletteWindow.xaml.cs");
        Assert.Contains("VirtualKey.Escape && ClosePreview?.Invoke() == true", window);
        Assert.Contains("VirtualKey.Y", window);
    }
    [Fact] public void CtrlYOnlyRoutesFileRowsAndTheFooterHintFollowsTheSelection()
    {
        string window = Source("Views", "CommandPaletteWindow.xaml.cs");
        int ctrlY = window.IndexOf("if (ctrl && e.Key == VirtualKey.Y", StringComparison.Ordinal);
        Assert.True(ctrlY >= 0);
        string block = window[ctrlY..window.IndexOf("if (e.Key == VirtualKey.Escape", ctrlY, StringComparison.Ordinal)];
        Assert.Contains("PaletteFilePreviewRules.ShouldPreview", block);
        Assert.Contains("File.Exists, Directory.Exists", block);
        Assert.Contains("ClosePreview?.Invoke() == true", block);
        Assert.Contains("PaletteFilePreviewRules.FooterHint", window);
        Assert.Contains("AutomationProperties.SetName(KeyboardHint, text)", window);
        // Space must stay a normal character for the search box.
        Assert.DoesNotContain("VirtualKey.Space", window);
        string preview = Source("Views", "QuickLookWindow.xaml.cs");
        Assert.Contains("NOACTIVATE", preview);
        Assert.Contains("0x08000000 | 0x80", preview);
        Assert.Contains("QuickLookWindowRules.CloseHint(fromPalette)", preview);
        string service = Source("Services", "QuickLookService.cs");
        Assert.Contains("ShowFrame(source, services.Settings.Theme, fromPalette: true)", service);
    }
}
