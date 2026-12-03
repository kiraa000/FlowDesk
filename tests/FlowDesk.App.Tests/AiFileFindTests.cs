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
        var filter = new AiFileFilter(["physics"], ["pdf"], null, null, [], "document", []);
        var found = await source.FindAsync(filter, default);
        Assert.True(found.TextSearched);
        var result = Assert.Single(found.Matches);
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
    [Fact]
    public async Task ContentTermsPreferTextBackendAndFallBackToNamesOnly()
    {
        var names = new Backend(); var text = new Backend(searchesText: true);
        var filter = new AiFileFilter([], [], null, null, [], "document", ["Morocco"]);
        var source = new PaletteFileSource(new("unused.json"), _ => Task.CompletedTask, _ => { }, () => Task.CompletedTask,
            () => 0, _ => Task.CompletedTask, () => Task.FromResult<IPaletteFileBackend?>(names), textSearch: () => Task.FromResult<IAiFileSearchBackend?>(text));
        await source.BeginOpen(true);
        Assert.True((await source.FindAsync(filter, default)).TextSearched);
        Assert.Same(filter, text.Filter);
        Assert.Null(names.Filter);

        // No index: the on-demand scan reads files; the names backend is not asked.
        AiFileFilter? scanned = null;
        var scanning = new PaletteFileSource(new("unused.json"), _ => Task.CompletedTask, _ => { }, () => Task.CompletedTask,
            () => 0, _ => Task.CompletedTask, () => Task.FromResult<IPaletteFileBackend?>(names), textSearch: () => Task.FromResult<IAiFileSearchBackend?>(null),
            textScan: (f, _) => { scanned = f; return Task.FromResult(new FileTextScanResult([Path.Combine(TestPaths.Root, "morocco-essay.docx")], 40, 12, false)); });
        await scanning.BeginOpen(true);
        var viaScan = await scanning.FindAsync(filter, default);
        Assert.True(viaScan.TextSearched);
        Assert.Same(filter, scanned);
        Assert.Null(names.Filter);
        Assert.Equal("read 12 files; PDFs are not read", viaScan.Note);
        Assert.Equal("read 12 of 40 files, stopped at the limit", PaletteFileSource.ScanNote(new([], 40, 12, true)));

        // Types the scan cannot read (images): content terms fall back to names only.
        var images = filter with { Kind = "image" };
        var fallback = new PaletteFileSource(new("unused.json"), _ => Task.CompletedTask, _ => { }, () => Task.CompletedTask,
            () => 0, _ => Task.CompletedTask, () => Task.FromResult<IPaletteFileBackend?>(names), textSearch: () => Task.FromResult<IAiFileSearchBackend?>(null),
            textScan: (_, _) => throw new InvalidOperationException("must not scan"));
        await fallback.BeginOpen(true);
        var found = await fallback.FindAsync(images, default);
        Assert.False(found.TextSearched);
        Assert.Same(images, names.Filter);
        Assert.Single(found.Matches);

        int probes = 0;
        var direct = new PaletteFileSource(new("unused.json"), _ => Task.CompletedTask, _ => { }, () => Task.CompletedTask,
            () => 0, _ => Task.CompletedTask, () => Task.FromResult<IPaletteFileBackend?>(text), textSearch: () => { probes++; return Task.FromResult<IAiFileSearchBackend?>(null); });
        await direct.BeginOpen(true);
        Assert.True((await direct.FindAsync(filter, default)).TextSearched);
        Assert.Equal(0, probes);
    }
    private sealed class Backend(bool searchesText = false) : IAiFileSearchBackend
    {
        public string Name => "Fake";
        public bool SearchesText => searchesText;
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
