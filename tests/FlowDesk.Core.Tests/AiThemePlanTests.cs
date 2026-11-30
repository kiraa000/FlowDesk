using System.Runtime.CompilerServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiThemePlanTests
{
    private static readonly AiActionCatalog Catalog = new([], [], [], []);
    private const string WindowsLight = """{"actions":[{"name":"set_setting","setting":"windows_theme","value":"light"}]}""";

    [Theory]
    [InlineData("switch Windows to light mode and show accent color on title bars")]
    [InlineData("light mode")]
    [InlineData("change the theme to light")]
    [InlineData("make Windows and apps light")]
    public async Task Generic_light_requests_expand_single_provider_setting_to_both_themes(string request)
    {
        var plan = await AiActionPlan.CreateAsync(new Provider(WindowsLight), request, Catalog, CancellationToken.None);
        var action = Assert.Single(plan.Decisions).Action!;
        Assert.Equal(AiSafeActionKind.Theme, action.Kind);
        var changes = new AiSettingsTransaction(new Backend(0), "unused.json").Prepare([action]);
        Assert.Equal(new[] { "app_theme", "windows_theme" }, changes.Select(c => c.Id));
        Assert.All(changes, c => Assert.Equal(1, c.After));
    }

    [Theory]
    [InlineData("dark mode", "app_theme")]
    [InlineData("switch Windows to dark mode", "windows_theme")]
    public async Task Generic_dark_requests_also_target_both(string request, string providerId)
    {
        string response = "{\"actions\":[{\"name\":\"set_setting\",\"setting\":\"" + providerId + "\",\"value\":\"dark\"}]}";
        var plan = await AiActionPlan.CreateAsync(new Provider(response), request, Catalog, CancellationToken.None);
        var changes = new AiSettingsTransaction(new Backend(1), "unused.json").Prepare([Assert.Single(plan.Decisions).Action!]);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal(0, c.After));
    }

    [Theory]
    [InlineData("light mode for apps only", "app_theme")]
    [InlineData("light mode for Windows only", "windows_theme")]
    [InlineData("change only the applications to light", "app_theme")]
    [InlineData("change only Windows to light", "windows_theme")]
    [InlineData("change the system theme only to light", "windows_theme")]
    public async Task Explicit_single_scope_overrides_a_provider_alias_without_changing_the_other_half(string request, string expected)
    {
        const string response = """{"actions":[{"name":"theme","value":"light"}]}""";
        var plan = await AiActionPlan.CreateAsync(new Provider(response), request, Catalog, CancellationToken.None);
        var action = Assert.Single(plan.Decisions).Action!;
        Assert.Equal(AiSafeActionKind.SetSetting, action.Kind);
        var changes = new AiSettingsTransaction(new Backend(0), "unused.json").Prepare([action]);
        Assert.Equal(expected, Assert.Single(changes).Id);
    }

    [Theory]
    [InlineData("set the app theme to light, leave Windows as it is", "app_theme")]
    [InlineData("change the app theme to light", "app_theme")]
    [InlineData("use light mode for the application", "app_theme")]
    [InlineData("keep Windows unchanged and set the app theme to light", "app_theme")]
    [InlineData("do not change Windows; set the app theme to light", "app_theme")]
    [InlineData("without touching Windows, set the app theme to light", "app_theme")]
    [InlineData("switch Windows to light mode", null)]
    [InlineData("light mode", null)]
    [InlineData("make Windows and apps light", null)]
    [InlineData("change the system theme to light", null)]
    public async Task App_side_or_unchanged_Windows_narrows_the_scope_but_generic_Windows_stays_both(string request, string? expected)
    {
        const string response = """{"actions":[{"name":"theme","value":"light"}]}""";
        var plan = await AiActionPlan.CreateAsync(new Provider(response), request, Catalog, CancellationToken.None);
        var action = Assert.Single(plan.Decisions).Action!;
        if (expected is null)
        {
            Assert.Equal(AiSafeActionKind.Theme, action.Kind);
            var changes = new AiSettingsTransaction(new Backend(0), "unused.json").Prepare([action]);
            Assert.Equal(new[] { "app_theme", "windows_theme" }, changes.Select(c => c.Id));
            return;
        }
        Assert.Equal(AiSafeActionKind.SetSetting, action.Kind);
        var narrowed = new AiSettingsTransaction(new Backend(0), "unused.json").Prepare([action]);
        Assert.Equal(expected, Assert.Single(narrowed).Id);
    }

    [Fact]
    public async Task Matching_theme_ids_are_coalesced_other_rows_and_refusals_survive()
    {
        const string response = """{"actions":[{"name":"set_setting","setting":"app_theme","value":"light"},{"name":"set_setting","setting":"windows_theme","value":"light"},{"name":"set_setting","setting":"accent_title_bars","value":true},{"name":"evil"}]}""";
        var plan = await AiActionPlan.CreateAsync(new Provider(response), "light mode and accent", Catalog, CancellationToken.None);
        Assert.Equal(3, plan.Decisions.Count);
        Assert.Equal(AiSafeActionKind.Theme, plan.Decisions[0].Action!.Kind);
        Assert.Equal("accent_title_bars", plan.Decisions[1].Action!.Setting);
        Assert.False(plan.Decisions[2].Allowed);
    }

    [Fact]
    public async Task Explicit_mixed_theme_values_are_not_flattened()
    {
        const string response = """{"actions":[{"name":"set_setting","setting":"app_theme","value":"light"},{"name":"set_setting","setting":"windows_theme","value":"dark"}]}""";
        var plan = await AiActionPlan.CreateAsync(new Provider(response), "apps light and Windows dark", Catalog, CancellationToken.None);
        Assert.Equal(2, plan.Decisions.Count);
        Assert.All(plan.Decisions, d => Assert.Equal(AiSafeActionKind.SetSetting, d.Action!.Kind));
    }

    private sealed class Backend(int value) : IAiWindowsSettingsBackend
    {
        public int Read(string id) => value;
        public void Apply(string id, int value) => throw new InvalidOperationException("Planning is inert");
    }
    private sealed class Provider(string json) : IAiAnswerProvider
    {
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, [EnumeratorCancellation] CancellationToken token)
        {
            Assert.Contains("sets BOTH app_theme and windows_theme", question);
            await Task.Yield();
            yield return new(json);
        }
    }
}
