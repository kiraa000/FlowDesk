using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteRankingTests
{
    private static CommandMatch Row(string id, string title, CommandKind kind, double score, bool leads = false) =>
        new(new(id, title, "", kind, "", () => Task.CompletedTask, RecordUsage: false, LeadsResults: leads), score, []);
    private sealed class FixedSource(params CommandMatch[] rows) : ICommandSource
    {
        public string Name => "fixed";
        public IEnumerable<CommandMatch> Query(string query) => rows;
    }

    [Fact]
    public void WebFallbackNeverRanksAboveMatchingAiOrSelectionRows()
    {
        var web = Row("web:search", "Search the web for ‘fix spelling’", CommandKind.Web, WebSearch.FallbackScore);
        var selection = Row("ai-selection:Grammar", "Fix spelling and grammar", CommandKind.Ai, 500);
        var command = Row("ai-command:spelling", "AI · Fix spelling", CommandKind.Ai, 2);
        var ranked = PaletteResultMerge.Merge([web, command, selection], PaletteMode.Commands);
        Assert.Equal(["ai-selection:Grammar", "ai-command:spelling", "web:search"], ranked.Select(r => r.Item.Id));
    }

    [Fact]
    public void ExplicitPrefixRowLeadsEvenWhenANormalRowLooksCloser()
    {
        var find = Row("ai-find:request", "Find files with AI: pdf files from last week", CommandKind.Ai, 1200, leads: true);
        var plan = Row("ai-safe-actions", "Plan safe actions: mute", CommandKind.Ai, 1000, leads: true);
        var app = Row("app:finder", "find: pdf files from last week", CommandKind.App, 500);
        var web = Row("web:search", "Search the web for ‘find: pdf files from last week’", CommandKind.Web, WebSearch.FallbackScore);
        var ranked = PaletteResultMerge.Merge([web, app, plan, find], PaletteMode.Commands);
        Assert.Equal("ai-find:request", ranked[0].Item.Id);
        Assert.Equal(["ai-safe-actions", "app:finder", "web:search"], ranked.Skip(1).Select(r => r.Item.Id));
    }

    [Fact]
    public void CommandSearchKeepsWebAfterAiAndLeadsWithAnExplicitRow()
    {
        var web = new WebCommandSource(() => new(true, true, WebEngine.Google, ""), _ => Task.CompletedTask);
        var ai = new SnapshotCommandSource("ai", () => [new("ai-command:fix", "AI · Fix spelling", "", CommandKind.Ai, "", () => Task.CompletedTask)]);
        var find = new FixedSource(Row("ai-find:request", "Find files with AI: pdf files from last week", CommandKind.Ai, 1200, leads: true));
        var apps = new SnapshotCommandSource("apps", () => [new("app:finder", "find: pdf files from last week", "", CommandKind.App, "", () => Task.CompletedTask)]);
        var search = new CommandSearch([web, ai, find, apps],
            new(Path.Combine(TestPaths.Root, "ranking-usage-" + Guid.NewGuid().ToString("N") + ".json")), (_, _) => { });

        var spelling = search.Query("fix spelling");
        Assert.Equal(CommandKind.Ai, spelling[0].Item.Kind);
        Assert.Equal("web:search", spelling[^1].Item.Id);

        var files = search.Query("find: pdf files from last week");
        Assert.Equal("ai-find:request", files[0].Item.Id);
        Assert.Equal(CommandKind.Web, files[^1].Item.Kind);
    }

    [Fact]
    public void LongListStillKeepsTheAiAndWebFallbacks()
    {
        var rows = Enumerable.Range(0, 90).Select(i => Row("app" + i, "app " + i, CommandKind.App, 500))
            .Append(Row("ai:ask", "Ask AI: why", CommandKind.Ai, 1))
            .Append(Row("web:search", "Search the web for ‘why’", CommandKind.Web, WebSearch.FallbackScore))
            .ToArray();
        var capped = PaletteResultMerge.Cap(rows);
        Assert.Equal(80, capped.Count);
        Assert.Equal(["ai:ask", "web:search"], capped.TakeLast(2).Select(r => r.Item.Id));
    }

    [Fact]
    public void RememberedPickLeadsEveryGroupForThatSearch()
    {
        var app = Row("app:chrome", "Chrome", CommandKind.App, 900);
        var file = Row(@"file:C:\CHROME-NOTES.TXT", "chrome-notes.txt", CommandKind.File, 40);
        file = file with { Item = file.Item with { IsFileSearch = true } };
        var ranked = PaletteResultMerge.Merge([app, file], PaletteMode.Commands, remembered: file.Item.Id);
        Assert.Equal([file.Item.Id, "app:chrome"], ranked.Select(r => r.Item.Id));
        Assert.Equal(["app:chrome", file.Item.Id], PaletteResultMerge.Merge([app, file], PaletteMode.Commands).Select(r => r.Item.Id));
    }

    [Fact]
    public void AliasStaysAboveRememberedPickAndMissingPickChangesNothing()
    {
        var alias = Row("alias:gh", "GitHub", CommandKind.Web, 1_000_000);
        var app = Row("app:git", "Git Bash", CommandKind.App, 300);
        Assert.Equal(["alias:gh", "app:git"], PaletteResultMerge.Merge([app, alias], PaletteMode.Commands, remembered: "app:git").Select(r => r.Item.Id));
        Assert.Equal(["app:git"], PaletteResultMerge.Merge([app], PaletteMode.Commands, remembered: "app:gone").Select(r => r.Item.Id));
    }

    [Fact]
    public async Task PickMemoryIsPerExactSearchAndModeAndSurvivesASave()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fd-pick-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "palette-usage.json");
        try
        {
            var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
            var store = new PaletteUsageStore(path);
            store.RecordPick(PaletteMode.Commands, "  Chr  ", "app:chrome", now);
            store.RecordPick(PaletteMode.Commands, "chr", "file:notes", now.AddMinutes(1));
            store.RecordPick(PaletteMode.Commands, "chrome", "app:canary", now.AddMinutes(2));
            store.RecordPick(PaletteMode.Commands, "", "app:empty", now);
            Assert.Equal("file:notes", store.Remembered(PaletteMode.Commands, "CHR")); // latest pick for that text wins
            Assert.Equal("app:canary", store.Remembered(PaletteMode.Commands, "chrome"));
            Assert.Null(store.Remembered(PaletteMode.Files, "chr"));                  // modes are separate
            Assert.Null(store.Remembered(PaletteMode.Commands, "ch"));                // exact text only, no prefix match
            Assert.Null(store.Remembered(PaletteMode.Commands, ""));
            Assert.Equal(0, store.Get("app:chrome").Count);                           // picks never inflate frequency
            await store.SaveAsync();
            var reloaded = new PaletteUsageStore(path); reloaded.Load();
            Assert.Equal("file:notes", reloaded.Remembered(PaletteMode.Commands, "chr"));
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Fact]
    public void PickMemoryIsBoundedAndKeepsUsageCounts()
    {
        var store = new PaletteUsageStore("unused-picks.json", capacity: 3);
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        store.Record("app:a", now);
        for (int i = 0; i < PaletteUsageStore.MaxPicks + 50; i++) store.RecordPick(PaletteMode.Commands, "q" + i, "app:x", now.AddSeconds(i + 1));
        Assert.Equal(1, store.Get("app:a").Count);
        Assert.Null(store.Remembered(PaletteMode.Commands, "q0"));
        Assert.Equal("app:x", store.Remembered(PaletteMode.Commands, "q" + (PaletteUsageStore.MaxPicks + 49)));
    }

    [Theory]
    [InlineData("displa")]    // not typed out
    [InlineData("dispaly")]   // swapped letters
    [InlineData("dsipl")]     // not typed out, with a typo
    [InlineData("DISPLAYY")]  // extra letter
    public void PickMemoryAlsoAnswersShorterOrMistypedText(string typed)
    {
        var store = new PaletteUsageStore("unused-fuzzy-picks.json");
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        store.RecordPick(PaletteMode.Commands, "display", "settings:display", now);
        store.RecordPick(PaletteMode.Commands, "discord", "app:discord", now.AddMinutes(-5));
        Assert.Equal("settings:display", store.Remembered(PaletteMode.Commands, typed));
    }

    [Fact]
    public void ExactPickBeatsANewerNearPickAndShortTextNeedsAPrefix()
    {
        var store = new PaletteUsageStore("unused-fuzzy-picks2.json");
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        store.RecordPick(PaletteMode.Commands, "code", "app:vscode", now);
        store.RecordPick(PaletteMode.Commands, "coder", "app:coder", now.AddMinutes(1));
        Assert.Equal("app:vscode", store.Remembered(PaletteMode.Commands, "code"));
        Assert.Null(store.Remembered(PaletteMode.Commands, "xod"));
        Assert.Equal("app:coder", store.Remembered(PaletteMode.Commands, "cod"));
    }

    [Fact]
    public async Task ClearPicksForgetsSearchMemoryOnlyAndRefreshesFromDisk()
    {
        string folder = Path.Combine(Path.GetTempPath(), "fd-clearpick-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "palette-usage.json");
        try
        {
            var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
            var store = new PaletteUsageStore(path);
            store.Record("app:chrome", now);
            store.RecordRun("ipconfig", now);
            store.RecordPick(PaletteMode.Commands, "chr", "app:chrome", now);
            store.RecordPick(PaletteMode.Files, "notes", "file:N", now);
            Assert.Equal(2, store.ClearPicks());
            Assert.Null(store.Remembered(PaletteMode.Commands, "chr"));
            Assert.Null(store.Remembered(PaletteMode.Files, "notes"));
            Assert.Equal(1, store.Get("app:chrome").Count);
            Assert.Equal(["ipconfig"], store.RunHistory());
            await store.SaveAsync();
            var reloaded = new PaletteUsageStore(path); reloaded.Load();
            Assert.Null(reloaded.Remembered(PaletteMode.Commands, "chr"));
            Assert.Equal(0, reloaded.ClearPicks());
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
