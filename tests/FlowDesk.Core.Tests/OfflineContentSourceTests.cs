using System.Diagnostics;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class OfflineContentSourceTests
{
    private sealed class Callbacks
    {
        public readonly List<string> Copied = [];
        public readonly List<string> Pasted = [];
        public readonly List<string> Recorded = [];
        public readonly List<string> Toggled = [];
        public List<string> RecentIds = [];
        public List<string> PinnedIds = [];

        public OfflineContentCallbacks Build() => new(
            text => { Copied.Add(text); return Task.CompletedTask; },
            text => { Pasted.Add(text); return Task.CompletedTask; },
            () => RecentIds,
            () => PinnedIds,
            id => { Recorded.Add(id); return Task.CompletedTask; },
            id => { Toggled.Add(id); return Task.CompletedTask; });

        public void AssertNoExecution()
        {
            Assert.Empty(Copied);
            Assert.Empty(Pasted);
            Assert.Empty(Recorded);
            Assert.Empty(Toggled);
        }
    }

    private static OfflineContentSource Source(Callbacks callbacks) => new(callbacks.Build());

    [Fact]
    public async Task ToolResultsCopyOnlyWhenAnActionRuns()
    {
        var callbacks = new Callbacks();
        var source = Source(callbacks);
        var row = Assert.Single(source.Query("base64 encode hello"));
        Assert.Equal(CommandKind.Action, row.Item.Kind);
        Assert.Equal("aGVsbG8=", row.Item.Title);
        Assert.Contains("Base64 text", row.Item.Subtitle);
        Assert.Contains("5 characters", row.Item.Subtitle);
        Assert.Equal("Copy", Assert.Single(row.Item.Actions).Title);
        Assert.False(row.Item.RecordUsage);
        Assert.DoesNotContain("hello", row.Item.Id);
        callbacks.AssertNoExecution();

        await row.Item.Actions[0].Run();
        Assert.Equal("aGVsbG8=", Assert.Single(callbacks.Copied));
        Assert.Empty(callbacks.Pasted);
        Assert.Empty(callbacks.Recorded);
        Assert.Empty(callbacks.Toggled);
    }

    [Fact]
    public async Task ToolRowPreviewsTheResultAndKeepsTypedWhitespace()
    {
        var callbacks = new Callbacks();
        var row = Assert.Single(Source(callbacks).Query("base64 encode  hello "));
        Assert.Equal("IGhlbGxvIA==", row.Item.Title);
        Assert.Contains("Base64 text", row.Item.Subtitle);
        await row.Item.Actions[0].Run();
        Assert.Equal("IGhlbGxvIA==", Assert.Single(callbacks.Copied));
    }

    [Fact]
    public void LongToolResultsAreFlattenedAndBoundedInTheRowTitle()
    {
        var callbacks = new Callbacks();
        string payload = new('a', 300);
        var row = Assert.Single(Source(callbacks).Query("json format {\"data\":\"" + payload + "\"}"));
        Assert.DoesNotContain('\n', row.Item.Title);
        Assert.DoesNotContain('\r', row.Item.Title);
        Assert.EndsWith("…", row.Item.Title);
        Assert.True(row.Item.Title.Length <= OfflineContentSource.PreviewLength + 1);
        Assert.Contains("Formatted JSON", row.Item.Subtitle);
        callbacks.AssertNoExecution();
    }

    [Fact]
    public async Task EmojiPasteCopyAndPinUseCallbacks()
    {
        var callbacks = new Callbacks();
        var rocket = EmojiCatalog.Shared.Search("rocket", 1).Single();
        var row = Source(callbacks).Query("rocket").Single(match => match.Item.Id == rocket.Id);
        Assert.Equal(rocket.Id, row.Item.Id);
        Assert.StartsWith(rocket.Symbol, row.Item.Title);
        Assert.Equal(["Paste", "Copy", "Pin"], row.Item.Actions.Select(action => action.Title));
        Assert.False(row.Item.RecordUsage);
        callbacks.AssertNoExecution();

        await row.Item.Actions[0].Run();
        Assert.Equal(rocket.Symbol, Assert.Single(callbacks.Pasted));
        Assert.Equal(rocket.Id, Assert.Single(callbacks.Recorded));
        Assert.Empty(callbacks.Copied);

        await row.Item.Actions[1].Run();
        Assert.Equal(rocket.Symbol, Assert.Single(callbacks.Copied));
        await row.Item.Actions[2].Run();
        Assert.Equal(rocket.Id, Assert.Single(callbacks.Toggled));
    }

    [Fact]
    public void PinnedEmojiShowsUnpinAction()
    {
        var callbacks = new Callbacks();
        var rocket = EmojiCatalog.Shared.Search("rocket", 1).Single();
        callbacks.PinnedIds = [rocket.Id];
        var row = Source(callbacks).Query("rocket").Single(match => match.Item.Id == rocket.Id);
        Assert.Equal("Unpin", row.Item.Actions[2].Title);
    }

    [Fact]
    public void EmptyQueryReturnsPinnedThenRecentWithoutDuplicates()
    {
        var callbacks = new Callbacks();
        var rocket = EmojiCatalog.Shared.Search("rocket", 1).Single();
        var heart = EmojiCatalog.Shared.Search("red heart", 1).Single();
        callbacks.PinnedIds = [rocket.Id];
        callbacks.RecentIds = [heart.Id, rocket.Id, heart.Id];
        var rows = Source(callbacks).Query("").ToList();
        Assert.Equal([rocket.Id, heart.Id], rows.Select(row => row.Item.Id));
        Assert.All(rows, row => Assert.True(row.Item.RecordUsage));
        callbacks.AssertNoExecution();
    }

    [Fact]
    public async Task ColorRowsCopyEachTextualFormat()
    {
        var callbacks = new Callbacks();
        var rows = Source(callbacks).Query("#FF0000").ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(["color:hex", "color:rgb", "color:hsl"], rows.Select(row => row.Item.Id));
        Assert.Equal("rgb(255, 0, 0)", rows[1].Item.Title);
        Assert.Equal("hsl(0, 100%, 50%)", rows[2].Item.Title);
        Assert.All(rows, row => Assert.Equal(CommandKind.Action, row.Item.Kind));
        Assert.All(rows, row => Assert.False(row.Item.RecordUsage));
        Assert.All(rows, row => Assert.Equal("Enter", row.Item.Actions[0].Shortcut));
        Assert.All(rows, row => Assert.Single(row.Item.Actions, action => action.Shortcut == "Enter"));
        callbacks.AssertNoExecution();

        await rows[0].Item.Actions[0].Run();
        await rows[1].Item.Actions[0].Run();
        await rows[2].Item.Actions[0].Run();
        Assert.Equal(["#FF0000", "rgb(255, 0, 0)", "hsl(0, 100%, 50%)"], callbacks.Copied);
    }

    [Theory]
    [InlineData("rgb(0, 128, 255)", "color:rgb", "rgb(0, 128, 255)")]
    [InlineData("hsl(0, 100%, 50%)", "color:hsl", "hsl(0, 100%, 50%)")]
    public async Task EnterAlwaysCopiesTheRowsOwnFormat(string query, string id, string expected)
    {
        var callbacks = new Callbacks();
        var row = Assert.Single(Source(callbacks).Query(query), candidate => candidate.Item.Id == id);
        Assert.Equal(expected, row.Item.Title);
        Assert.Equal("Enter", row.Item.Actions[0].Shortcut);
        Assert.Equal("Copy " + id["color:".Length..], row.Item.Actions[0].Title);
        Assert.Equal(3, row.Item.Actions.Count);
        Assert.Single(row.Item.Actions, action => action.Shortcut == "Enter");
        await row.Item.Actions[0].Run();
        Assert.Equal(expected, Assert.Single(callbacks.Copied));
    }

    [Fact]
    public void ColorPrefixAndInvalidColorBehaveClearly()
    {
        var callbacks = new Callbacks();
        Assert.Equal(3, Source(callbacks).Query("color hsl(120, 100%, 25%)").Count());
        var error = Assert.Single(Source(callbacks).Query("color nope"));
        Assert.Contains("Colour", error.Item.Title);
        Assert.Empty(error.Item.Actions);
        callbacks.AssertNoExecution();
    }

    [Fact]
    public void BareToolNamesAreDiscoverableAndInert()
    {
        var callbacks = new Callbacks();
        var rows = Source(callbacks).Query("base64").ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.False(row.Item.RecordUsage));
        Assert.All(rows, row => Assert.Empty(row.Item.Actions));
        Assert.All(rows, row => Assert.Contains("base64", row.Item.Subtitle, StringComparison.OrdinalIgnoreCase));
        callbacks.AssertNoExecution();
    }

    [Fact]
    public void InvalidToolInputBecomesAnInertErrorRow()
    {
        var callbacks = new Callbacks();
        var row = Assert.Single(Source(callbacks).Query("base64 decode %%%"));
        Assert.Contains("Base64", row.Item.Title);
        Assert.Empty(row.Item.Actions);
        Assert.False(row.Item.RecordUsage);
        callbacks.AssertNoExecution();
    }

    [Fact]
    public async Task TimestampRowCopiesLocalAndUtcValues()
    {
        var callbacks = new Callbacks();
        var row = Assert.Single(Source(callbacks).Query("unix 0"));
        var output = DeveloperToolbox.Run("unix-to-iso", "0");
        Assert.Equal(output.Value, row.Item.Title);
        Assert.Contains("Unix → ISO 8601", row.Item.Subtitle);
        Assert.Contains("Unix 0", row.Item.Subtitle);
        Assert.Equal(["Copy", "Copy UTC"], row.Item.Actions.Select(action => action.Title));
        await row.Item.Actions[1].Run();
        Assert.Equal("1970-01-01T00:00:00Z", Assert.Single(callbacks.Copied));
    }

    [Fact]
    public void SourceWorksInsideCommandSearchWithoutExecuting()
    {
        var callbacks = new Callbacks();
        var search = new CommandSearch([Source(callbacks)], new PaletteUsageStore("unused.json"), (_, _) => { });
        Assert.Contains(search.Query("base64 encode hello"), row => row.Item.Id == "tool:base64-encode");
        Assert.Contains(search.Query("rocket"), row => row.Item.Id.StartsWith("emoji:1F680", StringComparison.Ordinal));
        callbacks.AssertNoExecution();
    }

    [Fact]
    public void MixedSearchKeepsEmojiBelowCommandsAndShowsAtMostThree()
    {
        var callbacks = new Callbacks();
        var commands = new SnapshotCommandSource("actions", () =>
        [
            new("action:focus", "Start Focus", "FlowDesk action", CommandKind.Action, "", () => Task.CompletedTask),
            new("action:game", "Turn on game mode", "FlowDesk action", CommandKind.Action, "", () => Task.CompletedTask)
        ]);
        var search = new CommandSearch([Source(callbacks), commands], new PaletteUsageStore("unused-mixed.json"), (_, _) => { });

        var focus = search.Query("focus");
        Assert.False(focus[0].Item.Id.StartsWith("emoji:", StringComparison.Ordinal));
        Assert.Equal("action:focus", focus[0].Item.Id);
        Assert.InRange(focus.Count(row => row.Item.Id.StartsWith("emoji:", StringComparison.Ordinal)), 0, 3);

        var smile = search.Query("smile");
        Assert.Equal(3, smile.Count);
        Assert.All(smile, row => Assert.StartsWith("emoji:", row.Item.Id, StringComparison.Ordinal));
        callbacks.AssertNoExecution();
    }

    [Fact]
    public void EmojiWordAndColonPrefixesSearchEmojiOnly()
    {
        var callbacks = new Callbacks();
        var always = new AlwaysSource();
        var search = new CommandSearch([Source(callbacks), always], new PaletteUsageStore("unused-prefix.json"), (_, _) => { });

        var grinning = search.Query("emoji grinning");
        Assert.NotEmpty(grinning);
        Assert.All(grinning, row => Assert.StartsWith("emoji:", row.Item.Id, StringComparison.Ordinal));
        Assert.Equal("grinning face", EmojiCatalog.Shared.Find(grinning[0].Item.Id)!.Name);

        var thumbs = search.Query(":thumbs");
        Assert.NotEmpty(thumbs);
        Assert.All(thumbs, row => Assert.StartsWith("emoji:", row.Item.Id, StringComparison.Ordinal));
        Assert.Equal("👍", EmojiCatalog.Shared.Find(thumbs[0].Item.Id)!.Symbol);
        callbacks.AssertNoExecution();
    }

    private sealed class AlwaysSource : ICommandSource
    {
        public string Name => "always";
        public IEnumerable<CommandMatch> Query(string query) =>
            [new(new("app:always", "Always here", "App", CommandKind.App, "", () => Task.CompletedTask), 500, [])];
    }

    [Fact]
    public void SourceBoundsQueriesAndUsesActionKindEverywhere()
    {
        var callbacks = new Callbacks();
        var source = Source(callbacks);
        Assert.Empty(source.Query(new string('x', OfflineContentSource.MaxQueryLength + 1)));
        Assert.All(source.Query("rocket"), row => Assert.Equal(CommandKind.Action, row.Item.Kind));
        Assert.Equal("Offline tools", source.Name);
        callbacks.AssertNoExecution();
    }

    [Fact]
    public void WarmLocalQueriesStayUnderFiftyMilliseconds()
    {
        var source = Source(new Callbacks());
        // Warm up JIT and the lazily loaded Unicode table; interactive typing starts from this steady state.
        _ = source.Query("smile").ToArray();
        _ = source.Query("base64 encode hello").ToArray();
        _ = source.Query("#1e90ff").ToArray();

        AssertUnder50(source, "smile");
        AssertUnder50(source, "sha256 hello");
        AssertUnder50(source, "rgb(30, 144, 255)");
    }

    private static void AssertUnder50(OfflineContentSource source, string query)
    {
        var samples = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            long started = Stopwatch.GetTimestamp();
            _ = source.Query(query).ToArray();
            samples.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        samples.Sort();
        double median = samples[samples.Count / 2];
        Assert.True(median < 50, $"Local query '{query}' took {median:0.0} ms (median of 5).");
    }
}
