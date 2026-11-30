namespace FlowDesk.App.Tests;

public sealed class TrayExitWiringTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Tray_exit_reports_an_open_dialog_instead_of_doing_nothing()
    {
        string window = Source("MainWindow.xaml.cs");
        int start = window.IndexOf("private async Task ExitFromTrayAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "ExitFromTrayAsync not found");
        string body = window[start..window.IndexOf("private async Task ToggleGameModeAsync", start, StringComparison.Ordinal)];
        Assert.Contains("App.ViewModels.Ui.HasOpenDialog", body);
        Assert.Contains("Close the open dialog before exiting FlowDesk.", body);
        // The guard runs before the focus confirmation that a dialog would silently block.
        Assert.True(body.IndexOf("Ui.HasOpenDialog", StringComparison.Ordinal) <
            body.IndexOf("Focus.EndSessionAsync", StringComparison.Ordinal));
        // A dialog that opens during the confirmation is reported on the false result too.
        Assert.Contains("if (!await App.ViewModels.Focus.EndSessionAsync(confirmAnyRunning: true))", body);
    }

    [Fact]
    public void UserInteraction_exposes_the_dialog_guard_it_uses_to_refuse_the_confirmation()
    {
        string ui = Source("Services", "UserInteraction.cs");
        Assert.Contains("public bool HasOpenDialog => dialogOpen || DialogGuard.IsOpen(root.XamlRoot);", ui);
        Assert.Contains("DialogGuard.IsOpen(root.XamlRoot)", ui);
        Assert.Contains("bool HasOpenDialog { get; }", Source("Services", "IUserInteraction.cs"));
    }
}
