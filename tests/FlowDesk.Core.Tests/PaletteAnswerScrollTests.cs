using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteAnswerScrollTests
{
    [Fact] public void FirstQuestionKeepsFollowingOnlyWhileNearTheEnd()
    {
        var policy = new PaletteAnswerScrollPolicy();
        Assert.Equal(PaletteAnswerScrollPlan.FollowEnd, policy.Step(0, 0, 300, 300, nearBottom: true));
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(0, 0, 300, 0, nearBottom: false));
        // The decision is re-read every render; a reader who returns to the end follows again.
        Assert.Equal(PaletteAnswerScrollPlan.FollowEnd, policy.Step(0, 0, 300, 280, nearBottom: true));
    }

    [Fact] public void FollowUpPinsItsTopAcrossStreamedGrowth()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        // The turn starts below the fold and has little content under it: go to the end...
        Assert.Equal(PaletteAnswerScrollPlan.Change(100), policy.Step(1, turnTop: 500, scrollableHeight: 100, verticalOffset: 100, nearBottom: true));
        Assert.Equal(PaletteAnswerScrollPin.Pending, policy.Pin);
        // ...and follow the growing end until there is enough room to put the top at the view top.
        Assert.Equal(PaletteAnswerScrollPlan.Change(300), policy.Step(1, 500, 300, 100, true));
        Assert.Equal(PaletteAnswerScrollPlan.Change(500), policy.Step(1, 500, 500, 100, true));
        // Reached: the top is at the view top, so later chunks never move it again.
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 900, 500, true));
        Assert.Equal(PaletteAnswerScrollPin.Reached, policy.Pin);
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 1400, 500, false));
    }

    [Fact] public void ShortTurnNeverScrollsPastItsOwnTop()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(20), policy.Step(1, turnTop: 50, scrollableHeight: 20, verticalOffset: 20, nearBottom: true));
        // Once the short reply ends there may still be nothing below it; the target stays the turn top.
        Assert.Equal(PaletteAnswerScrollPlan.Change(50), policy.Step(1, 50, 200, 20, true));
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 50, 200, 50, true));
        Assert.Equal(PaletteAnswerScrollPin.Reached, policy.Pin);
    }

    [Fact] public void ReaderScrollCancelsThePinUntilTheNextSubmission()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(100), policy.Step(1, 500, 100, 100, true));
        policy.ReaderScrolled();
        Assert.Equal(PaletteAnswerScrollPin.Cancelled, policy.Pin);
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 300, 100, true));
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 900, 100, true));
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(400), policy.Step(2, 900, 400, 100, true));
        Assert.Equal(PaletteAnswerScrollPin.Pending, policy.Pin);
    }

    [Fact] public void ReaderScrollAfterThePinReachedChangesNothing()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(500), policy.Step(1, 500, 500, 100, true));
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 500, 500, true));
        Assert.Equal(PaletteAnswerScrollPin.Reached, policy.Pin);
        policy.ReaderScrolled();
        Assert.Equal(PaletteAnswerScrollPin.Reached, policy.Pin);
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 900, 200, false));
    }

    [Fact] public void EveryNewFollowUpReArmsThePinForTheNewerTurn()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(500), policy.Step(1, 500, 500, 100, true));
        Assert.Equal(PaletteAnswerScrollPlan.None, policy.Step(1, 500, 500, 500, true));
        Assert.Equal(PaletteAnswerScrollPin.Reached, policy.Pin);
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(300), policy.Step(2, 900, 300, 500, false));
        Assert.Equal(PaletteAnswerScrollPin.Pending, policy.Pin);
        Assert.Equal(PaletteAnswerScrollPlan.Change(900), policy.Step(2, 900, 900, 300, false));
    }

    [Fact] public void TargetsAreClampedToTheScrollableView()
    {
        var policy = new PaletteAnswerScrollPolicy();
        policy.SubmissionStarted();
        Assert.Equal(PaletteAnswerScrollPlan.Change(0), policy.Step(1, turnTop: -40, scrollableHeight: 300, verticalOffset: 300, true));
        Assert.Equal(PaletteAnswerScrollPlan.Change(0), policy.Step(1, turnTop: 100, scrollableHeight: -20, verticalOffset: 50, true));
        Assert.Equal(PaletteAnswerScrollPlan.Change(0), policy.Step(1, turnTop: double.NaN, scrollableHeight: 100, verticalOffset: 50, true));
    }
}
