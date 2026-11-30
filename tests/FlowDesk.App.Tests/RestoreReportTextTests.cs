using FlowDesk.App.Services;
using FlowDesk.Core.Restore;

namespace FlowDesk.App.Tests;

public sealed class RestoreReportTextTests
{
    [Fact]
    public void SkippedIsInformationalAndShowsItsDetail()
    {
        var report = new RestoreReport(
        [
            new("edge", "Edge", ItemOutcome.Skipped, "The browser is already open, so its open windows keep their tabs"),
            new("code", "Code", ItemOutcome.Launched),
        ], TimeSpan.FromSeconds(1));

        var (message, hasFailures) = RestoreReportText.Summary("Study", report);
        Assert.False(hasFailures);
        Assert.Contains("1 of 2 windows in place", message);
        Assert.Contains("Skipped: Edge", message);
        Assert.Contains("already open", message);
        Assert.Equal("Skipped", RestoreReportText.Outcome(ItemOutcome.Skipped));
        Assert.Contains("already open", RestoreReportText.Detail(report.Items[0]));
    }

    [Fact]
    public void RealFailuresStillWarn()
    {
        var report = new RestoreReport(
        [
            new("discord", "Discord", ItemOutcome.LaunchFailed, "Program not found"),
            new("code", "Code", ItemOutcome.Launched),
        ], TimeSpan.FromSeconds(1));

        var (message, hasFailures) = RestoreReportText.Summary("Study", report);
        Assert.True(hasFailures);
        Assert.Contains("Discord", message);
        Assert.Contains("Program not found", message);
        Assert.Equal("Could not open", RestoreReportText.Outcome(ItemOutcome.LaunchFailed));
    }

    [Theory]
    [InlineData(ItemOutcome.Reused)]
    [InlineData(ItemOutcome.PlaceDenied)]
    [InlineData(ItemOutcome.Skipped)]
    public void Shared_window_note_is_not_repeated_for_each_item_or_placement_note(ItemOutcome outcome)
    {
        const string note = "Pin state unavailable; placed on this desktop only.";
        var report = new RestoreReport([new("one", "Discord", outcome, note), new("two", "Discord", outcome, note)], TimeSpan.Zero)
        { PlacementNotes = [note, note] };
        var (message, failed) = RestoreReportText.Summary("LT141", report);
        Assert.Equal(1, message.Split(note).Length - 1);
        Assert.Equal(outcome == ItemOutcome.PlaceDenied, failed);
        if (outcome == ItemOutcome.Reused) Assert.Contains("2 of 2 windows in place", message);
    }
}
