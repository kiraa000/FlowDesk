using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class PaletteContentSourceTests
{
    private static PaletteUsageStore Usage() => new(Path.Combine(AppContext.BaseDirectory, "unused-palette-usage.json"));
    private static PaletteActionExecutor Executor() => new(() => TimeSpan.Zero);

    private sealed class DelegatingSource(string name, Func<IEnumerable<CommandMatch>> query) : ICommandSource
    {
        public string Name => name;
        public IEnumerable<CommandMatch> Query(string text) => query();
    }

    [Fact]
    public async Task ColorRowEnterCopiesItsOwnFormatAndPreviewIsAppendedLast()
    {
        var copied = new List<string>();
        var previews = new List<ColorFormats>();
        var offline = new OfflineContentSource(new OfflineContentCallbacks(
            text => { copied.Add(text); return Task.CompletedTask; },
            _ => Task.CompletedTask,
            () => [], () => [], _ => Task.CompletedTask, _ => Task.CompletedTask));
        var source = new PaletteContentSource([offline], formats =>
        {
            previews.Add(formats);
            return Task.CompletedTask;
        });

        var rows = source.Query("#ff8800").ToArray();
        Assert.Equal(3, rows.Length);
        Assert.True(ColorConverter.TryConvert("#ff8800", out var formats, out _));
        Assert.NotNull(formats);
        var expected = new Dictionary<string, string>
        {
            ["color:hex"] = formats!.Hex,
            ["color:rgb"] = formats.Rgb,
            ["color:hsl"] = formats.Hsl
        };

        var executor = Executor();
        foreach (var row in rows)
        {
            Assert.Equal(4, row.Item.Actions.Count);
            Assert.Equal("Preview colour", row.Item.Actions[^1].Title);
            copied.Clear();
            Assert.Equal(PaletteExecution.Executed,
                await executor.InvokeAsync(row.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { }));
            Assert.Equal(expected[row.Item.Id], Assert.Single(copied));
            Assert.Empty(previews);
        }

        copied.Clear();
        await executor.InvokeAsync(rows[0].Item, rows[0].Item.Actions.Count - 1, PaletteInvocation.Enter, _ => { }, _ => { });
        Assert.Single(previews);
        Assert.Empty(copied);
    }

    [Fact]
    public async Task AiTextQueryReadsNothingAndPreviewKeepsTheCapturedClipboardText()
    {
        int reads = 0;
        string clipboard = "First text";
        AiTextSubmission? shown = null;
        var source = new AiTextCommandSource(submission =>
        {
            shown = submission;
            return Task.CompletedTask;
        }, () =>
        {
            reads++;
            return clipboard;
        });

        var rows = source.Query("summarise").ToArray();
        Assert.NotEmpty(rows);
        Assert.Equal(0, reads);
        Assert.Null(shown);

        clipboard = "Second text";
        var row = rows.Single(match => match.Item.Id == "ai-text:Summarise");
        Assert.Equal(PaletteExecution.Executed,
            await Executor().InvokeAsync(row.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { }));
        Assert.Equal(1, reads);
        Assert.NotNull(shown);
        Assert.Equal(AiTextOperation.Summarise, shown!.Operation);
        Assert.Equal("Second text", shown.Text);
        Assert.Null(shown.Error);

        clipboard = "Third text";
        Assert.Equal("Second text", shown.Text);
    }

    [Fact]
    public async Task TranslateRowUsesTypedLanguageAndDefaultsToEnglish()
    {
        AiTextSubmission? shown = null;
        var source = new AiTextCommandSource(submission =>
        {
            shown = submission;
            return Task.CompletedTask;
        }, () => "selected text");

        var english = source.Query("translate clipboard").Single(match => match.Item.Id == "ai-text:Translate");
        Assert.Equal("Translate clipboard to English", english.Item.Title);
        var german = source.Query("translate clipboard to German").Single(match => match.Item.Id == "ai-text:Translate");
        Assert.Equal("Translate clipboard to German", german.Item.Title);

        Assert.Equal(PaletteExecution.Executed,
            await Executor().InvokeAsync(german.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { }));
        Assert.NotNull(shown);
        Assert.Equal("German", shown!.Language);
        Assert.Equal("selected text", shown.Text);
        Assert.Null(shown.Error);
    }

    [Fact]
    public async Task PlanRowAppearsOnlyInAiModeBelowAskAiAndOnlyPlans()
    {
        string? planned = null;
        var content = new PaletteContentSource([
            new AiSafeActionCommandSource(request => { planned = request; return Task.CompletedTask; })
        ]);

        Assert.Empty(content.Query("turn on dark theme", PaletteMode.Commands));
        var aiOnly = content.Query("turn on dark theme", PaletteMode.Ai).ToArray();
        Assert.Single(aiOnly);
        Assert.Equal("Plan safe actions: turn on dark theme", aiOnly[0].Item.Title);
        Assert.Null(planned);

        var prefixed = content.Query("safe actions mute", PaletteMode.Ai).Single();
        Assert.Equal("Plan safe actions: mute", prefixed.Item.Title);

        var help = content.Query("", PaletteMode.Ai).Single();
        Assert.Empty(help.Item.Actions);

        var options = new AiOptions(AiProviderKind.OpenAICompatible, "http://localhost:1234/v1", "test-model");
        var ai = new AiCommandSource(() => new AiAvailability(options, false), _ => Task.CompletedTask);
        var search = new CommandSearch([ai, content], Usage(), (_, _) => { });
        var ranked = search.Query("turn on dark theme", default, PaletteMode.Ai);
        Assert.Equal("ai:ask", ranked[0].Item.Id);
        var plan = Assert.Single(ranked, row => row.Item.Id == "ai-safe-actions");

        Assert.Equal(PaletteExecution.Executed,
            await Executor().InvokeAsync(plan.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { }));
        Assert.Equal("turn on dark theme", planned);
    }

    [Fact]
    public void OneThrowingSubSourceDoesNotHideTheOthers()
    {
        var good = new CommandItem("good", "Good row", "", CommandKind.Action, "\uE8A5", () => Task.CompletedTask);
        var source = new PaletteContentSource([
            new DelegatingSource("Broken", () => throw new InvalidOperationException("hidden")),
            new DelegatingSource("Good", () => [new CommandMatch(good, 1, [])])
        ]);

        Assert.Equal("good", Assert.Single(source.Query("good")).Item.Id);
    }

    [Fact]
    public async Task SnippetPlaceholdersExpandOnlyWhenAnActionRuns()
    {
        string? pasted = null;
        var snippet = new SnippetDefinition("due", "Due date", "due", "due {date}");
        var source = new PaletteSnippetSource(() => [snippet],
            text => { pasted = text; return Task.CompletedTask; }, _ => Task.CompletedTask);

        var row = source.Query("due").Single();
        Assert.Contains("{date}", row.Item.Subtitle);
        Assert.Null(pasted);

        await Executor().InvokeAsync(row.Item, 0, PaletteInvocation.Enter, _ => { }, _ => { });
        Assert.NotNull(pasted);
        Assert.DoesNotContain("{date}", pasted);
        Assert.StartsWith("due ", pasted);
    }

    [Fact]
    public void EmptyRecentNeedsUsageBeforeEmojiIdsAreShown()
    {
        var rocket = EmojiCatalog.Shared.Search("rocket", 1).Single();
        var usage = Usage();
        var callbacks = new OfflineContentCallbacks(
            _ => Task.CompletedTask, _ => Task.CompletedTask,
            () => [rocket.Id], () => [], _ => Task.CompletedTask, _ => Task.CompletedTask);
        var search = new CommandSearch([new OfflineContentSource(callbacks)], usage, (_, _) => { });

        Assert.DoesNotContain(search.Query(""), row => row.Item.Id == rocket.Id);
        usage.Record(rocket.Id, DateTimeOffset.UtcNow);
        Assert.Contains(search.Query(""), row => row.Item.Id == rocket.Id);
    }

    [Fact]
    public void EmojiCallbacksRecordOnlySafeIdsAndSeedStoredIds()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", "CommandPaletteService.Content.cs"));
        Assert.Contains("EmojiIdsWithUsage", source);
        Assert.Contains("usage.Record(id, DateTimeOffset.UtcNow)", source);
        Assert.Contains("SaveUsageSafelyAsync", source);
        Assert.Contains("ValidEmojiId(id)", source);
        Assert.DoesNotContain("usage.Record(query", source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ContentPreviewSendsOnlyFromAFreshPlainEnterAndGuardsItsVersion()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string preview = File.ReadAllText(Path.Combine(root, "CommandPaletteWindow.ContentAi.cs"));

        Assert.Contains("bool plainEnter", preview);
        Assert.Contains("e.Key == VirtualKey.Enter && plainEnter", preview);
        Assert.Contains("PaletteInvocation.Enter", preview);
        Assert.DoesNotContain("PaletteInvocation.Pointer", preview);
        Assert.Contains("RequiresEnter: true", preview);
        Assert.Contains("contentPreviewVersion == version", preview);
        Assert.Contains("version != contentPreviewVersion", preview);
        Assert.Contains("ContentPreviewClosed?.Invoke()", preview);
        Assert.Contains("Language to translate to", preview);
        Assert.Contains("SubmitLanguage", preview);
        Assert.Contains("SetContentPreviewStatus", preview);
        Assert.DoesNotContain("Log(ex)", preview);
    }

    [Fact]
    public void PlanCancellationAndSafeReportsStayWiredWithoutLoggingExceptions()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", "CommandPaletteService.Content.cs"));
        Assert.Contains("OnContentPreviewClosed", source);
        Assert.Contains("planRun?.Cancel()", source);
        Assert.Contains("currentPlan?.Cancel()", source);
        Assert.Contains("safePlanReported = false", source);
        Assert.Contains("var summary = AiSafeActions.Summarize(outcomes);", source);
        Assert.Contains("notifyNotice(new PaletteNotice(summary.Text, Kind: summary.Warning ? NoticeKind.Warning : NoticeKind.Success))", source);
        Assert.Contains("SendAiTextWithLanguageAsync", source);
        Assert.DoesNotContain("Log(ex)", source);
    }

    [Fact]
    public void ClipboardPreviewIsLocalAndOffersOnlyCopy()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string clipboard = File.ReadAllText(Path.Combine(root, "CommandPaletteWindow.ClipboardPreview.cs"));
        Assert.Contains("private bool localContentPreview", clipboard);
        Assert.Contains("localContentPreview = true", clipboard);
        Assert.Contains("ClearContentPreview(notifyClosed: true)", clipboard);
        Assert.Contains("writer.DetachStream()", clipboard);

        string ai = File.ReadAllText(Path.Combine(root, "CommandPaletteWindow.Ai.cs"));
        Assert.Contains("localContentPreview = false", ai);
        Assert.Contains("if (localContentPreview)", ai);
        Assert.Contains("Copy preview", ai);
        int localBranch = ai.IndexOf("if (localContentPreview)", StringComparison.Ordinal);
        int askAgain = ai.IndexOf("\"Ask again\"", StringComparison.Ordinal);
        Assert.True(localBranch >= 0 && askAgain > localBranch);
    }
}
