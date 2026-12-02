using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;
using System.Text.Json;

namespace FlowDesk.Core.Tests;

public sealed class AiDesktopActionsTests
{
    private static AiActionCatalog Catalog => new([], [], ["Study"], [], RunningApps: ["Editor", "Browser"], Monitors: ["Main", "Side"]);
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToolSchemasAreClosedAndHaveTheSameActions(bool anthropic)
    {
        using var document = JsonDocument.Parse(AiRequestBuilder.DesktopActionToolSchemas(anthropic));
        Assert.Equal(8, document.RootElement.GetArrayLength());
        foreach (var tool in document.RootElement.EnumerateArray())
        {
            var function = anthropic ? tool : tool.GetProperty("function");
            Assert.True(AiDesktopActions.Handles(function.GetProperty("name").GetString()) || AiTimerActions.Handles(function.GetProperty("name").GetString()) || function.GetProperty("name").GetString() == "start_focus");
            Assert.False(function.GetProperty(anthropic ? "input_schema" : "parameters").GetProperty("additionalProperties").GetBoolean());
        }
    }
    [Theory]
    [InlineData("snap_window", "\"app\":\"Editor\",\"position\":\"left\"")]
    [InlineData("move_window_to_monitor", "\"app\":\"Editor\",\"monitor\":\"Side\"")]
    [InlineData("move_window_to_monitor", "\"app\":\"Editor\",\"monitor\":\"next\"")]
    [InlineData("focus_window", "\"app\":\"Editor\"")]
    [InlineData("minimize_other_windows", "\"app\":\"Editor\"")]
    [InlineData("save_workspace", "\"workspace_name\":\"New study\"")]
    public void ValidActionsRoundTripAndRevalidate(string name, string properties)
    {
        var decision = Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"" + name + "\"," + properties + "}]}", Catalog));
        Assert.True(decision.Allowed);
        Assert.True(AiSafeActions.IsValid(decision.Action!, Catalog));
        if (decision.Action!.App is not null)
        {
            Assert.Contains("Editor", decision.Display);
            Assert.False(AiSafeActions.IsValid(decision.Action, Catalog with { RunningApps = [] }));
            Assert.False(AiSafeActions.IsValid(decision.Action, Catalog with { RunningApps = ["Editor", "Editor"] }));
        }
        Assert.False(AiSafeActions.IsValid(decision.Action with { Mode = "normal" }, Catalog));
        Assert.False(AiSafeActions.IsValid(decision.Action with { Guide = new("display", []) }, Catalog));
    }
    [Theory]
    [InlineData("{\"name\":\"snap_window\",\"app\":\"Editor\",\"position\":\"left\",\"position\":\"right\"}")]
    [InlineData("{\"name\":\"snap_window\",\"app\":\"Editor\",\"position\":\"left\",\"command\":\"evil\"}")]
    [InlineData("{\"name\":\"snap_window\",\"app\":\"Editor\",\"position\":\"diagonal\"}")]
    [InlineData("{\"name\":\"focus_window\",\"app\":null}")]
    [InlineData("{\"name\":\"focus_window\",\"app\":\"editor\"}")]
    [InlineData("{\"name\":\"move_window_to_monitor\",\"app\":\"Editor\",\"monitor\":\"Missing\"}")]
    [InlineData("{\"name\":\"save_workspace\",\"workspace_name\":\"study\"}")]
    [InlineData("{\"name\":\"save_workspace\",\"workspace_name\":\" New\"}")]
    public void InvalidOrUnknownFieldsAreRefused(string action) => Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[" + action + "]}", Catalog)).Allowed);
    [Fact]
    public void MinimizeWithoutAppAndWorkspaceCollision()
    {
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"minimize_other_windows\"}]}", Catalog)).Allowed);
        Assert.False(AiSafeActions.IsValid(new(AiSafeActionKind.SaveWorkspace, "STUDY"), Catalog));
        Assert.False(AiSafeActions.IsValid(new(AiSafeActionKind.SaveWorkspace, "Study"), Catalog with { Workspaces = ["Study", "Study"] }));
        Assert.Contains("Save open windows as workspace \"New\"", Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"save_workspace\",\"workspace_name\":\"New\"}]}", Catalog)).Display);
    }
    [Fact] public void NullGenericValueDoesNotRejectDesktopPlanRow()
    {
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"focus_window\",\"app\":\"Editor\",\"value\":null}]}", Catalog)).Allowed);
        Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"focus_window\",\"app\":\"Editor\",\"value\":\"evil\"}]}", Catalog)).Allowed);
    }
    [Fact]
    public void BothCompleteToolEnvelopesAcceptDesktopArguments()
    {
        string args = "{\"app\":\"Editor\",\"position\":\"top_left\"}";
        string openai = JsonSerializer.Serialize(new { choices = new[] { new { message = new { tool_calls = new[] { new { type = "function", function = new { name = "snap_window", arguments = args } } } } } } });
        Assert.True(Assert.Single(AiSafeActions.Parse(openai, Catalog)).Allowed);
        Assert.True(Assert.Single(AiSafeActions.Parse("{\"content\":[{\"type\":\"tool_use\",\"name\":\"save_workspace\",\"input\":{\"name\":\"New\"}}]}", Catalog)).Allowed);
    }
    [Fact]
    public async Task AdministratorFailureDoesNotStopTheNextAction()
    {
        var plan = new AiActionPlan([new(new(AiSafeActionKind.FocusWindow, "", App: "Editor"), "Focus Editor", null),
            new(new(AiSafeActionKind.ShowDesktop, ""), "Show desktop", null)]);
        var outcomes = await plan.ConfirmAsync(new DeniedExecutor(), () => Catalog, default);
        Assert.Equal("Failed: needs administrator", outcomes[0].Error);
        Assert.Equal(AiActionStatus.Succeeded, outcomes[1].Status);
    }
    private sealed class DeniedExecutor : IAiActionExecutor
    {
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token) => action.Kind == AiSafeActionKind.FocusWindow ? throw new AiWindowAccessException() : Task.FromResult(true);
    }
    [Fact]
    public async Task CancellingDuringFreshCatalogueReadPreventsExecution()
    {
        var plan = new AiActionPlan([new(new(AiSafeActionKind.ShowDesktop, ""), "Show desktop", null)]);
        var catalogue = new TaskCompletionSource<AiActionCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new CountingExecutor();
        var run = plan.ConfirmAsync(executor, _ => catalogue.Task, default);
        plan.Cancel();
        catalogue.SetResult(Catalog);
        Assert.Empty(await run);
        Assert.Equal(0, executor.Calls);
    }
    [Fact]
    public async Task FreshAsyncCatalogueIsCheckedForEachStepAndPlanIsConsumedOnce()
    {
        var decision = new AiActionDecision(new(AiSafeActionKind.FocusWindow, "", App: "Editor"), "Focus", null);
        var plan = new AiActionPlan([decision, decision]);
        int reads = 0;
        var executor = new CountingExecutor();
        var results = await plan.ConfirmAsync(executor, _ => Task.FromResult(++reads == 1 ? Catalog : Catalog with { RunningApps = [] }), default);
        Assert.Equal(AiActionStatus.Succeeded, results[0].Status);
        Assert.Equal(AiActionStatus.Skipped, results[1].Status);
        Assert.Equal(1, executor.Calls);
        Assert.Empty(await plan.ConfirmAsync(executor, () => Catalog, default));
    }
    private sealed class CountingExecutor : IAiActionExecutor
    {
        public int Calls;
        public Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token) { Calls++; return Task.FromResult(true); }
    }
    private static (AiWindowActions Actions, FakeWindowSystem Windows, PaletteTargetOps Ops) Setup(Func<bool>? access = null)
    {
        var windows = new FakeWindowSystem();
        var ops = new PaletteTargetOps();
        windows.Add("editor.exe", "Private document title");
        return (new(windows, ops, new(ops, windows, new PaletteTargetDesktops()), w => w.ExeName == "editor" ? "Editor" : "Other", _ => access?.Invoke() ?? true), windows, ops);
    }
    [Fact]
    public void MostRecentWindowOnlyAndNoForegroundRead()
    {
        var (actions, windows, ops) = Setup();
        windows.Add("editor.exe", "Another private title");
        Assert.True(actions.Execute(new(AiSafeActionKind.SnapWindow, "", App: "Editor", Position: "left")));
        Assert.Equal(windows.GetAppWindows()[0].Handle, Assert.Single(windows.Placed).Handle);
        Assert.Equal(0, ops.ForegroundReads);
        Assert.Single(actions.Snapshot());
    }
    [Fact]
    public void AmbiguousDisplayNamesAndOwnOrShellWindowsAreUntouched()
    {
        var (actions, windows, ops) = Setup();
        var other = windows.Add("other.exe", "Other");
        var own = windows.Add("flowdesk.exe", "Own", pid: windows.OwnProcessId);
        ops.Shell.Add(other.Handle);
        Assert.True(actions.Execute(new(AiSafeActionKind.MinimizeOtherWindows, "")));
        Assert.DoesNotContain(other.Handle, windows.Minimized);
        Assert.DoesNotContain(own.Handle, windows.Minimized);
        var ambiguous = new AiWindowActions(windows, ops, new(ops, windows, new PaletteTargetDesktops()), _ => "Same", _ => true);
        ops.Shell.Clear();
        Assert.False(ambiguous.Execute(new(AiSafeActionKind.FocusWindow, "", App: "Same")));
    }
    [Fact]
    public void DeniedWindowNeverMovesAndOtherWindowsStillMinimize()
    {
        var (actions, windows, _) = Setup(() => false);
        Assert.Throws<AiWindowAccessException>(() => actions.Execute(new(AiSafeActionKind.SnapWindow, "", App: "Editor", Position: "right")));
        Assert.Empty(windows.Placed);
        Assert.Throws<AiWindowAccessException>(() => actions.Execute(new(AiSafeActionKind.MinimizeOtherWindows, "")));
        Assert.Empty(windows.Minimized);
    }
    [Fact] public void MinimizePreflightPreventsPartialEffectsBeforeRefusal()
    {
        var (_, windows, ops) = Setup();
        var denied = windows.Add("other.exe", "Other");
        var actions = new AiWindowActions(windows, ops, new(ops, windows, new PaletteTargetDesktops()),
            w => w.ExeName, w => w.Handle != denied.Handle);
        Assert.Throws<AiWindowAccessException>(() => actions.Execute(new(AiSafeActionKind.MinimizeOtherWindows, "")));
        Assert.Empty(windows.Minimized);
    }
    [Theory]
    [InlineData("center")]
    [InlineData("maximize")]
    [InlineData("top_left")]
    [InlineData("bottom_right")]
    public void PlacementVariantsUseInjectedBackend(string position)
    {
        var (actions, windows, _) = Setup();
        Assert.True(actions.Execute(new(AiSafeActionKind.SnapWindow, "", App: "Editor", Position: position)));
        Assert.Equal(position == "maximize" ? WindowShow.Maximized : WindowShow.Normal, Assert.Single(windows.Placed).Show);
    }
    [Fact]
    public void MonitorMovesUseExactFriendlyNameAndKeepTheWindowOnScreen()
    {
        var (actions, windows, _) = Setup();
        windows.Monitors.Add(new("side", new(-1600, 0, 1600, 900), new(-1600, 0, 1600, 860), false, 96, "Side"));
        Assert.True(actions.Execute(new(AiSafeActionKind.MoveWindowToMonitor, "", App: "Editor", Monitor: "Side")));
        Assert.True(Assert.Single(windows.Placed).Rect.X < 0);
        windows.Placed.Clear();
        Assert.False(actions.Execute(new(AiSafeActionKind.MoveWindowToMonitor, "", App: "Editor", Monitor: "Missing")));
        Assert.Empty(windows.Placed);
        Assert.True(actions.Execute(new(AiSafeActionKind.MoveWindowToMonitor, "", App: "Editor", Monitor: "next")));
    }
    [Fact]
    public void FocusAndMinimizeKeepAllWindowsOfChosenApp()
    {
        var (actions, windows, _) = Setup();
        windows.Add("editor.exe", "Second editor");
        var other = windows.Add("other.exe", "Other");
        Assert.True(actions.Execute(new(AiSafeActionKind.FocusWindow, "", App: "Editor")));
        Assert.NotEqual(other.Handle, windows.Activated);
        Assert.True(actions.Execute(new(AiSafeActionKind.MinimizeOtherWindows, "", App: "Editor")));
        Assert.Equal(other.Handle, Assert.Single(windows.Minimized));
        windows.Windows.RemoveAll(w => w.ExeName == "editor");
        Assert.False(actions.Execute(new(AiSafeActionKind.FocusWindow, "", App: "Editor")));
    }
}
