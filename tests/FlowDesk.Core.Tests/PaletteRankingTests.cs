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
}
