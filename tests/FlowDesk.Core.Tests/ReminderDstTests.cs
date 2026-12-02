using System.Globalization;
using FlowDesk.Core.Palette;
namespace FlowDesk.Core.Tests;
public sealed class ReminderDstTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Fake DST", TimeSpan.FromHours(-5), "Fake DST", "Standard", "Daylight",
        [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2026, 1, 1), new(2026, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 3, 8),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 2, 0, 0), 11, 1))]);
    [Fact] public void TomorrowUsesTargetDatesOffset()
    {
        var now = new DateTimeOffset(2026, 3, 7, 12, 0, 0, TimeSpan.FromHours(-5));
        var parsed = PaletteTimers.Parse("remind tomorrow 9:00 call", now, CultureInfo.InvariantCulture, Zone);
        Assert.Null(parsed.Error);
        Assert.Equal(TimeSpan.FromHours(-4), parsed.DueLocal!.Value.Offset);
        Assert.Equal(9, parsed.DueLocal.Value.Hour);
        Assert.Equal(TimeSpan.FromHours(20), parsed.DueLocal.Value - now);
    }
    [Theory]
    [InlineData(3, 7, "2:30")]
    [InlineData(10, 31, "1:30")]
    public void InvalidAndAmbiguousWallTimesAreRejectedLikeAiReminders(int month, int day, string clock)
    {
        var now = new DateTimeOffset(2026, month, day, 12, 0, 0, Zone.GetUtcOffset(new DateTime(2026, month, day)));
        Assert.NotNull(PaletteTimers.Parse("remind tomorrow " + clock + " call", now, CultureInfo.InvariantCulture, Zone).Error);
    }
}
