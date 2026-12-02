using System.Globalization;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public class PaletteTimerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(2));
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo EnGb = CultureInfo.GetCultureInfo("en-GB");
    private static readonly TimeZoneInfo TestZone = TimeZoneInfo.CreateCustomTimeZone("TimerTests", TimeSpan.FromHours(2), "TimerTests", "TimerTests");

    [Theory]
    [InlineData("timer 10m", 600, "")]
    [InlineData("timer 1h 30m tea", 5_400, "tea")]
    [InlineData("timer 90s", 90, "")]
    [InlineData("timer 25 min break", 1_500, "break")]
    [InlineData("timer 1h30m", 5_400, "")]
    [InlineData("timer 1 hour 30 minutes", 5_400, "")]
    [InlineData("TIMER 2 h tea", 7_200, "tea")]
    public void Parses_valid_timers(string text, int seconds, string label)
    {
        var parsed = PaletteTimers.Parse(text, Now, EnUs);
        Assert.Equal(PaletteTimerQueryKind.Timer, parsed.Kind);
        Assert.Null(parsed.Error);
        Assert.Equal(seconds, (int)parsed.Duration.TotalSeconds);
        Assert.Equal(label, parsed.Text);
        Assert.Equal(Now.AddSeconds(seconds), parsed.DueLocal);
    }

    [Theory]
    [InlineData("timer 0s", "Keep the timer between 1 second and 24 hours.")]
    [InlineData("timer 25h", "Keep the timer between 1 second and 24 hours.")]
    [InlineData("timer 10", "Add a unit after the number, e.g. 10m.")]
    [InlineData("timer 10x", "Use seconds (s), minutes (min), hours (h) or days (d).")]
    public void Rejects_bad_timers(string text, string error)
    {
        var parsed = PaletteTimers.Parse(text, Now, EnUs);
        Assert.Equal(PaletteTimerQueryKind.Timer, parsed.Kind);
        Assert.Equal(error, parsed.Error);
        Assert.Null(parsed.DueLocal);
    }

    [Fact]
    public void Rejects_a_timer_label_over_200_characters()
    {
        var parsed = PaletteTimers.Parse("timer 10m " + new string('a', 201), Now, EnUs);
        Assert.Equal("Keep the timer label to 200 characters or fewer.", parsed.Error);
    }

    [Theory]
    [InlineData("timer", PaletteTimerQueryKind.TimerHelp)]
    [InlineData("remind", PaletteTimerQueryKind.ReminderHelp)]
    [InlineData("timers", PaletteTimerQueryKind.TimerList)]
    [InlineData("reminders", PaletteTimerQueryKind.ReminderList)]
    [InlineData("time", PaletteTimerQueryKind.None)]
    [InlineData("reminder 17:00 x", PaletteTimerQueryKind.None)]
    public void Classifies_the_command_words(string text, PaletteTimerQueryKind kind)
    {
        Assert.Equal(kind, PaletteTimers.Parse(text, Now, EnUs).Kind);
    }

    [Fact]
    public void Parses_a_time_only_reminder_in_24_hour_culture()
    {
        var parsed = PaletteTimers.Parse("remind 17:00 call mom", Now, EnGb, TestZone);
        Assert.Equal(PaletteTimerQueryKind.Reminder, parsed.Kind);
        Assert.Null(parsed.Error);
        Assert.Equal("call mom", parsed.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 17, 0, 0, TimeSpan.FromHours(2)), parsed.DueLocal);
    }

    [Theory]
    [InlineData("remind 5pm stand up", 17, 0, "stand up")]
    [InlineData("remind 5 pm stand up", 17, 0, "stand up")]
    [InlineData("remind 5:30 pm tea", 17, 30, "tea")]
    [InlineData("remind 5.45pm tea", 17, 45, "tea")]
    public void Parses_12_hour_reminders(string text, int hour, int minute, string body)
    {
        var parsed = PaletteTimers.Parse(text, Now, EnUs, TestZone);
        Assert.Null(parsed.Error);
        Assert.Equal(body, parsed.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, hour, minute, 0, TimeSpan.FromHours(2)), parsed.DueLocal);
    }

    [Fact]
    public void Parses_tomorrow_at_a_time()
    {
        var parsed = PaletteTimers.Parse("remind tomorrow 9:00 send report", Now, EnGb, TestZone);
        Assert.Null(parsed.Error);
        Assert.Equal("send report", parsed.Text);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(2)), parsed.DueLocal);
    }

    [Fact]
    public void Parses_a_relative_reminder()
    {
        var parsed = PaletteTimers.Parse("remind in 20m stretch", Now, EnUs, TestZone);
        Assert.Null(parsed.Error);
        Assert.Equal("stretch", parsed.Text);
        Assert.Equal(Now.AddMinutes(20), parsed.DueLocal);
    }

    [Theory]
    [InlineData("remind 09:00 early", "That time has already passed today. Use tomorrow or a later time.")]
    [InlineData("remind 17:00", "Add what to remind you about.")]
    [InlineData("remind in 20m", "Add what to remind you about.")]
    [InlineData("remind in 31d late", "Keep reminders within 30 days.")]
    [InlineData("remind tomorrow 9:00", "Add what to remind you about.")]
    [InlineData("remind later today", "Add a time, e.g. 17:00 or 5pm, and what to remind you about.")]
    public void Rejects_bad_reminders(string text, string error)
    {
        var parsed = PaletteTimers.Parse(text, Now, EnUs, TestZone);
        Assert.Equal(PaletteTimerQueryKind.Reminder, parsed.Kind);
        Assert.Equal(error, parsed.Error);
    }

    [Fact]
    public void Rejects_reminder_text_over_200_characters()
    {
        var parsed = PaletteTimers.Parse("remind 17:00 " + new string('b', 201), Now, EnUs, TestZone);
        Assert.Equal("Keep the reminder to 200 characters or fewer.", parsed.Error);
    }

    [Fact]
    public void Formats_durations_and_time_left()
    {
        Assert.Equal("10 min", PaletteTimers.DurationText(TimeSpan.FromMinutes(10)));
        Assert.Equal("1 h 30 min", PaletteTimers.DurationText(TimeSpan.FromMinutes(90)));
        Assert.Equal("1 min 30 s", PaletteTimers.DurationText(TimeSpan.FromSeconds(90)));
        Assert.Equal("24 h", PaletteTimers.DurationText(TimeSpan.FromHours(24)));
        Assert.Equal("7 min left", PaletteTimers.TimeLeftText(TimeSpan.FromMinutes(7)));
        Assert.Equal("1 h 5 min left", PaletteTimers.TimeLeftText(TimeSpan.FromMinutes(65)));
        Assert.Equal("less than a minute left", PaletteTimers.TimeLeftText(TimeSpan.FromSeconds(30)));
        Assert.Equal("2 d left", PaletteTimers.TimeLeftText(TimeSpan.FromDays(2)));
        Assert.Equal("in 20 min", PaletteTimers.RemainingText(Now.AddMinutes(20), Now));
    }

    [Fact]
    public void Remind_phrase_uses_today_tomorrow_and_a_short_date()
    {
        Assert.Equal("at 17:00", PaletteTimers.RemindPhrase(new DateTimeOffset(2026, 12, 1, 17, 0, 0, Now.Offset), Now));
        Assert.Equal("tomorrow at 09:00", PaletteTimers.RemindPhrase(new DateTimeOffset(2026, 12, 2, 9, 0, 0, Now.Offset), Now));
        Assert.Equal("on 5 Dec at 09:00", PaletteTimers.RemindPhrase(new DateTimeOffset(2026, 12, 5, 9, 0, 0, Now.Offset), Now));
    }

    [Fact]
    public async Task Store_round_trips_items_and_caps_at_fifty()
    {
        string folder = Path.Combine(TestPaths.Root, "palette-timers", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "palette-timers.json");
        var items = Enumerable.Range(0, 60).Select(index => new PaletteTimerItem(
            "id" + index, index % 2 == 0 ? PaletteTimerKind.Timer : PaletteTimerKind.Reminder, "item " + index,
            Now.AddMinutes(index + 1).ToUniversalTime(), Now, TimeSpan.FromMinutes(10).Ticks)).ToArray();
        var store = new PaletteTimerStore(path);
        await store.SaveAsync(items);

        var loaded = new PaletteTimerStore(path).Load();
        Assert.Equal(PaletteTimers.MaxActive, loaded.Count);
        Assert.Equal("id0", loaded[0].Id);
        Assert.Equal("item 49", loaded[^1].Label);
    }

    [Fact]
    public async Task Store_ignores_a_corrupt_file_and_invalid_entries()
    {
        string folder = Path.Combine(TestPaths.Root, "palette-timers", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "palette-timers.json");
        File.WriteAllText(path, "{ not json");
        Assert.Empty(new PaletteTimerStore(path).Load());

        File.WriteAllText(path, """
            [{"Id":"ok","Kind":"Timer","Label":"tea","DueUtc":"2026-12-01T12:00:00+00:00","CreatedUtc":"2026-12-01T11:00:00+00:00"},
             {"Id":"","Kind":"Timer","Label":"bad id","DueUtc":"2026-12-01T12:00:00+00:00","CreatedUtc":"2026-12-01T11:00:00+00:00"},
             {"Id":"kind","Kind":"Nope","Label":"bad kind","DueUtc":"2026-12-01T12:00:00+00:00","CreatedUtc":"2026-12-01T11:00:00+00:00"}]
            """);
        var loaded = new PaletteTimerStore(path).Load();
        Assert.Single(loaded);
        Assert.Equal("ok", loaded[0].Id);
    }

    [Fact]
    public async Task Source_builds_start_and_reminder_rows_with_actions()
    {
        TimeSpan? started = null;
        string? startedLabel = null;
        DateTimeOffset? reminded = null;
        var source = Source([], (duration, _) => { started = duration; startedLabel = "tea"; return Task.CompletedTask; },
            (due, _) => { reminded = due; return Task.CompletedTask; });

        var timer = Assert.Single(source.Query("timer 10m tea"));
        Assert.Equal("Start timer · 10 min · tea", timer.Item.Title);
        Assert.Single(timer.Item.Actions);
        await timer.Item.Actions[0].Run();
        Assert.Equal(TimeSpan.FromMinutes(10), started);
        Assert.Equal("tea", startedLabel);

        var reminder = Assert.Single(source.Query("remind 17:00 call mom"));
        Assert.Equal("Remind me at 17:00 · call mom", reminder.Item.Title);
        await reminder.Item.Actions[0].Run();
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 17, 0, 0, Now.Offset), reminded);
    }

    [Fact]
    public async Task Source_lists_timers_with_cancel_restart_and_cancel_all()
    {
        string? cancelled = null, restarted = null, all = null;
        PaletteTimerItem tea = new("tea-id", PaletteTimerKind.Timer, "tea", Now.AddMinutes(7).ToUniversalTime(), Now, TimeSpan.FromMinutes(10).Ticks);
        PaletteTimerItem work = new("work-id", PaletteTimerKind.Timer, "", Now.AddMinutes(20).ToUniversalTime(), Now, TimeSpan.FromMinutes(10).Ticks);
        var source = Source([tea, work], cancel: id => { cancelled = id; return Task.CompletedTask; },
            restart: id => { restarted = id; return Task.CompletedTask; },
            cancelAll: () => { all = "yes"; return Task.CompletedTask; });

        var rows = source.Query("timers").ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal("tea · 7 min left", rows[0].Item.Title);
        Assert.Equal("Timer · 20 min left", rows[1].Item.Title);
        Assert.Equal("Cancel all timers", rows[2].Item.Title);
        Assert.Equal(2, rows[0].Item.Actions.Count);
        await rows[0].Item.Actions[0].Run();
        await rows[0].Item.Actions[1].Run();
        await rows[2].Item.Actions[0].Run();
        Assert.Equal("tea-id", cancelled);
        Assert.Equal("tea-id", restarted);
        Assert.Equal("yes", all);
    }

    [Fact]
    public void Source_omits_cancel_all_for_one_timer_and_lists_reminders()
    {
        PaletteTimerItem tea = new("tea-id", PaletteTimerKind.Timer, "tea", Now.AddMinutes(7).ToUniversalTime(), Now);
        PaletteTimerItem call = new("call-id", PaletteTimerKind.Reminder, "call mom", Now.AddMinutes(20).ToUniversalTime(), Now);
        var source = Source([tea, call]);

        Assert.Single(source.Query("timers"));
        var reminder = Assert.Single(source.Query("reminders"));
        Assert.Equal("call mom · 10:20", reminder.Item.Title);
        Assert.Single(reminder.Item.Actions);
        Assert.Empty(source.Query("something else"));
    }

    [Fact]
    public void Source_shows_help_empty_and_error_rows()
    {
        var source = Source([]);
        Assert.Equal("timer:help", Assert.Single(source.Query("timer")).Item.Id);
        Assert.Equal("reminder:help", Assert.Single(source.Query("remind")).Item.Id);
        Assert.Equal("timer:list-empty", Assert.Single(source.Query("timers")).Item.Id);
        Assert.Equal("reminder:list-empty", Assert.Single(source.Query("reminders")).Item.Id);
        var error = Assert.Single(source.Query("timer 0s"));
        Assert.Equal("Timer not understood", error.Item.Title);
        Assert.Empty(error.Item.Actions);
    }

    private static PaletteTimerCommandSource Source(IReadOnlyList<PaletteTimerItem> items,
        Func<TimeSpan, string?, Task>? start = null, Func<DateTimeOffset, string, Task>? remind = null,
        Func<string, Task>? cancel = null, Func<string, Task>? restart = null, Func<Task>? cancelAll = null) =>
        new(new(
            () => items,
            () => Now,
            start ?? ((_, _) => Task.CompletedTask),
            remind ?? ((_, _) => Task.CompletedTask),
            cancel ?? (_ => Task.CompletedTask),
            restart ?? (_ => Task.CompletedTask),
            cancelAll ?? (() => Task.CompletedTask),
            () => EnGb, () => TestZone));
}
