using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

public sealed class AppPickerSourceTests
{
    private static AppChoice Choice(string name) => new(name, new WorkspaceItem { Name = name });

    [Fact]
    public async Task Captured_open_source_uses_only_open_provider_even_after_ui_state_changes()
    {
        string selectedTag = "open";
        string capturedSource = selectedTag;
        // Simulate Filter/SelectionUpdated re-entering UI code before provider dispatch.
        selectedTag = "installed";
        int installedCalls = 0, openCalls = 0;
        var choices = await AppPickerSources.LoadAsync(capturedSource,
            () => { installedCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("7-Zip")]); },
            () => { openCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("Open window")]); });
        Assert.Equal("installed", selectedTag);
        Assert.Equal("Open window", Assert.Single(choices).Name);
        Assert.Equal(0, installedCalls);
        Assert.Equal(1, openCalls);
    }

    [Fact]
    public async Task Switching_both_ways_routes_current_source_and_preserves_search_without_installed_fallback()
    {
        int installedCalls = 0, openCalls = 0;
        Task<IReadOnlyList<AppChoice>> Installed() { installedCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("Installed editor")]); }
        Task<IReadOnlyList<AppChoice>> Open() { openCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("Open editor"), Choice("Open terminal")]); }
        var state = new AppPickerState(false);
        state.Search("editor");
        foreach (string source in new[] { "installed", "open", "installed" })
        {
            state.SetChoices(await AppPickerSources.LoadAsync(source, Installed, Open));
            Assert.Equal(source == "open" ? "Open editor" : "Installed editor", Assert.Single(state.Visible).Name);
        }
        Assert.Equal(2, installedCalls); Assert.Equal(1, openCalls);
        state.SetChoices(await AppPickerSources.LoadAsync("open", Installed,
            () => Task.FromResult<IReadOnlyList<AppChoice>>([])));
        Assert.Empty(state.Visible);
        Assert.Equal(2, installedCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unexpected")]
    public async Task Missing_or_unexpected_source_never_silently_loads_installed_apps(string? source)
    {
        Task<IReadOnlyList<AppChoice>> NotCalled() => throw new Exception("No provider should run");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await AppPickerSources.LoadAsync(source, NotCalled, NotCalled));
    }

    [Fact]
    public async Task Combined_load_runs_both_providers_once_and_keeps_the_lists_apart()
    {
        int installedCalls = 0, openCalls = 0;
        var lists = await AppPickerSources.LoadAllAsync(
            () => { installedCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("Installed")]); },
            () => { openCalls++; return Task.FromResult<IReadOnlyList<AppChoice>>([Choice("Open")]); });
        Assert.Equal(1, installedCalls);
        Assert.Equal(1, openCalls);
        Assert.Equal("Installed", Assert.Single(lists.Installed).Name);
        Assert.Equal("Open", Assert.Single(lists.Open).Name);
    }
}
