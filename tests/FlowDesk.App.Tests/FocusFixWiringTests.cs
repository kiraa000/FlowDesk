namespace FlowDesk.App.Tests;

// Structural checks for focus fixes whose call sites need a WinUI dispatcher and cannot be built headlessly.
public sealed class FocusFixWiringTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Focus_timer_errors_use_the_app_log_path()
    {
        var services = Source("Services", "AppServices.cs");
        Assert.Contains("Focus = new(Windows, onError: LogContextFailure);", services);
    }
}
