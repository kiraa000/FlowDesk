namespace FlowDesk.App.Tests;

// Source-contract guards for T19: a failed tool detection must be visible and retryable in the page.
// The WinUI page behaviour itself still needs the supervisor's live run.
public sealed class Task019AdvancedDetectionTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Failed_detection_has_plain_text_and_a_retry_on_the_page()
    {
        var page = Source("Views", "AdvancedPage.xaml");
        Assert.Contains("Command=\"{Binding CheckAgainCommand}\"", page);
        Assert.Contains("Visibility=\"{Binding DetectionFailed, Converter={StaticResource BoolVisibility}}\"", page);

        var viewModel = Source("ViewModels", "AdvancedViewModel.cs");
        Assert.Contains("\"Could not check installed tools. Try again.\"", viewModel);
        Assert.Contains("public bool DetectionFailed => detectionError is not null;", viewModel);
        Assert.Contains("public string DetectionError => detectionError", viewModel);
        // A later successful detection must stop showing the failure and offer Install again.
        Assert.Contains("detectionError = null;", viewModel);
        Assert.Contains("owner.DetectionFailed ? owner.DetectionError", viewModel);
    }

    [Fact]
    public void Failed_detection_never_falls_through_to_the_checking_placeholder()
    {
        var viewModel = Source("ViewModels", "AdvancedViewModel.cs");
        int status = viewModel.IndexOf("public string Status =>", StringComparison.Ordinal);
        Assert.True(status >= 0);
        int failed = viewModel.IndexOf("owner.DetectionFailed ? owner.DetectionError", status, StringComparison.Ordinal);
        int checking = viewModel.IndexOf("\"Checking installation…\"", status, StringComparison.Ordinal);
        Assert.True(failed >= 0 && checking > failed);
    }
}
