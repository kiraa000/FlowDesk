namespace FlowDesk.App.Tests;

// Structural checks for focus fixes whose call sites need a WinUI dispatcher and cannot be built headlessly.
public sealed class FocusFixWiringTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Hot_corner_start_refuses_an_empty_rule_set_with_the_page_reason()
    {
        var vm = Source("ViewModels", "FocusViewModel.cs");
        var start = vm.IndexOf("internal async Task<bool> TryStartFromHotCornerAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "TryStartFromHotCornerAsync not found");
        var body = vm[start..vm.IndexOf("[RelayCommand] private async Task PauseAsync", start, StringComparison.Ordinal)];
        int guard = body.IndexOf("if (!CanStart)", StringComparison.Ordinal);
        Assert.True(guard >= 0, "the hot-corner start does not check CanStart");
        Assert.Contains("owner.ShowStatus(StartDisabledReason)", body);
        Assert.True(guard < body.IndexOf("owner.ExecuteAsync", StringComparison.Ordinal),
            "the CanStart guard must run before the session starts");
    }

    [Fact]
    public void Extending_a_session_that_just_ended_says_so()
    {
        var vm = Source("ViewModels", "FocusViewModel.cs");
        var start = vm.IndexOf("[RelayCommand] private async Task AddFiveMinutesAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "AddFiveMinutesAsync not found");
        var body = vm[start..vm.IndexOf("public async Task<bool> EndSessionAsync", start, StringComparison.Ordinal)];
        Assert.Contains("if (await Task.Run(() => owner.Services.Focus.AddFiveMinutes()))", body);
        Assert.Contains("else owner.ShowStatus(\"The session already ended.\")", body);
    }

    [Fact]
    public void Focus_timer_errors_use_the_app_log_path()
    {
        var services = Source("Services", "AppServices.cs");
        Assert.Contains("Focus = new(Windows, onError: LogContextFailure, foreground: focusSites", services);
    }
}
