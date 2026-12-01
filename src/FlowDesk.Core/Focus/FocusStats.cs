using System.Globalization;

namespace FlowDesk.Core.Focus;

/// <summary>One local calendar day of focus history, aggregated when a session ends.</summary>
public sealed class FocusDayStat
{
    /// <summary>Local start date, yyyy-MM-dd.</summary>
    public string Date { get; set; } = "";
    public int Sessions { get; set; }
    public int PlannedMinutes { get; set; }
    public int FocusedMinutes { get; set; }
    public int EndedOnTimeSessions { get; set; }
    public int BlockedAttempts { get; set; }
}

/// <summary>The compact focus history stored in focus-stats.json.</summary>
public sealed class FocusStatsData
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public List<FocusDayStat> Days { get; set; } = [];
}

/// <summary>One bar of the seven-day row. Label is a short weekday; AutomationName is spoken.</summary>
public sealed record FocusBar(DateOnly Date, string Label, int Minutes, string AutomationName);

public sealed class FocusStatsSummary
{
    public required int TodayMinutes { get; init; }
    public required int WeekMinutes { get; init; }
    public required int StreakDays { get; init; }
    public required int BlockedToday { get; init; }
    public required bool HasSessions { get; init; }
    public required IReadOnlyList<FocusBar> Bars { get; init; }
}

/// <summary>Pure focus history rules: recording, the Monday-based week, streaks and the 400-day window.</summary>
public static class FocusStats
{
    public const int KeepDays = 400;
    private const string DateFormat = "yyyy-MM-dd";

    public static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(at.ToLocalTime().DateTime);

    public static FocusStatsData Record(FocusStatsData data, FocusSessionSummary session, DateOnly today)
    {
        data.Days ??= [];
        DateOnly day = DayOf(session.StartedAt);
        var stat = data.Days.FirstOrDefault(d => Parse(d.Date) == day);
        if (stat is null)
        {
            stat = new FocusDayStat { Date = day.ToString(DateFormat, CultureInfo.InvariantCulture) };
            data.Days.Add(stat);
        }
        stat.Sessions++;
        stat.PlannedMinutes += Math.Max(0, session.PlannedMinutes);
        stat.FocusedMinutes += Math.Max(0, session.FocusedMinutes);
        if (session.EndedOnTime) stat.EndedOnTimeSessions++;
        stat.BlockedAttempts += Math.Max(0, session.BlockedAttempts);
        return Trim(data, today);
    }

    /// <summary>Drops invalid or older-than-400-days days and keeps the list ordered oldest first.</summary>
    public static FocusStatsData Trim(FocusStatsData data, DateOnly today)
    {
        data.Days ??= [];
        DateOnly oldest = today.AddDays(-(KeepDays - 1));
        var kept = new List<FocusDayStat>();
        foreach (var day in data.Days)
        {
            if (day is null) continue;
            DateOnly? date = Parse(day.Date);
            if (date is null || date < oldest) continue;
            kept.Add(day);
        }
        kept.Sort((a, b) => Parse(a.Date)!.Value.CompareTo(Parse(b.Date)!.Value));
        data.Days = kept;
        return data;
    }

    public static FocusStatsData Copy(FocusStatsData data) => new()
    {
        Version = data.Version,
        Days = (data.Days ?? []).Select(d => new FocusDayStat
        {
            Date = d.Date,
            Sessions = d.Sessions,
            PlannedMinutes = d.PlannedMinutes,
            FocusedMinutes = d.FocusedMinutes,
            EndedOnTimeSessions = d.EndedOnTimeSessions,
            BlockedAttempts = d.BlockedAttempts,
        }).ToList(),
    };

    public static FocusStatsSummary Summarize(FocusStatsData data, DateOnly today)
    {
        var byDay = new Dictionary<DateOnly, FocusDayStat>();
        foreach (var day in data.Days ?? [])
        {
            if (day is null || Parse(day.Date) is not { } date) continue;
            if (!byDay.TryGetValue(date, out var existing)) { byDay[date] = day; continue; }
            existing.Sessions += day.Sessions;
            existing.PlannedMinutes += day.PlannedMinutes;
            existing.FocusedMinutes += day.FocusedMinutes;
            existing.EndedOnTimeSessions += day.EndedOnTimeSessions;
            existing.BlockedAttempts += day.BlockedAttempts;
        }

        int todayMinutes = byDay.TryGetValue(today, out var t) ? t.FocusedMinutes : 0;
        int blockedToday = byDay.TryGetValue(today, out var bt) ? bt.BlockedAttempts : 0;
        DateOnly monday = WeekStart(today);
        int weekMinutes = byDay.Where(kv => kv.Key >= monday && kv.Key <= today).Sum(kv => kv.Value.FocusedMinutes);
        int streak = Streak(byDay, today);
        bool hasSessions = byDay.Values.Any(d => d.Sessions > 0);

        var bars = new List<FocusBar>(7);
        for (int i = 0; i < 7; i++)
        {
            DateOnly date = monday.AddDays(i);
            int minutes = byDay.TryGetValue(date, out var day) ? day.FocusedMinutes : 0;
            string dayName = date.DayOfWeek.ToString();
            string spoken = minutes == 1 ? "1 minute" : $"{minutes} minutes";
            bars.Add(new FocusBar(date, date.ToString("ddd", CultureInfo.InvariantCulture), minutes,
                $"{dayName}, {spoken}"));
        }

        return new FocusStatsSummary
        {
            TodayMinutes = todayMinutes, WeekMinutes = weekMinutes, StreakDays = streak,
            BlockedToday = blockedToday, HasSessions = hasSessions, Bars = bars,
        };
    }

    public static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private static int Streak(Dictionary<DateOnly, FocusDayStat> byDay, DateOnly today)
    {
        bool Qualifies(DateOnly day) => byDay.TryGetValue(day, out var stat) && stat.EndedOnTimeSessions > 0;
        DateOnly cursor;
        if (Qualifies(today)) cursor = today;
        else if (Qualifies(today.AddDays(-1))) cursor = today.AddDays(-1);
        else return 0;

        int count = 0;
        while (Qualifies(cursor)) { count++; cursor = cursor.AddDays(-1); }
        return count;
    }

    private static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value ?? "", DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : null;
}
