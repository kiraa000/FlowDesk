using System.Diagnostics;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiGuidanceTests
{
    private static readonly AiActionCatalog Catalog = new([], [], [], []);
    private static AiActionDecision Parse(string page = "night-light", params string[] steps) => Assert.Single(AiSafeActions.Parse(
        JsonSerializer.Serialize(new { actions = new[] { new { name = "guide", page, steps = steps.Length == 0 ? new[] { "Turn Night light on." } : steps } } }), Catalog));

    [Fact]
    public void ValidGuideHasTypedKnownIdAndBoundedDisplayOnlySteps()
    {
        var decision = Parse("night-light", "Turn Night light on.", "Choose a comfortable strength.");
        Assert.True(decision.Allowed);
        Assert.Equal(AiSafeActionKind.Guide, decision.Action!.Kind);
        Assert.Equal("night-light", decision.Action.Guide!.Page);
        Assert.Equal(2, decision.Action.Guide.Steps.Count);
        Assert.True(AiSafeActions.IsValid(decision.Action, Catalog));
        Assert.Equal("", decision.Action.Value); Assert.Null(decision.Action.Setting);
    }

    [Theory]
    [InlineData("not-a-page")]
    [InlineData("ms-settings:windowsupdate-action")]
    [InlineData("main.cpl;calc.exe")]
    [InlineData("https://example.invalid")]
    [InlineData("D:\\evil.exe")]
    public void UnknownOrInjectedPageShowsStepsWithoutLaunching(string page)
    {
        var decision = Parse(page, "Open Windows Settings yourself.");
        Assert.True(decision.Allowed); Assert.Null(decision.Action!.Guide!.Page);
        Assert.Contains("I can't open that page", decision.Display);
        Assert.True(AiGuidance.Open(decision.Action.Guide, @"D:\Windows\System32", _ => throw new Exception("Must not launch")));
        Assert.Contains("I can't open that page", AiGuidance.Display([new(decision, AiActionStatus.Succeeded)]));
        Assert.Contains("Open Windows Settings yourself.", decision.Display);
    }

    [Fact]
    public void HtmlLinksAndCommandInjectionInStepsAreInertText()
    {
        string[] text = ["<a href='https://example.invalid'>Click</a>", "powershell.exe -Command evil; & calc.exe", "[link](file:///D:/evil.exe)"];
        var decision = Parse("display", text);
        ProcessStartInfo? launched = null;
        Assert.True(AiGuidance.Open(decision.Action!.Guide!, @"D:\Windows\System32", start => { launched = start; return true; }));
        Assert.Equal("ms-settings:display", launched!.FileName);
        Assert.Empty(launched.Arguments); Assert.Empty(launched.ArgumentList);
        string display = AiGuidance.Display([new(decision, AiActionStatus.Succeeded)]);
        foreach (string line in text) Assert.Contains(line, display); // Rendered as Run.Text, never a link/control.
    }

    [Fact]
    public void StepAndActionLimitsAreEnforcedWithoutTruncation()
    {
        Assert.True(Parse("display", Enumerable.Repeat(new string('x', 160), 5).ToArray()).Allowed);
        Assert.False(Parse("display", new string('x', 161)).Allowed);
        Assert.False(Parse("display", Enumerable.Repeat("step", 6).ToArray()).Allowed);
        foreach (string line in new[] { "", " ", "line\nline", "line\rline", "\u0000", "text\u202Eevil" }) Assert.False(Parse("display", line).Allowed);
        string item = "{\"name\":\"guide\",\"page\":\"display\",\"steps\":[\"Pick a scale.\"]}";
        Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[" + string.Join(',', Enumerable.Repeat(item, 9)) + "]}", Catalog)).Allowed);
    }

    [Theory]
    [InlineData("{\"name\":\"guide\",\"page\":1,\"steps\":[\"x\"]}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":\"x\"}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":[1]}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":[]}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":[null]}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"page\":\"sound\",\"steps\":[\"x\"]}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":[\"x\"],\"command\":\"calc.exe\"}")]
    [InlineData("{\"name\":\"guide\",\"page\":\"display\",\"steps\":[\"x\"],\"value\":\"anything\"}")]
    [InlineData("{\"name\":\"volume\",\"page\":\"display\",\"steps\":[\"x\"],\"value\":\"40\"}")]
    public void MalformedOrExtraGuideFieldsAreRefused(string item)
        => Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[" + item + "]}", Catalog)).Allowed);

    [Fact]
    public void BothProviderToolEnvelopesParseGuidance()
    {
        string args = "{\"page\":\"power\",\"steps\":[\"Choose a sleep time.\"]}";
        string openai = "{\"choices\":[{\"message\":{\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"guide\",\"arguments\":" + JsonSerializer.Serialize(args) + "}}]}}]}";
        string anthropic = "{\"content\":[{\"type\":\"tool_use\",\"name\":\"guide\",\"input\":" + args + "}]}";
        Assert.True(Assert.Single(AiSafeActions.Parse(openai, Catalog)).Allowed);
        Assert.True(Assert.Single(AiSafeActions.Parse(anthropic, Catalog)).Allowed);
    }

    [Fact]
    public void CatalogueIdsAreUniqueAndTargetsCannotBeSuppliedByTheModel()
    {
        Assert.Equal(SettingsPageCatalog.Targets.Count, SettingsPageCatalog.Targets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (var target in SettingsPageCatalog.Targets)
        {
            var start = AiGuidance.LaunchInfo(target.Id, @"D:\Windows\System32")!;
            if (target.Uri is not null)
            {
                Assert.StartsWith("ms-settings:", start.FileName); Assert.Equal(target.Uri, start.FileName);
                Assert.True(start.UseShellExecute); Assert.Empty(start.ArgumentList);
            }
            else
            {
                Assert.Equal(@"D:\Windows\System32\control.exe", start.FileName);
                Assert.False(start.UseShellExecute);
                Assert.Equal(Path.Combine(@"D:\Windows\System32", target.Applet!), Assert.Single(start.ArgumentList));
                Assert.Contains(target.Applet, new[] { "main.cpl", "desk.cpl", "sysdm.cpl", "mmsys.cpl", "powercfg.cpl", "ncpa.cpl", "appwiz.cpl" });
                Assert.Empty(start.Arguments);
            }
        }
        Assert.Null(AiGuidance.LaunchInfo("ms-settings:display", @"D:\Windows\System32"));
        Assert.Null(AiGuidance.LaunchInfo("control-mouse & evil", @"D:\Windows\System32"));
        Assert.Null(AiGuidance.LaunchInfo(null, @"D:\Windows\System32"));
    }

    [Fact]
    public void PromptListsEveryPageIdAndPrefersSettingsBeforeGuidance()
    {
        string prompt = AiSafeActions.Prompt("turn on night light", Catalog);
        foreach (var page in SettingsPageCatalog.Targets) Assert.Contains(page.Id, prompt);
        Assert.Contains("Prefer set_setting", prompt); Assert.Contains("Refuse requests to perform destructive", prompt);
        Assert.Contains("user makes the change", prompt);
        foreach (string id in new[] { "display", "night-light", "power", "mouse", "typing", "network-vpn", "privacy-filesystem", "windows-update", "default-apps", "control-mouse" })
            Assert.NotNull(SettingsPageCatalog.Find(id));
    }

    [Fact]
    public async Task PlanNeedsConfirmationAndOnlyLaunchesFixedTargetOnce()
    {
        var d = Parse("control-mouse", "Choose Buttons, then pick your primary button.");
        int calls = 0;
        var executor = new Executor(start => { calls++; Assert.EndsWith("control.exe", start.FileName); Assert.EndsWith("main.cpl", Assert.Single(start.ArgumentList)); return true; });
        var cancelled = new AiActionPlan([d]); cancelled.Cancel();
        Assert.Empty(await cancelled.ConfirmAsync(executor, () => Catalog, CancellationToken.None)); Assert.Equal(0, calls);
        var plan = new AiActionPlan([d]); Assert.Equal(0, calls);
        var outcomes = await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None);
        Assert.Equal(AiActionStatus.Succeeded, Assert.Single(outcomes).Status); Assert.Equal(1, calls);
        Assert.Empty(await plan.ConfirmAsync(executor, () => Catalog, CancellationToken.None)); Assert.Equal(1, calls);
    }

    [Fact]
    public void LaunchFailureStillShowsStepsAndNormalDeactivationStillClosesPalette()
    {
        var d = Parse("display", "Choose Scale.");
        Assert.False(AiGuidance.Open(d.Action!.Guide!, @"D:\Windows\System32", _ => false));
        string display = AiGuidance.Display([new(d, AiActionStatus.Failed)]);
        Assert.Contains("I can't open that page", display); Assert.Contains("Choose Scale.", display);
        Assert.True(PaletteFocusRules.ShouldHideOnDeactivation(true, false, false, true));
        Assert.False(PaletteFocusRules.ShouldHideOnDeactivation(true, false, false, true, keepGuideVisible: true));
    }

    [Fact]
    public void ForgedGuidanceCannotBeUsedOnOtherActionsOrForDirectUnknownLaunches()
    {
        var guide = new AiGuide("ms-settings:windowsupdate-action", ["Do not execute this."]);
        Assert.False(AiGuidance.Open(guide, @"D:\Windows\System32", _ => throw new Exception("Must not launch")));
        Assert.False(AiSafeActions.IsValid(new(AiSafeActionKind.Guide, "evil", Guide: new("display", ["x"])), Catalog));
        Assert.False(AiSafeActions.IsValid(new(AiSafeActionKind.Volume, "40", Guide: new("display", ["x"])), Catalog));
        Assert.False(AiSafeActions.IsValid(new(AiSafeActionKind.Guide, "", Mode: "normal", Guide: new("display", ["x"])), Catalog));
    }
    private sealed class Executor(Func<ProcessStartInfo, bool> launch) : IAiActionExecutor
    {
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token) => Task.FromResult(AiGuidance.Open(action.Guide!, @"D:\Windows\System32", launch));
    }
}
