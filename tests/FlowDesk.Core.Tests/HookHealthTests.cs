using FlowDesk.Core.Hotkeys;

namespace FlowDesk.Core.Tests;

/// <summary>T04: the low-level hook watchdog decision (timestamps are Environment.TickCount64 ms).</summary>
public sealed class HookHealthTests
{
    private const long Now = 100_000;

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
