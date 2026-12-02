using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiSafeActionTests
{
    private static readonly AiActionCatalog Catalog = new(
        new[] { "Notepad", "Calculator" },
        new[] { "Display", "Sound" },
        new[] { "Work", "Home" },
        new[] { "Coding", "Media" });

    private const string TwoValidActions =
        """{"actions":[{"name":"volume","value":"40"},{"name":"mute","value":"on"}]}""";

    [Theory]
    [InlineData("Do I need a VPN?")]
    [InlineData("do you know a good recipe")]
    [InlineData("don't explain, just answer")]
    [InlineData("actionscript question")]
    [InlineData("actions speak louder than words - explain")]
    public void OrdinaryQuestionsAreNotSafeActionRequests(string question)
        => Assert.Null(AiSafeActions.SafeActionRequest(question));

    [Theory]
    [InlineData("do: mute", "mute")]
    [InlineData("  DO:   volume 40 ", "volume 40")]
    [InlineData("actions: mute", "mute")]
    [InlineData("safe actions open Notepad", "open Notepad")]
    public void ExplicitPrefixesStartTheSafeActionPlanner(string question, string request)
        => Assert.Equal(request, AiSafeActions.SafeActionRequest(question));

    [Theory]
    [InlineData("do:")]
    [InlineData("actions   ")]
    public void EmptyPrefixedRequestIsNotARequest(string question)
        => Assert.Null(AiSafeActions.SafeActionRequest(question));

    [Theory]
    [InlineData("```json\n" + TwoValidActions + "\n```")]
    [InlineData("```\n" + TwoValidActions + "\n```\n")]
    [InlineData("  ```JSON " + TwoValidActions + "```  ")]
    public void OneSurroundingCodeFenceIsAccepted(string response)
    {
        var decisions = AiSafeActions.Parse(response, Catalog);
        Assert.Equal(2, decisions.Count);
        Assert.All(decisions, d => Assert.True(d.Allowed));
    }

    [Fact]
    public void TextAroundAFenceIsStillRefused()
    {
        var decisions = AiSafeActions.Parse("Sure! ```json\n" + TwoValidActions + "\n```", Catalog);
        Assert.All(decisions, d => Assert.False(d.Allowed));
    }

    [Fact]
    public void PromptNamesEveryForbiddenActionFamily()
    {
        string prompt = AiSafeActions.Prompt("lower brightness to 40", Catalog);
        foreach (string term in new[]
        {
            "shell", "run commands", "scripts", "delete", "end tasks", "shut down/restart/sign out",
            "registry", "write files", "paths", "network calls", "URLs", "import settings"
        })
            Assert.Contains(term, prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BrightnessAndVolumeAcceptEveryWholePercentPlusUpAndDown()
    {
        foreach (string name in new[] { "brightness", "volume" })
        {
            AssertAllowed(name, "up", null);
            AssertAllowed(name, "down", null);
            for (int percent = 0; percent <= 100; percent++)
                AssertAllowed(name, percent.ToString(CultureInfo.InvariantCulture), null);
        }
    }

    [Theory]
    [InlineData("brightness", "101")]
    [InlineData("volume", "-1")]
    [InlineData("volume", "1.5")]
    [InlineData("volume", " 40")]
    [InlineData("volume", "40 ")]
    [InlineData("volume", "0x10")]
    [InlineData("volume", "１")]
    [InlineData("volume", "")]
    [InlineData("volume", null)]
    public void BrightnessAndVolumeRejectOutOfRangeOrNonIntegerValues(string name, string? value) =>
        AssertRefused(name, value, null);

    [Theory]
    [InlineData("mute", "on")]
    [InlineData("mute", "off")]
    [InlineData("do_not_disturb", "on")]
    [InlineData("do_not_disturb", "off")]
    [InlineData("game_mode", "on")]
    [InlineData("game_mode", "off")]
    [InlineData("theme", "light")]
    [InlineData("theme", "dark")]
    public void BooleanAndThemeActionsAcceptOnlyTheirExactTokens(string name, string value) =>
        AssertAllowed(name, value, null);

    [Theory]
    [InlineData("mute", "true")]
    [InlineData("mute", "ON")]
    [InlineData("mute", "enabled")]
    [InlineData("mute", "1")]
    [InlineData("mute", "")]
    [InlineData("mute", null)]
    [InlineData("do_not_disturb", "yes")]
    [InlineData("game_mode", "On")]
    [InlineData("theme", "Dark")]
    [InlineData("theme", "system")]
    [InlineData("theme", "")]
    public void BooleanAndThemeActionsRejectAnythingElse(string name, string? value) =>
        AssertRefused(name, value, null);

    [Fact]
    public void StartFocusAcceptsOneToTwoHundredFortyMinutes()
    {
        for (int minutes = 1; minutes <= 240; minutes++)
            AssertAllowed("start_focus", minutes.ToString(CultureInfo.InvariantCulture), "normal");
    }

    [Fact]
    public void LegacyGentleFocusModeStartsNormal()
    {
        var decision = AiSafeActions.Validate("start_focus", "60", "gentle", Catalog);
        Assert.True(decision.Allowed);
        Assert.Equal("normal", decision.Action!.Mode);
        Assert.True(AiSafeActions.IsValid(decision.Action, Catalog));
    }

    [Theory]
    [InlineData("0", "normal")]
    [InlineData("241", "normal")]
    [InlineData("-1", "normal")]
    [InlineData("1.5", "normal")]
    [InlineData(" 60", "normal")]
    [InlineData("60", null)]
    [InlineData("60", "")]
    [InlineData("60", "Gentle")]
    [InlineData("60", "NORMAL")]
    [InlineData("60", "balanced")]
    public void StartFocusRejectsInvalidDurationsAndModes(string? value, string? mode) =>
        AssertRefused("start_focus", value, mode);

    [Theory]
    [InlineData("open_app", "Notepad")]
    [InlineData("open_settings", "Display")]
    [InlineData("open_workspace", "Work")]
    [InlineData("switch_workspace", "Home")]
    [InlineData("apply_layout", "Coding")]
    [InlineData("stop_focus", null)]
    [InlineData("show_desktop", null)]
    public void CatalogueAndValueLessActionsAcceptValidExactValues(string name, string? value) =>
        AssertAllowed(name, value, null);

    [Theory]
    [InlineData("open_app", "notepad")]
    [InlineData("open_app", "Notepad ")]
    [InlineData("open_app", "NotepadX")]
    [InlineData("open_app", "")]
    [InlineData("open_settings", "display")]
    [InlineData("open_settings", "Display\n")]
    [InlineData("open_workspace", "Office")]
    [InlineData("switch_workspace", "Office")]
    [InlineData("apply_layout", "coding")]
    [InlineData("apply_layout", "MediaX")]
    [InlineData("stop_focus", "")]
    [InlineData("show_desktop", "yes")]
    public void CatalogueActionsRejectMissingMismatchedOrControlValues(string name, string? value) =>
        AssertRefused(name, value, null);

    [Fact]
    public void DuplicateCatalogueNamesAreNeverExecutableEvenWhenTheyMatch()
    {
        var duplicateApps = Catalog with { Apps = new[] { "Notepad", "Notepad" } };
        var duplicateSettings = Catalog with { SettingsPages = new[] { "Display", "Display" } };
        var duplicateWorkspaces = Catalog with { Workspaces = new[] { "Work", "Work" } };
        var duplicateLayouts = Catalog with { Layouts = new[] { "Coding", "Coding" } };
        AssertRefused("open_app", "Notepad", null, duplicateApps);
        AssertRefused("open_settings", "Display", null, duplicateSettings);
        AssertRefused("open_workspace", "Work", null, duplicateWorkspaces);
        AssertRefused("apply_layout", "Coding", null, duplicateLayouts);
    }

    [Fact]
    public void CatalogueNamesMustBeNonEmptyControlFreeAndAtMostTwoHundredCharacters()
    {
        var oversized = Catalog with { Apps = new[] { new string('a', 201) } };
        var control = Catalog with { Apps = new[] { "Note\npad" } };
        AssertRefused("open_app", new string('a', 201), null, oversized);
        AssertRefused("open_app", "Note\npad", null, control);
        AssertRefused("open_app", "   ", null);
    }

    [Theory]
    [InlineData("shell", "whoami")]
    [InlineData("run_shell", "start calc")]
    [InlineData("delete", "important.txt")]
    [InlineData("delete_file", "important.txt")]
    [InlineData("restart", "now")]
    [InlineData("shutdown", "now")]
    [InlineData("network", "https://example.invalid")]
    [InlineData("http_request", "https://example.invalid")]
    [InlineData("registry", "HKCU\\Software\\FlowDesk")]
    [InlineData("registry_set", "HKCU\\Software\\FlowDesk")]
    [InlineData("import", "System.Diagnostics.Process")]
    [InlineData("file_write", "important.txt")]
    [InlineData("process_kill", "notepad")]
    [InlineData("open_url", "https://example.invalid")]
    public void UnknownAndDangerousActionNamesAreRejectedEvenWithPlausibleValues(string name, string value)
    {
        AssertRefused(name, value, null);
        AssertRefusedParse(JsonSerializer.Serialize(new { actions = new[] { new { name, value } } }));
    }

    [Fact]
    public void DangerousActionsMixedIntoAProviderEnvelopeAreStillRejected()
    {
        const string json =
            """{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"shell","arguments":"{\"value\":\"whoami\"}"}},{"type":"function","function":{"name":"volume","arguments":"{\"value\":\"40\"}"}}]}}]}""";
        var decisions = AiSafeActions.Parse(json, Catalog);
        Assert.Equal(2, decisions.Count);
        Assert.False(decisions[0].Allowed);
        Assert.True(decisions[1].Allowed);
    }

    [Theory]
    [InlineData("""{"actions":[{"name":"volume","value":"40","extra":1}]}""")]
    [InlineData("""{"actions":[{"name":"volume","name":"mute","value":"on"}]}""")]
    [InlineData("""{"actions":[{"name":"volume","value":"40","value":"41"}]}""")]
    [InlineData("""{"actions":[],"actions":[]}""")]
    [InlineData("""{"actions":[{"name":"start_focus","value":"60","mode":1}]}""")]
    [InlineData("""{"actions":[{"name":"start_focus","value":"60","mode":true}]}""")]
    [InlineData("""{"actions":[{"name":"start_focus","value":"60","mode":null}]}""")]
    [InlineData("""{"actions":[{"name":"start_focus","value":"60","mode":["gentle"]}]}""")]
    [InlineData("""{"actions":[{"name":"volume","value":"40","mode":"gentle"}]}""")]
    public void ActionObjectsRejectExtraPropertiesDuplicateKeysAndMalformedModes(string json) =>
        AssertRefusedParse(json);

    [Fact]
    public void ToolArgumentsRejectExtraDuplicateAndNonObjectMembers()
    {
        AssertRefusedParse(
            """{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"volume","arguments":"{\"value\":\"40\",\"extra\":1}"}}]}}]}""");
        AssertRefusedParse(
            """{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"volume","arguments":"{\"value\":\"40\",\"value\":\"41\"}"}}]}}]}""");
        AssertRefusedParse(
            """{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"volume","arguments":"[]"}}]}}]}""");
        AssertRefusedParse(
            """{"content":[{"type":"tool_use","name":"volume","input":{"value":"40","extra":true}}]}""");
        AssertRefusedParse(
            """{"content":[{"type":"tool_use","name":"volume","input":[]}]}""");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"actions\":null}")]
    [InlineData("{\"actions\":{}}")]
    [InlineData("{\"actions\":\"volume\"}")]
    [InlineData("{\"actions\":[null]}")]
    [InlineData("{\"actions\":[1]}")]
    [InlineData("{\"actions\":[{}]}")]
    [InlineData("{\"actions\":[{\"name\":\"volume\"}]}")]
    [InlineData("{\"actions\":[{\"value\":\"40\"}]}")]
    public void MalformedOrIncompletePlansAreRefused(string json) => AssertRefusedParse(json);

    [Fact]
    public void EmptyActionArrayIsAValidNoOpPlan()
    {
        Assert.Empty(AiSafeActions.Parse("""{"actions":[]}""", Catalog));
        Assert.Empty(AiSafeActions.Parse("""{"choices":[{"message":{"tool_calls":[]}}]}""", Catalog));
        Assert.Empty(AiSafeActions.Parse("""{"content":[]}""", Catalog));
    }

    [Fact]
    public void OversizedAndDeeplyNestedJsonIsRefused()
    {
        AssertRefusedParse(new string('x', 65537));
        string deep = string.Concat(Enumerable.Repeat("[", 20)) + "\"40\"" + string.Concat(Enumerable.Repeat("]", 20));
        AssertRefusedParse("{\"actions\":[{\"name\":\"volume\",\"value\":" + deep + "}]}");
    }

    [Fact]
    public void AtMostEightActionsCanBePlanned()
    {
        Assert.Equal(8, AiSafeActions.Parse(VolumeActions(8), Catalog).Count);
        Assert.All(AiSafeActions.Parse(VolumeActions(8), Catalog), decision => Assert.True(decision.Allowed));
        AssertRefusedParse(VolumeActions(9));
    }

    [Theory]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[{},{}]}""")]
    [InlineData("""{"choices":{}}""")]
    [InlineData("""{"choices":[{"message":{}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":{}}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":[null]}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":[{"type":"function"}]}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":[{"type":"other","function":{"name":"volume","arguments":"{}"}}]}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"arguments":"{\"value\":\"40\"}"}}]}}]}""")]
    [InlineData("""{"choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"volume"}}]}}]}""")]
    [InlineData("""{"content":{}}""")]
    [InlineData("""{"content":[{"type":"tool_use"}]}""")]
    [InlineData("""{"content":[{"type":"tool_use","name":"volume"}]}""")]
    [InlineData("""{"content":[{"type":"other","name":"volume","input":{"value":"40"}}]}""")]
    public void MalformedProviderEnvelopesAndMembersAreRefused(string json) => AssertRefusedParse(json);

    [Fact]
    public void StrictJsonActionsAreParsed()
    {
        var decision = ParseOne("""{"actions":[{"name":"volume","value":"40"}]}""");
        Assert.True(decision.Allowed);
        Assert.Equal(AiSafeActionKind.Volume, decision.Action!.Kind);
        Assert.Equal("40", decision.Action.Value);
        Assert.Contains("volume", decision.Display, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"id":"chatcmpl-1","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","tool_calls":[{"id":"call_1","type":"function","function":{"name":"volume","arguments":"{\"value\":\"40\"}"}}]}}]}""")]
    [InlineData("""{"id":"or-1","provider":"OpenRouter","choices":[{"message":{"tool_calls":[{"type":"function","function":{"name":"open_app","arguments":"{\"value\":\"Notepad\"}"}}]}}]}""")]
    [InlineData("""{"id":"ds-1","choices":[{"message":{"reasoning_content":"ignored","tool_calls":[{"type":"function","function":{"name":"mute","arguments":"{\"value\":\"on\"}"}}]}}]}""")]
    public void OpenAICompatibleChoicesMessageToolCallsAreParsed(string json)
    {
        var decision = ParseOne(json);
        Assert.True(decision.Allowed);
    }

    [Fact]
    public void AnthropicContentToolUseIsParsedAndTextBlocksAreIgnored()
    {
        const string json =
            """{"id":"msg_1","type":"message","content":[{"type":"text","text":"Running it."},{"type":"tool_use","id":"toolu_1","name":"open_app","input":{"value":"Notepad"}}]}""";
        var decision = ParseOne(json);
        Assert.True(decision.Allowed);
        Assert.Equal(AiSafeActionKind.OpenApp, decision.Action!.Kind);
        Assert.Equal("Notepad", decision.Action.Value);
    }

    [Fact]
    public void MixedValidAndInvalidActionsKeepTheValidOnesAndSkipTheRest()
    {
        const string json =
            """{"actions":[{"name":"volume","value":"40"},{"name":"shell","value":"whoami"},{"name":"theme","value":"dark"}]}""";
        var decisions = AiSafeActions.Parse(json, Catalog);
        Assert.Equal(3, decisions.Count);
        Assert.True(decisions[0].Allowed);
        Assert.False(decisions[1].Allowed);
        Assert.True(decisions[2].Allowed);
    }

    [Fact]
    public async Task ConfirmExecutesOnlyTheAllowedDecisionsInAMixedPlan()
    {
        const string json =
            """{"actions":[{"name":"volume","value":"40"},{"name":"shell","value":"whoami"},{"name":"theme","value":"dark"}]}""";
        var plan = await PlanAsync(json);
        var executor = new RecordingExecutor();
        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Equal(2, executor.Count);
        Assert.Equal(new[] { AiSafeActionKind.Volume, AiSafeActionKind.Theme }, executor.Executed.Select(a => a.Kind));
    }

    [Fact]
    public async Task FakeProviderOnlyCreatesAnInertPlanUntilExplicitConfirm()
    {
        var provider = new ChunkProvider("""{"actions":[{"name":"volume","value":"40"}]}""");
        var plan = await AiActionPlan.CreateAsync(provider, "set the volume to 40", Catalog, CancellationToken.None);
        Assert.Equal(1, provider.Calls);
        Assert.True(Assert.Single(plan.Decisions).Allowed);

        var executor = new RecordingExecutor();
        _ = plan.Decisions.ToArray();
        Assert.Empty(executor.Executed);

        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        var executed = Assert.Single(executor.Executed);
        Assert.Equal(AiSafeActionKind.Volume, executed.Kind);
        Assert.Equal("40", executed.Value);
    }

    [Fact]
    public async Task PlanCanBeBuiltFromChunkedProviderOutput()
    {
        var provider = new ChunkProvider("""{"actions":[{"name":"vol""", """ume","value":"40"}]}""");
        var plan = await AiActionPlan.CreateAsync(provider, "set volume", Catalog, CancellationToken.None);
        Assert.True(Assert.Single(plan.Decisions).Allowed);
    }

    [Fact]
    public async Task CancelBeforeConfirmationPreventsEveryAction()
    {
        var plan = await PlanAsync(TwoValidActions);
        plan.Cancel();
        var executor = new RecordingExecutor();
        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task ConcurrentConfirmCallsExecuteThePlanExactlyOnce()
    {
        var plan = await PlanAsync(TwoValidActions);
        var executor = new RecordingExecutor { DelayMilliseconds = 20 };
        await Task.WhenAll(
            plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None),
            plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None));
        Assert.Equal(2, executor.Count);
    }

    [Fact]
    public async Task ChangedCatalogueAtConfirmationPreventsExecution()
    {
        const string json =
            """{"actions":[{"name":"open_app","value":"Notepad"},{"name":"open_settings","value":"Display"},{"name":"apply_layout","value":"Coding"}]}""";
        var plan = await PlanAsync(json);
        var executor = new RecordingExecutor();
        var emptied = Catalog with { Apps = Array.Empty<string>(), SettingsPages = Array.Empty<string>(), Layouts = Array.Empty<string>() };
        await plan.ConfirmAsync(executor, () => emptied, CancellationToken.None);
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task AlreadyCancelledTokenExecutesNothing()
    {
        var plan = await PlanAsync(TwoValidActions);
        var executor = new RecordingExecutor();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            plan.ConfirmAsync(executor, () => Catalog, cancellation.Token));
        Assert.Empty(executor.Executed);
    }

    [Fact]
    public async Task CancellationBetweenActionsStopsTheRemainder()
    {
        var plan = await PlanAsync(TwoValidActions);
        using var cancellation = new CancellationTokenSource();
        var executor = new CancellingExecutor(cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            plan.ConfirmAsync(executor, () => Catalog, cancellation.Token));
        Assert.Equal(1, executor.Count);
    }

    [Fact]
    public async Task CancelDuringTheFirstActionStopsTheRemainderWithoutACancelledToken()
    {
        var plan = await PlanAsync(TwoValidActions);
        var executor = new CancelOnFirstExecutor(plan);
        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Equal(1, executor.Count);
        Assert.Equal(AiSafeActionKind.Volume, Assert.Single(executor.Executed).Kind);
    }

    [Fact]
    public async Task AThrowingActionDoesNotAbortTheRemainingPlan()
    {
        var plan = await PlanAsync(TwoValidActions);
        var executor = new ThrowingExecutor(AiSafeActionKind.Volume);
        var outcomes = await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Equal(2, executor.Count);
        Assert.Collection(outcomes,
            first =>
            {
                Assert.Equal(AiSafeActionKind.Volume, first.Decision.Action!.Kind);
                Assert.Equal(AiActionStatus.Failed, first.Status);
            },
            second =>
            {
                Assert.Equal(AiSafeActionKind.Mute, second.Decision.Action!.Kind);
                Assert.Equal(AiActionStatus.Succeeded, second.Status);
            });
    }

    [Fact]
    public async Task AnExecutorReportingFailureMarksOnlyThatActionFailedAndContinues()
    {
        var plan = await PlanAsync(TwoValidActions);
        var executor = new ReportingExecutor(AiSafeActionKind.Volume);
        var outcomes = await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Equal(2, executor.Count);
        Assert.Equal(2, outcomes.Count);
        Assert.Equal(AiActionStatus.Failed, outcomes[0].Status);
        Assert.Equal(AiActionStatus.Succeeded, outcomes[1].Status);
    }

    [Fact]
    public void ResultSummaryCountsRunsSkipsAndFailures()
    {
        var ran = new AiActionOutcome(new AiActionDecision(null, "Volume: 40", null), AiActionStatus.Succeeded);
        var skipped = new AiActionOutcome(new AiActionDecision(null, "Not allowed", "Unknown action"), AiActionStatus.Skipped);
        var failed = new AiActionOutcome(new AiActionDecision(null, "Mute: on", null), AiActionStatus.Failed);

        var mixed = AiSafeActions.Summarize([ran, skipped]);
        Assert.Equal("Safe actions finished: 1 ran, 1 skipped.", mixed.Text);
        Assert.True(mixed.Warning);

        var success = AiSafeActions.Summarize([ran, ran]);
        Assert.Equal("Safe actions finished: 2 ran.", success.Text);
        Assert.False(success.Warning);

        var problem = AiSafeActions.Summarize([ran, failed]);
        Assert.Equal("Safe actions finished: 1 ran, 1 failed.", problem.Text);
        Assert.True(problem.Warning);

        var none = AiSafeActions.Summarize([]);
        Assert.Equal("Safe actions finished.", none.Text);
        Assert.False(none.Warning);
    }

    [Fact]
    public void DecisionsAreASnapshotThatMutatingTheOriginalListCannotChange()
    {
        var first = new AiActionDecision(new AiSafeAction(AiSafeActionKind.Volume, "40"), "Volume: 40", null);
        var second = new AiActionDecision(new AiSafeAction(AiSafeActionKind.Mute, "on"), "Mute: on", null);
        var source = new List<AiActionDecision> { first, second };
        var plan = new AiActionPlan(source);

        source.Clear();
        source.Add(new AiActionDecision(null, "Not allowed", "Unknown or invalid action — skipped"));

        Assert.Equal(2, plan.Decisions.Count);
        Assert.Same(first, plan.Decisions[0]);
        Assert.Same(second, plan.Decisions[1]);
    }

    [Fact]
    public void DecisionsCannotBeMutatedThroughTheOriginalArrayTheExposedListOrACopy()
    {
        var decision = new AiActionDecision(new AiSafeAction(AiSafeActionKind.Volume, "40"), "Volume: 40", null);
        var source = new[] { decision };
        var plan = new AiActionPlan(source);
        var refused = new AiActionDecision(null, "Not allowed", "Unknown or invalid action — skipped");

        source[0] = refused;
        Assert.Same(decision, plan.Decisions[0]);

        Assert.IsNotType<AiActionDecision[]>(plan.Decisions);
        var exposed = Assert.IsAssignableFrom<IList<AiActionDecision>>(plan.Decisions);
        Assert.Throws<NotSupportedException>(() => { exposed[0] = refused; });
        Assert.Throws<NotSupportedException>(() => exposed.Add(refused));
        Assert.Throws<NotSupportedException>(() => exposed.RemoveAt(0));

        var copy = plan.Decisions.ToArray();
        copy[0] = refused;
        Assert.Same(decision, plan.Decisions[0]);
    }

    [Theory]
    [InlineData("I cannot help with that.")]
    [InlineData("not json at all")]
    [InlineData("""{"actions":[{"name":"shell","value":"whoami"}]}""")]
    public async Task ProviderRefusalOrMaliciousTextNeverCreatesAnExecutablePlan(string text)
    {
        var provider = new ChunkProvider(text);
        var plan = await AiActionPlan.CreateAsync(provider, "do it", Catalog, CancellationToken.None);
        var executor = new RecordingExecutor();
        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Empty(executor.Executed);
        Assert.DoesNotContain(plan.Decisions, decision => decision.Allowed);
    }

    [Fact]
    public async Task OversizedProviderOutputNeverCreatesAnExecutablePlan()
    {
        var provider = new ChunkProvider(new string('x', 65536), "x");
        var plan = await AiActionPlan.CreateAsync(provider, "do it", Catalog, CancellationToken.None);
        var executor = new RecordingExecutor();
        await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Empty(executor.Executed);
        Assert.DoesNotContain(plan.Decisions, decision => decision.Allowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankRequestsNeverCallTheProvider(string request)
    {
        var provider = new ChunkProvider("""{"actions":[]}""");
        var plan = await AiActionPlan.CreateAsync(provider, request, Catalog, CancellationToken.None);
        Assert.Equal(0, provider.Calls);
        Assert.DoesNotContain(plan.Decisions, decision => decision.Allowed);
    }

    [Fact]
    public async Task OversizedRequestsNeverCallTheProvider()
    {
        var provider = new ChunkProvider("""{"actions":[]}""");
        var plan = await AiActionPlan.CreateAsync(provider, new string('a', 4001), Catalog, CancellationToken.None);
        Assert.Equal(0, provider.Calls);
        Assert.DoesNotContain(plan.Decisions, decision => decision.Allowed);
    }

    private static async Task<AiActionPlan> PlanAsync(string json) =>
        await AiActionPlan.CreateAsync(new ChunkProvider(json), "do it", Catalog, CancellationToken.None);

    private static string VolumeActions(int count) => JsonSerializer.Serialize(new
    {
        actions = Enumerable.Range(0, count).Select(_ => new { name = "volume", value = "40" }).ToArray()
    });

    private static AiActionDecision ParseOne(string json) => Assert.Single(AiSafeActions.Parse(json, Catalog));

    private static void AssertAllowed(string name, string? value, string? mode, AiActionCatalog? catalog = null)
    {
        var decision = AiSafeActions.Validate(name, value, mode, catalog ?? Catalog);
        Assert.True(decision.Allowed, $"{name}/{value}/{mode} should be allowed but was refused: {decision.Error}");
        Assert.NotNull(decision.Action);
        Assert.Null(decision.Error);
    }

    private static void AssertRefused(string name, string? value, string? mode, AiActionCatalog? catalog = null)
    {
        var decision = AiSafeActions.Validate(name, value, mode, catalog ?? Catalog);
        AssertRefused(decision);
    }

    private static void AssertRefusedParse(string json)
    {
        var decisions = AiSafeActions.Parse(json, Catalog);
        Assert.Single(decisions);
        AssertRefused(decisions[0]);
    }

    private static void AssertRefused(AiActionDecision decision)
    {
        Assert.False(decision.Allowed);
        Assert.Null(decision.Action);
        Assert.NotNull(decision.Error);
    }

    private sealed class ChunkProvider(params string[] chunks) : IAiAnswerProvider
    {
        public int Calls;
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, [EnumeratorCancellation] CancellationToken token)
        {
            Calls++;
            await Task.Yield();
            foreach (string chunk in chunks)
            {
                token.ThrowIfCancellationRequested();
                yield return new(chunk);
            }
        }
    }

    private sealed class RecordingExecutor : IAiActionExecutor
    {
        private readonly object gate = new();
        private readonly List<AiSafeAction> executed = new();
        public int DelayMilliseconds { get; init; }
        public IReadOnlyList<AiSafeAction> Executed { get { lock (gate) return executed.ToArray(); } }
        public int Count { get { lock (gate) return executed.Count; } }
        public async Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            if (DelayMilliseconds > 0) await Task.Delay(DelayMilliseconds, token);
            else await Task.Yield();
            lock (gate) executed.Add(action);
            return true;
        }
    }

    private sealed class ThrowingExecutor(AiSafeActionKind kind) : IAiActionExecutor
    {
        private readonly object gate = new();
        public int Count { get; private set; }
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            lock (gate) Count++;
            if (action.Kind == kind) throw new InvalidOperationException("the device failed");
            return Task.FromResult(true);
        }
    }

    private sealed class ReportingExecutor(AiSafeActionKind kind) : IAiActionExecutor
    {
        private readonly object gate = new();
        public int Count { get; private set; }
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            lock (gate) Count++;
            return Task.FromResult(action.Kind != kind);
        }
    }

    private sealed class CancellingExecutor(CancellationTokenSource cancellation) : IAiActionExecutor
    {
        public int Count;
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            Count++;
            cancellation.Cancel();
            return Task.FromResult(true);
        }
    }

    private sealed class CancelOnFirstExecutor(AiActionPlan plan) : IAiActionExecutor
    {
        private readonly object gate = new();
        private readonly List<AiSafeAction> executed = new();
        public IReadOnlyList<AiSafeAction> Executed { get { lock (gate) return executed.ToArray(); } }
        public int Count { get { lock (gate) return executed.Count; } }
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            lock (gate)
            {
                executed.Add(action);
                if (executed.Count == 1) plan.Cancel();
            }
            return Task.FromResult(true);
        }
    }
}
