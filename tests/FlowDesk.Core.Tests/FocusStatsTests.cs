using FlowDesk.Core.Focus;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class FocusStatsTests
{
    private static readonly DateOnly Today = new(2026, 12, 1); // Tuesday

    private static FocusSessionSummary Session(DateOnly day, int focused, bool onTime = true, int planned = 25, int blocked = 0) =>
        new(new DateTimeOffset(DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(10, 0)), DateTimeKind.Local)),
            new DateTimeOffset(DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(10, 0)).AddMinutes(focused), DateTimeKind.Local)),
            planned, focused, onTime, blocked);

    [Fact]
    public void Sessions_on_the_same_day_are_aggregated()
    {
        var data = new FocusStatsData();
        FocusStats.Record(data, Session(Today, 25, blocked: 2), Today);
        FocusStats.Record(data, Session(Today, 50, onTime: false, planned: 50, blocked: 1), Today);

        var day = Assert.Single(data.Days);
        Assert.Equal("2026-12-01", day.Date);
        Assert.Equal(2, day.Sessions);
        Assert.Equal(75, day.PlannedMinutes);
        Assert.Equal(75, day.FocusedMinutes);
        Assert.Equal(1, day.EndedOnTimeSessions);
        Assert.Equal(3, day.BlockedAttempts);
    }

    [Fact]
    public void Summary_reports_today_this_week_and_blocked_today()
    {
        var data = new FocusStatsData();
        FocusStats.Record(data, Session(new DateOnly(2026, 11, 29), 40), Today); // Sunday, previous week
        FocusStats.Record(data, Session(new DateOnly(2026, 11, 30), 25), Today); // Monday this week
        FocusStats.Record(data, Session(Today, 50, blocked: 2), Today);

        var summary = FocusStats.Summarize(data, Today);

        Assert.Equal(50, summary.TodayMinutes);
        Assert.Equal(75, summary.WeekMinutes);
        Assert.Equal(2, summary.BlockedToday);
        Assert.True(summary.HasSessions);
        Assert.Equal(7, summary.Bars.Count);
        Assert.Equal("Mon", summary.Bars[0].Label);
        Assert.Equal(25, summary.Bars[0].Minutes);
        Assert.Equal("Tue", summary.Bars[1].Label);
        Assert.Equal("Tuesday, 50 minutes", summary.Bars[1].AutomationName);
        Assert.Equal("Sun", summary.Bars[6].Label);
    }

    [Theory]
    [InlineData(2026, 12, 1, 3)]   // today empty, yesterday and the two days before count
    [InlineData(2026, 12, 2, 3)]   // today empty, yesterday counts backwards
    public void Streak_counts_consecutive_on_time_days(int year, int month, int day, int expected)
    {
        var today = new DateOnly(year, month, day);
        var data = new FocusStatsData();
        foreach (int offset in new[] { 1, 2, 3 })
            FocusStats.Record(data, Session(today.AddDays(-offset), 25), today);

        Assert.Equal(expected, FocusStats.Summarize(data, today).StreakDays);

        FocusStats.Record(data, Session(today, 25), today);
        Assert.Equal(expected + 1, FocusStats.Summarize(data, today).StreakDays);
    }

    [Fact]
    public void Gap_day_ends_the_streak_and_early_sessions_do_not_count()
    {
        var data = new FocusStatsData();
        FocusStats.Record(data, Session(Today, 25), Today);
        FocusStats.Record(data, Session(Today.AddDays(-1), 25, onTime: false), Today);
        FocusStats.Record(data, Session(Today.AddDays(-2), 25), Today);
        FocusStats.Record(data, Session(Today.AddDays(-4), 25), Today);

        Assert.Equal(1, FocusStats.Summarize(data, Today).StreakDays);
    }

    [Fact]
    public void Streak_is_zero_when_today_and_yesterday_have_no_on_time_session()
    {
        var data = new FocusStatsData();
        FocusStats.Record(data, Session(Today.AddDays(-2), 25), Today);
        FocusStats.Record(data, Session(Today, 25, onTime: false), Today);

        Assert.Equal(0, FocusStats.Summarize(data, Today).StreakDays);
    }

    [Fact]
    public void Week_starts_on_monday()
    {
        Assert.Equal(new DateOnly(2026, 11, 30), FocusStats.WeekStart(Today));
        Assert.Equal(new DateOnly(2026, 12, 7), FocusStats.WeekStart(new DateOnly(2026, 12, 13)));
    }

    [Fact]
    public void A_session_crossing_midnight_belongs_to_its_start_day()
    {
        var start = new DateTimeOffset(new DateTime(2026, 12, 1, 23, 50, 0, DateTimeKind.Local));
        var end = new DateTimeOffset(new DateTime(2026, 12, 2, 0, 20, 0, DateTimeKind.Local));
        var data = new FocusStatsData();

        FocusStats.Record(data, new FocusSessionSummary(start, end, 25, 30, true, 0), Today);

        var day = Assert.Single(data.Days);
        Assert.Equal("2026-12-01", day.Date);
    }

    [Fact]
    public void Trim_keeps_400_days_and_drops_invalid_rows()
    {
        var data = new FocusStatsData
        {
            Days =
            [
                new FocusDayStat { Date = Today.AddDays(-399).ToString("yyyy-MM-dd") },
                new FocusDayStat { Date = Today.AddDays(-400).ToString("yyyy-MM-dd") },
                new FocusDayStat { Date = "not-a-date" },
                new FocusDayStat { Date = Today.ToString("yyyy-MM-dd") },
            ],
        };

        FocusStats.Trim(data, Today);

        Assert.Equal(2, data.Days.Count);
        Assert.DoesNotContain(data.Days, d => d.Date == Today.AddDays(-400).ToString("yyyy-MM-dd"));
        Assert.DoesNotContain(data.Days, d => d.Date == "not-a-date");
        Assert.Equal(Today.AddDays(-399).ToString("yyyy-MM-dd"), data.Days[0].Date);
    }

    [Fact]
    public async Task Store_starts_empty_after_a_corrupt_file_and_keeps_a_backup()
    {
        string folder = Path.Combine(TestPaths.Root, "task-064", "focus-stats-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new FocusStatsStore(folder);
            File.WriteAllText(store.FilePath, "{ not json");

            var loaded = store.Load(out var recoveredFrom);

            Assert.Empty(loaded.Days);
            Assert.NotNull(recoveredFrom);
            Assert.True(File.Exists(recoveredFrom));

            var data = new FocusStatsData();
            FocusStats.Record(data, Session(Today, 25), Today);
            await store.SaveAsync(data);
            var roundTrip = new FocusStatsStore(folder).Load(out var recovery);
            Assert.Null(recovery);
            Assert.Equal(25, Assert.Single(roundTrip.Days).FocusedMinutes);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Damaged_history_loads_the_good_backup_and_never_overwrites_it()
    {
        string folder = Path.Combine(TestPaths.Root, "tidy", "focus-stats-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var first = new FocusStatsStore(folder);
            var data = new FocusStatsData();
            FocusStats.Record(data, Session(Today, 25), Today);
            await first.SaveAsync(data);
            await first.SaveAsync(data); // the second save creates the .bak
            string good = File.ReadAllText(first.FilePath + ".bak");
            File.WriteAllText(first.FilePath, "{ not json");

            var store = new FocusStatsStore(folder);
            var loaded = store.Load(out var recoveredFrom);

            Assert.Equal(25, Assert.Single(loaded.Days).FocusedMinutes);
            Assert.Equal("{ not json", File.ReadAllText(recoveredFrom!));
            Assert.Equal(good, File.ReadAllText(store.FilePath + ".bak"));
            await store.SaveAsync(loaded);
            Assert.Equal(good, File.ReadAllText(store.FilePath + ".bak"));
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }
}
