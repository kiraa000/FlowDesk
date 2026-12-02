using System.Globalization;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiTimerActionsTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static AiActionCatalog Catalog(DateTimeOffset? now = null) => new([], [], [], [], LocalNow: now ?? Now);
    private static AiActionDecision Parse(string name, string args) { using var doc = JsonDocument.Parse(args); return AiTimerActions.Parse(name, doc.RootElement, Now, false, TimeZoneInfo.Utc); }

    [Theory]
    [InlineData("{\"minutes\":10,\"label\":\"tea\"}", 600, "tea")]
    [InlineData("{\"minutes\":1}", 60, null)]
    [InlineData("{\"minutes\":1440}", 86400, null)]
    [InlineData("{\"seconds\":1}", 1, null)]
    [InlineData("{\"seconds\":90,\"label\":\"\"}", 90, "")]
    [InlineData("{\"seconds\":86400}", 86400, null)]
    public void TimersUseExactlyOneBoundedIntegerAndOptionalLabel(string args, int seconds, string? label)
    {
        var decision = Parse("set_timer", args);
        Assert.True(decision.Allowed);
        Assert.Equal(new AiTimedAction(seconds, Text: label), decision.Action!.Timer);
        Assert.True(AiSafeActions.IsValid(decision.Action, Catalog()));
        if (label == "tea") Assert.Equal("Timer · 10 min · tea", decision.Display);
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"minutes\":0}")]
    [InlineData("{\"minutes\":1441}")]
    [InlineData("{\"minutes\":-1}")]
    [InlineData("{\"seconds\":0}")]
    [InlineData("{\"seconds\":86401}")]
    [InlineData("{\"minutes\":1,\"seconds\":60}")]
    [InlineData("{\"minutes\":1.5}")]
    [InlineData("{\"minutes\":\"10\"}")]
    [InlineData("{\"minutes\":true}")]
    [InlineData("{\"minutes\":null}")]
    [InlineData("{\"minutes\":999999999999999999999}")]
    [InlineData("{\"minutes\":1,\"command\":\"run\"}")]
    [InlineData("{\"minutes\":1,\"label\":null}")]
    [InlineData("{\"minutes\":1,\"label\":42}")]
    [InlineData("{\"minutes\":1,\"label\":\"a\\nb\"}")]
    [InlineData("{\"minutes\":1,\"minutes\":2}")]
    public void InvalidTimerShapesAreRefused(string args) => Assert.False(Parse("set_timer", args).Allowed);

    [Fact]
    public void TextLengthLimitsApplyBeforeExecution()
    {
        Assert.True(Parse("set_timer", JsonSerializer.Serialize(new { seconds = 1, label = new string('x', 200) })).Allowed);
        Assert.False(Parse("set_timer", JsonSerializer.Serialize(new { seconds = 1, label = new string('x', 201) })).Allowed);
        Assert.True(Parse("set_reminder", JsonSerializer.Serialize(new { at = "2030-01-01T17:00", text = new string('x', 200) })).Allowed);
        Assert.False(Parse("set_reminder", JsonSerializer.Serialize(new { at = "2030-01-01T17:00", text = new string('x', 201) })).Allowed);
    }
    [Fact]
    public void ReminderCapturesInstantAndShowsPlainPreview()
    {
        var decision = Parse("set_reminder", "{\"at\":\"2030-01-01T17:00\",\"text\":\"call mom\"}");
        Assert.True(decision.Allowed);
        Assert.Equal(Now.AddHours(7), decision.Action!.Timer!.At);
        Assert.Contains("17:00", decision.Display);
        Assert.Contains(" · call mom", decision.Display);
        Assert.True(AiSafeActions.IsValid(decision.Action, Catalog()));
        Assert.False(AiSafeActions.IsValid(decision.Action, Catalog(Now.AddHours(7))));
        Assert.False(AiSafeActions.IsValid(decision.Action, Catalog(Now.AddHours(8))));
    }
    [Theory]
    [InlineData("{\"at\":\"2030-01-01T10:00\",\"text\":\"now\"}")]
    [InlineData("{\"at\":\"2029-12-31T17:00\",\"text\":\"past\"}")]
    [InlineData("{\"at\":\"2030-02-01T10:00\",\"text\":\"too late\"}")]
    [InlineData("{\"at\":\"2030-01-31T10:01\",\"text\":\"too late\"}")]
    [InlineData("{\"at\":\"2030-02-30T17:00\",\"text\":\"invalid\"}")]
    [InlineData("{\"at\":\"2030-1-1T17:00\",\"text\":\"invalid\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00:00\",\"text\":\"invalid\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00Z\",\"text\":\"invalid\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00+00:00\",\"text\":\"invalid\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00\",\"text\":\"\"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00\",\"text\":\" \"}")]
    [InlineData("{\"at\":\"2030-01-01T17:00\",\"text\":null}")]
    [InlineData("{\"at\":\"2030-01-01T17:00\",\"text\":\"call\",\"label\":\"extra\"}")]
    public void InvalidReminderShapesAndDatesAreRefused(string args) => Assert.False(Parse("set_reminder", args).Allowed);
    [Fact]
    public void ReminderThirtyDayBoundaryAndOffsetsAreExact()
    {
        Assert.True(Parse("set_reminder", "{\"at\":\"2030-01-31T10:00\",\"text\":\"limit\"}").Allowed);
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestOffset", TimeSpan.FromHours(5.5), "TestOffset", "TestOffset");
        Assert.True(AiTimerActions.TryLocalTime("2030-01-01T17:00", Now, zone, out var due));
        Assert.Equal(TimeSpan.FromHours(5.5), due.Offset);
        Assert.Equal(Now.AddMinutes(90), due.ToUniversalTime());
        Assert.False(AiTimerActions.TryLocalTime("0001-01-01T00:00", Now, zone, out _));
    }
    [Fact]
    public void InvalidAndAmbiguousDstWallTimesAreNotGuessed()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 10);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 3);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2030, 1, 1), new DateTime(2030, 12, 31), TimeSpan.FromHours(1), start, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestDst", TimeSpan.Zero, "TestDst", "Standard", "Summer", [rule]);
        Assert.False(AiTimerActions.TryLocalTime("2030-03-10T02:30", new(2030, 3, 1, 0, 0, 0, TimeSpan.Zero), zone, out _));
        Assert.False(AiTimerActions.TryLocalTime("2030-11-03T01:30", new(2030, 11, 1, 0, 0, 0, TimeSpan.Zero), zone, out _));
    }
    [Fact]
    public async Task TimePassingBetweenPlanAndConfirmSkipsTheReminder()
    {
        var decision = Parse("set_reminder", "{\"at\":\"2030-01-01T17:00\",\"text\":\"call mom\"}");
        var plan = new AiActionPlan([decision]);
        var executor = new Executor();
        var outcomes = await plan.ConfirmAsync(executor, () => Catalog(Now.AddHours(7)), default);
        Assert.Equal(AiActionStatus.Skipped, Assert.Single(outcomes).Status);
        Assert.Equal(0, executor.Calls);
    }
    [Fact]
    public async Task FailedTimerStepHasPlainReasonAndLaterStepsContinue()
    {
        var plan = new AiActionPlan([Parse("set_timer", "{\"minutes\":10}"), Parse("set_timer", "{\"seconds\":30}")]);
        var executor = new Executor { FailFirst = true };
        var outcomes = await plan.ConfirmAsync(executor, () => Catalog(), default);
        Assert.Equal(AiActionStatus.Failed, outcomes[0].Status);
        Assert.Contains("list is full", outcomes[0].Error);
        Assert.Equal(AiActionStatus.Succeeded, outcomes[1].Status);
        Assert.Empty(await plan.ConfirmAsync(executor, () => Catalog(), default));
        Assert.Equal(2, executor.Calls);
    }
    [Fact]
    public void ExecutionDelegatesAreTypedAndNeverCalledForStaleReminder()
    {
        var timer = Parse("set_timer", "{\"minutes\":10,\"label\":\"tea\"}").Action!;
        Assert.True(AiTimerActions.Execute(timer, (length, label) => length == TimeSpan.FromMinutes(10) && label == "tea", (_, _) => throw new Exception(), Now));
        var reminder = Parse("set_reminder", "{\"at\":\"2030-01-01T17:00\",\"text\":\"call mom\"}").Action!;
        Assert.True(AiTimerActions.Execute(reminder, (_, _) => throw new Exception(), (at, text) => at == Now.AddHours(7) && text == "call mom", Now));
        var error = Assert.Throws<AiTimerActionException>(() => AiTimerActions.Execute(reminder, (_, _) => throw new Exception(), (_, _) => throw new Exception(), Now.AddHours(8)));
        Assert.Contains("time passed", error.Message);
    }
    [Fact]
    public void ForgedPayloadsAndUnrelatedFieldsCannotPassRevalidation()
    {
        var action = Parse("set_timer", "{\"minutes\":10}").Action!;
        Assert.False(AiSafeActions.IsValid(action with { App = "App" }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Timer = null }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Timer = new(0) }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Timer = new(86401) }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Timer = new(60, Now.AddHours(1)) }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Kind = AiSafeActionKind.ShowDesktop }, Catalog()));
        Assert.False(AiSafeActions.IsValid(action with { Kind = AiSafeActionKind.SaveWorkspace, Value = "New" }, Catalog()));
    }
    [Fact]
    public void StrictActionsAndBothToolFormatsUseTheNewParsers()
    {
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"set_timer\",\"minutes\":10,\"label\":\"tea\"}]}", Catalog())).Allowed);
        Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"set_timer\",\"minutes\":10,\"minutes\":20}]}", Catalog())).Allowed);
        string openai = JsonSerializer.Serialize(new { choices = new[] { new { message = new { tool_calls = new[] { new { type = "function", function = new { name = "set_timer", arguments = "{\"seconds\":30}" } } } } } } });
        Assert.True(Assert.Single(AiSafeActions.Parse(openai, Catalog())).Allowed);
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"content\":[{\"type\":\"tool_use\",\"name\":\"set_timer\",\"input\":{\"seconds\":30}}]}", Catalog())).Allowed);
        var localNow = new DateTimeOffset(new DateTime(2030, 1, 1, 10, 0, 0), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2030, 1, 1)));
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"set_reminder\",\"at\":\"2030-01-01T17:00\",\"text\":\"call mom\"}]}", Catalog(localNow))).Allowed);
    }
    [Fact]
    public void PlannerReceivesCurrentLocalTimeAndOffset()
    {
        var now = Now.ToOffset(TimeSpan.FromHours(5.5));
        string prompt = AiSafeActions.Prompt("remind me later", Catalog(now));
        Assert.Contains(now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture), prompt);
        Assert.Contains("set_timer", prompt);
        Assert.Contains("set_reminder", prompt);
        Assert.Equal(8, AiSafeActions.MaxActions);
    }
    private sealed class Executor : IAiActionExecutor
    {
        public int Calls;
        public bool FailFirst;
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(AiTimerActions.Execute(action, (_, _) => !FailFirst || Calls != 1, (_, _) => true, Now));
        }
    }
}
