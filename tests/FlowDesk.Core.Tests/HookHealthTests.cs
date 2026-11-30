using FlowDesk.Core.Hotkeys;

namespace FlowDesk.Core.Tests;

/// <summary>T04: the low-level hook watchdog decision (timestamps are Environment.TickCount64 ms).</summary>
public sealed class HookHealthTests
{
    private const long Now = 100_000;
    private const long Late = 1_000_000; // a clock far enough along for the stale window

    [Fact]
    public void DeadKeyboardHookIsFoundEvenWhenTheMouseHookSawTheLastInput()
    {
        // Mouse alive (saw the last input), keyboard silent for longer than the stale window.
        var decision = HookHealth.Decide(Late, lastInput: Late - 5_000, lastKeyboard: Late - 5_000 - HookHealth.StaleMilliseconds - 1,
            lastMouse: Late - 5_000, hasKeyboard: true, hasMouse: true);
        Assert.True(decision.Keyboard);
        Assert.False(decision.Mouse);
    }

    [Fact]
    public void DeadMouseHookIsFoundWhileTheKeyboardHookIsAlive()
    {
        var decision = HookHealth.Decide(Late, lastInput: Late - 5_000, lastKeyboard: Late - 5_000,
            lastMouse: Late - 5_000 - HookHealth.StaleMilliseconds - 1, hasKeyboard: true, hasMouse: true);
        Assert.False(decision.Keyboard);
        Assert.True(decision.Mouse);
    }

    [Fact]
    public void BothHooksAliveMeansNoReinstall()
    {
        var decision = HookHealth.Decide(Late, lastInput: Late - 5_000, lastKeyboard: Late - 6_000, lastMouse: Late - 5_000,
            hasKeyboard: true, hasMouse: true);
        Assert.Equal((false, false), decision);
    }

    [Fact]
    public void InputMissedByEveryHookReinstallsTheStaleOnesAtOnce()
    {
        // Same fast rule as before: settled input that no hook saw.
        var decision = HookHealth.Decide(Now, lastInput: 90_000, lastKeyboard: 70_000, lastMouse: 75_000, hasKeyboard: true, hasMouse: true);
        Assert.Equal((true, true), decision);
    }

    [Fact]
    public void AHookThatIsNotInstalledIsNeverReinstalledOrCounted()
    {
        var decision = HookHealth.Decide(Late, lastInput: Late - 5_000, lastKeyboard: 0, lastMouse: Late - 5_000,
            hasKeyboard: false, hasMouse: true);
        Assert.Equal((false, false), decision);
    }

    [Fact]
    public void UnsettledInputWaitsForTheNextCheck()
    {
        var decision = HookHealth.Decide(Late, lastInput: Late - 500, lastKeyboard: 1, lastMouse: 1, hasKeyboard: true, hasMouse: true);
        Assert.Equal((false, false), decision);
    }

    [Fact]
    public void SettledInputMissedByTheLastCallbackRequestsReinstall() =>
        // Input 20 s after the last callback and 10 s ago: the hook should have seen it and did not.
        Assert.True(HookHealth.ShouldReinstall(Now, lastInput: 90_000, lastCallback: 70_000));

    [Fact]
    public void ALiveHookKeepsTheCallbackNextToTheInput() =>
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 99_000, lastCallback: 98_990));

    [Fact]
    public void InputThatArrivedInsideTheGracePeriodWaits() =>
        // The gap already proves a missed event, but the input is not settled yet: wait for the next check.
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 99_000, lastCallback: 10_000));

    [Fact]
    public void InputOlderThanTheCallbackIsNotEvidence() =>
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 50_000, lastCallback: 60_000));

    [Fact]
    public void TheGracePeriodIsStrict()
    {
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 30_000 + HookHealth.GraceMilliseconds, lastCallback: 30_000));
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: Now - HookHealth.GraceMilliseconds, lastCallback: 10_000));
    }

    [Fact]
    public void MissingTimestampsNeverReinstall()
    {
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 0, lastCallback: 0));
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 90_000, lastCallback: 0));
        Assert.False(HookHealth.ShouldReinstall(Now, lastInput: 0, lastCallback: 10_000));
    }
}
