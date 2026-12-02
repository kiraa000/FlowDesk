using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class AiFileFindTests
{
    [Fact]
    public async Task DiscoveryNeverSendsAndRequiresAnExplicitEnter()
    {
        var requests = new List<string>();
        var source = new AiFileFindCommandSource(words => { requests.Add(words); return Task.CompletedTask; });
        Assert.Empty(source.Query("hello"));
        Assert.Single(source.Query("pdf files from last week"));
        var row = Assert.Single(source.Query("find: physics"));
        Assert.Empty(requests);
        Assert.True(row.Item.Actions[0].RequiresEnter);
        Assert.False(row.Item.RecordUsage);
        var executor = new PaletteActionExecutor(() => TimeSpan.Zero);
        await executor.InvokeAsync(row.Item, 0, PaletteInvocation.Pointer, _ => { }, _ => { });
        Assert.Empty(requests);
        await executor.InvokeAsync(row.Item, 0, PaletteInvocation.ModifiedEnter, _ => { }, _ => { });
        Assert.Empty(requests);
        await executor.InvokeAsync(row.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { });
        Assert.Equal("physics", Assert.Single(requests));
    }
    [Fact]
    public void AiModeAlwaysHasFindFilesRowAndContentSourceIncludesIt()
    {
        var source = new AiFileFindCommandSource(_ => Task.CompletedTask);
        var content = new PaletteContentSource([source]);
        Assert.Equal("Find files", Assert.Single(content.Query("", PaletteMode.Ai)).Item.Title);
        Assert.Equal("Find files: physics", Assert.Single(content.Query("physics", PaletteMode.Ai)).Item.Title);
        Assert.Empty(content.Query("physics", PaletteMode.Commands));
    }
    [Fact]
    public async Task LocalFilterUsesTypedBackendAndStandardFileActions()
    {
        var backend = new Backend();
        var source = new PaletteFileSource(new("unused.json"), _ => Task.CompletedTask, _ => { }, () => Task.CompletedTask,
            () => 0, _ => Task.CompletedTask, () => Task.FromResult<IPaletteFileBackend?>(backend));
        await source.BeginOpen(true);
        var filter = new AiFileFilter(["physics"], ["pdf"], null, null, [], "document");
        var result = Assert.Single(await source.FindAsync(filter, default));
        Assert.Same(filter, backend.Filter);
        Assert.Equal(0, backend.PlainCalls);
        Assert.Equal(CommandKind.File, result.Item.Kind);
        Assert.True(result.Item.IsFileSearch);
        Assert.Contains(result.Item.Actions, a => a.Title == "Open");
        Assert.Contains(result.Item.Actions, a => a.Title == "Show in Explorer");
        Assert.Contains(result.Item.Actions, a => a.Shortcut == "Ctrl+Y");
        await source.BeginOpen(false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.FindAsync(filter, default));
    }
    private sealed class Backend : IAiFileSearchBackend
    {
        public string Name => "Fake";
        public AiFileFilter? Filter;
        public int PlainCalls;
        public Task<IReadOnlyList<PaletteFile>> SearchAsync(string query, int limit, CancellationToken token) { PlainCalls++; return Task.FromResult<IReadOnlyList<PaletteFile>>([]); }
        public Task<IReadOnlyList<PaletteFile>> SearchAsync(AiFileFilter filter, int limit, CancellationToken token)
        {
            Filter = filter;
            return Task.FromResult<IReadOnlyList<PaletteFile>>([new(Path.Combine(TestPaths.Root, "physics.pdf"), false), new(Path.Combine(TestPaths.Root, "folder"), true)]);
        }
    }
}
