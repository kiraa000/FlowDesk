using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Palette;

public enum PaletteTimerKind { Timer, Reminder }

/// <summary>One active timer or reminder. Times are UTC ticks so a restart keeps the same instant.</summary>
public sealed record PaletteTimerItem(
    string Id,
    PaletteTimerKind Kind,
    string Label,
    DateTimeOffset DueUtc,
    DateTimeOffset CreatedUtc,
    long DurationTicks = 0);

public enum PaletteTimerQueryKind { None, Timer, Reminder, TimerList, ReminderList, TimerHelp, ReminderHelp }

/// <summary>Typed result of a palette query. <see cref="DueLocal"/> carries the offset the user typed in.</summary>
public sealed record PaletteTimerParseResult(
    PaletteTimerQueryKind Kind,
    TimeSpan Duration = default,
    DateTimeOffset? DueLocal = null,
    string Text = "",
    string? Error = null);

/// <summary>
/// Parses the palette timer/reminder grammar and provides the small formatting rules the rows use.
/// Pure: the caller supplies "now", so results never depend on the machine clock or a UI thread.
/// </summary>
public static partial class PaletteTimers
{
    public const int MaxActive = 50, MaxLabelLength = 200, MaxInputLength = 1_000;
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxTimerDuration = TimeSpan.FromHours(24);
    public static readonly TimeSpan MaxReminderLead = TimeSpan.FromDays(30);

    private const string TimerArgument = "timer", ReminderArgument = "remind";

    public static PaletteTimerParseResult Parse(string? text, DateTimeOffset now, CultureInfo? culture = null, TimeZoneInfo? zone = null)
    {
        string input = (text ?? "").Trim();
        if (input.Length == 0) return new(PaletteTimerQueryKind.None);
        if (input.Equals("timers", StringComparison.OrdinalIgnoreCase)) return new(PaletteTimerQueryKind.TimerList);
        if (input.Equals("reminders", StringComparison.OrdinalIgnoreCase)) return new(PaletteTimerQueryKind.ReminderList);
        if (TryArgument(input, TimerArgument, out string timerText)) return ParseTimer(timerText, now);
        if (TryArgument(input, ReminderArgument, out string reminderText))
            return ParseReminder(reminderText, TimeZoneInfo.ConvertTime(now, zone ?? TimeZoneInfo.Local), culture ?? CultureInfo.CurrentCulture, zone ?? TimeZoneInfo.Local);
        return new(PaletteTimerQueryKind.None);
    }

    /// <summary>Word-bounded argument after a command word; null when the prefix is not this command.</summary>
    private static bool TryArgument(string text, string command, out string argument)
    {
        argument = "";
        if (!text.StartsWith(command, StringComparison.OrdinalIgnoreCase)) return false;
        if (text.Length == command.Length) return true;
        if (!char.IsWhiteSpace(text[command.Length])) return false;
        argument = text[(command.Length)..].Trim();
        return true;
    }

    private static PaletteTimerParseResult ParseTimer(string text, DateTimeOffset now)
    {
        if (text.Length == 0) return new(PaletteTimerQueryKind.TimerHelp);
        if (!TryParseDuration(text, out TimeSpan duration, out string rest, out string? error))
            return new(PaletteTimerQueryKind.Timer, Error: error);
        if (duration < MinDuration || duration > MaxTimerDuration)
            return new(PaletteTimerQueryKind.Timer, Error: "Keep the timer between 1 second and 24 hours.");
        string label = rest.Trim();
        if (label.Length > MaxLabelLength)
            return new(PaletteTimerQueryKind.Timer, Error: $"Keep the timer label to {MaxLabelLength} characters or fewer.");
        return new(PaletteTimerQueryKind.Timer, duration, now.Add(duration), label);
    }

    private static PaletteTimerParseResult ParseReminder(string text, DateTimeOffset now, CultureInfo culture, TimeZoneInfo zone)
    {
        if (text.Length == 0) return new(PaletteTimerQueryKind.ReminderHelp);
        if (TryArgument(text, "tomorrow", out string tomorrowText))
        {
            if (tomorrowText.Length == 0)
                return new(PaletteTimerQueryKind.Reminder, Error: "Add a time after tomorrow, e.g. tomorrow 9:00.");
            if (!TryParseClockPrefix(tomorrowText, culture, out TimeSpan time, out string rest))
                return new(PaletteTimerQueryKind.Reminder, Error: "Add a time after tomorrow, e.g. tomorrow 9:00.");
            if (!AiTimerActions.TryResolveLocalTime(now.Date.AddDays(1).Add(time), now, zone, out var due))
                return new(PaletteTimerQueryKind.Reminder, Error: "Choose a valid, unambiguous local time in the future.");
            return FinishReminder(due, rest, now);
        }
        if (TryArgument(text, "in", out string relativeText))
        {
            if (relativeText.Length == 0)
                return new(PaletteTimerQueryKind.Reminder, Error: "Add a delay after in, e.g. in 20m.");
            if (!TryParseDuration(relativeText, out TimeSpan delay, out string rest, out string? error))
                return new(PaletteTimerQueryKind.Reminder, Error: error);
            if (delay < MinDuration)
                return new(PaletteTimerQueryKind.Reminder, Error: "Keep the reminder at least 1 second away.");
            return FinishReminder(now.Add(delay), rest, now);
        }
        if (!TryParseClockPrefix(text, culture, out TimeSpan clock, out string reminderText))
            return new(PaletteTimerQueryKind.Reminder,
                Error: "Add a time, e.g. 17:00 or 5pm, and what to remind you about.");
        if (!AiTimerActions.TryResolveLocalTime(now.Date.Add(clock), now, zone, out var today))
            return new(PaletteTimerQueryKind.Reminder, Error: zone.IsInvalidTime(now.Date.Add(clock)) || zone.IsAmbiguousTime(now.Date.Add(clock))
                ? "Choose a valid, unambiguous local time in the future." : "That time has already passed today. Use tomorrow or a later time.");
        if (today <= now)
            return new(PaletteTimerQueryKind.Reminder,
                Error: "That time has already passed today. Use tomorrow or a later time.");
        return FinishReminder(today, reminderText, now);
    }

    private static PaletteTimerParseResult FinishReminder(DateTimeOffset due, string text, DateTimeOffset now)
    {
        if (due <= now)
            return new(PaletteTimerQueryKind.Reminder, Error: "Choose a time in the future.");
        if (due - now > MaxReminderLead)
            return new(PaletteTimerQueryKind.Reminder, Error: "Keep reminders within 30 days.");
        string body = CleanText(text);
        if (body.Length == 0)
            return new(PaletteTimerQueryKind.Reminder, Error: "Add what to remind you about.");
        if (body.Length > MaxLabelLength)
            return new(PaletteTimerQueryKind.Reminder, Error: $"Keep the reminder to {MaxLabelLength} characters or fewer.");
        return new(PaletteTimerQueryKind.Reminder, DueLocal: due, Text: body);
    }

    /// <summary>Reads one or more "10m", "1h 30m" components from the start and returns the rest as the label.</summary>
    public static bool TryParseDuration(string? text, out TimeSpan duration, out string rest, out string? error)
    {
        duration = TimeSpan.Zero;
        rest = "";
        error = null;
        string input = text ?? "";
        int index = 0;
        bool any = false;
        while (true)
        {
            while (index < input.Length && (char.IsWhiteSpace(input[index]) || input[index] == ',')) index++;
            int numberStart = index;
            while (index < input.Length && char.IsDigit(input[index])) index++;
            if (index == numberStart) break;
            string number = input[numberStart..index];
            if (!long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long amount))
            {
                error = "That length is too large.";
                return false;
            }
            while (index < input.Length && char.IsWhiteSpace(input[index])) index++;
            int unitStart = index;
            while (index < input.Length && char.IsLetter(input[index])) index++;
            if (index == unitStart)
            {
                error = "Add a unit after the number, e.g. 10m.";
                return false;
            }
            if (!TryUnit(input[unitStart..index], out TimeSpan one))
            {
                error = "Use seconds (s), minutes (min), hours (h) or days (d).";
                return false;
            }
            if (amount > (TimeSpan.MaxValue.Ticks - duration.Ticks) / one.Ticks)
            {
                error = "That length is too large.";
                return false;
            }
            duration += TimeSpan.FromTicks(amount * one.Ticks);
            any = true;
        }
        if (!any)
        {
            error = "Add a length, e.g. 10m.";
            return false;
        }
        rest = input[index..].Trim().TrimStart(',', ':', '-').Trim();
        return true;
    }

    private static bool TryUnit(string unit, out TimeSpan value)
    {
        switch (unit.ToLowerInvariant())
        {
            case "s" or "sec" or "secs" or "second" or "seconds": value = TimeSpan.FromSeconds(1); return true;
            case "m" or "min" or "mins" or "minute" or "minutes": value = TimeSpan.FromMinutes(1); return true;
            case "h" or "hr" or "hrs" or "hour" or "hours": value = TimeSpan.FromHours(1); return true;
            case "d" or "day" or "days": value = TimeSpan.FromDays(1); return true;
            default: value = default; return false;
        }
    }

    /// <summary>Reads one clock value at the start ("17:00", "5pm", "5 pm") and returns the rest.</summary>
    private static bool TryParseClockPrefix(string text, CultureInfo culture, out TimeSpan time, out string rest)
    {
        time = default;
        rest = text;
        int firstEnd = 0;
        while (firstEnd < text.Length && !char.IsWhiteSpace(text[firstEnd])) firstEnd++;
        int secondStart = firstEnd;
        while (secondStart < text.Length && char.IsWhiteSpace(text[secondStart])) secondStart++;
        int secondEnd = secondStart;
        while (secondEnd < text.Length && !char.IsWhiteSpace(text[secondEnd])) secondEnd++;
        // "5:30 pm" needs both words; "17:00 call mom" must keep "call" as text.
        if (secondEnd > secondStart && TryParseClock(text[..secondEnd], culture, out time))
        {
            rest = text[secondEnd..].Trim().TrimStart(',', ':', '-').Trim();
            return true;
        }
        if (firstEnd > 0 && TryParseClock(text[..firstEnd], culture, out time))
        {
            rest = text[firstEnd..].Trim().TrimStart(',', ':', '-').Trim();
            return true;
        }
        time = default;
        rest = text;
        return false;
    }

    private static bool TryParseClock(string candidate, CultureInfo culture, out TimeSpan time)
    {
        time = default;
        string[] patterns = ["H:mm", "HH:mm", "H.mm", "HH.mm", "h:mm tt", "hh:mm tt", "h.mm tt", "h:mmtt", "hhtt", "htt", "h tt", "h:mm t", "h:mmt"];
        bool looksLikeClock = candidate.Contains(':') ||
            candidate.Contains("am", StringComparison.OrdinalIgnoreCase) ||
            candidate.Contains("pm", StringComparison.OrdinalIgnoreCase);
        foreach (CultureInfo candidateCulture in new[] { culture, CultureInfo.InvariantCulture })
        {
            if (DateTime.TryParseExact(candidate, patterns, candidateCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime exact))
            {
                time = exact.TimeOfDay;
                return true;
            }
            if (looksLikeClock && DateTime.TryParse(candidate, candidateCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime loose))
            {
                time = loose.TimeOfDay;
                return true;
            }
        }
        // Culture-independent fallback for the common 24 h and am/pm spellings.
        Match match = ClockPattern().Match(candidate);
        if (!match.Success) return false;
        // A bare number is a label ("remind 5 call mom"), never a clock value.
        if (!match.Groups["sep"].Success && !match.Groups["suffix"].Success) return false;
        int hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
        int minute = match.Groups["minute"].Success ? int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture) : 0;
        bool hasSuffix = match.Groups["suffix"].Success;
        bool pm = match.Groups["suffix"].Value.Equals("pm", StringComparison.OrdinalIgnoreCase);
        if (hasSuffix)
        {
            if (hour is < 1 or > 12) return false;
            hour = hour % 12 + (pm ? 12 : 0);
        }
        else if (hour > 23) return false;
        if (minute > 59) return false;
        time = new TimeSpan(hour, minute, 0);
        return true;
    }

    [GeneratedRegex(@"^(?<hour>\d{1,2})(?:(?<sep>[:.])(?<minute>\d{2}))?(?:\s*(?<suffix>am|pm))?$", RegexOptions.IgnoreCase)]
    private static partial Regex ClockPattern();

    private static string CleanText(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string DurationText(TimeSpan duration)
    {
        long seconds = Math.Max(0, (long)Math.Round(duration.TotalSeconds));
        if (seconds < 60) return seconds.ToString(CultureInfo.InvariantCulture) + " s";
        long minutes = seconds / 60;
        long rest = seconds % 60;
        if (minutes < 60)
            return rest == 0 ? minutes.ToString(CultureInfo.InvariantCulture) + " min"
                : minutes.ToString(CultureInfo.InvariantCulture) + " min " + rest.ToString(CultureInfo.InvariantCulture) + " s";
        long hours = minutes / 60;
        long remainder = minutes % 60;
        return remainder == 0 ? hours.ToString(CultureInfo.InvariantCulture) + " h"
            : hours.ToString(CultureInfo.InvariantCulture) + " h " + remainder.ToString(CultureInfo.InvariantCulture) + " min";
    }

    public static string TimeLeftText(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero) return "0 min left";
        if (remaining < TimeSpan.FromMinutes(1)) return "less than a minute left";
        long minutes = (long)Math.Ceiling(remaining.TotalMinutes);
        if (minutes < 1) return "less than a minute left";
        if (minutes < 60) return minutes.ToString(CultureInfo.InvariantCulture) + " min left";
        long hours = minutes / 60;
        long rest = minutes % 60;
        if (hours < 24) return rest == 0 ? hours.ToString(CultureInfo.InvariantCulture) + " h left"
            : hours.ToString(CultureInfo.InvariantCulture) + " h " + rest.ToString(CultureInfo.InvariantCulture) + " min left";
        long days = (long)Math.Ceiling(remaining.TotalDays);
        return days.ToString(CultureInfo.InvariantCulture) + " d left";
    }

    public static string RemainingText(DateTimeOffset due, DateTimeOffset now)
    {
        TimeSpan remaining = due - now;
        if (remaining <= TimeSpan.Zero) return "due now";
        long minutes = (long)Math.Ceiling(remaining.TotalMinutes);
        if (minutes < 1) return "in less than a minute";
        if (minutes < 60) return "in " + minutes.ToString(CultureInfo.InvariantCulture) + " min";
        long hours = minutes / 60;
        long rest = minutes % 60;
        if (hours < 24) return rest == 0 ? "in " + hours.ToString(CultureInfo.InvariantCulture) + " h"
            : "in " + hours.ToString(CultureInfo.InvariantCulture) + " h " + rest.ToString(CultureInfo.InvariantCulture) + " min";
        return "in " + ((long)Math.Ceiling(remaining.TotalDays)).ToString(CultureInfo.InvariantCulture) + " d";
    }

    public static string ClockText(DateTimeOffset value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Phrase after "Remind me": "at 17:00", "tomorrow at 09:00" or "on 5 Dec at 09:00".</summary>
    public static string RemindPhrase(DateTimeOffset due, DateTimeOffset now)
    {
        if (due.Date == now.Date) return "at " + ClockText(due);
        if (due.Date == now.Date.AddDays(1)) return "tomorrow at " + ClockText(due);
        return "on " + due.ToString("d MMM", CultureInfo.InvariantCulture) + " at " + ClockText(due);
    }

    /// <summary>Short date for list rows: "17:00", "tomorrow 09:00" or "5 Dec 09:00".</summary>
    public static string CompactDueText(DateTimeOffset due, DateTimeOffset now)
    {
        if (due.Date == now.Date) return ClockText(due);
        if (due.Date == now.Date.AddDays(1)) return "tomorrow " + ClockText(due);
        return due.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// JSON file beside the other palette data. A corrupt file loads as empty and is left untouched until the
/// next real change, matching the palette usage store's tolerance.
/// </summary>
public sealed class PaletteTimerStore(string path, int capacity = PaletteTimers.MaxActive)
{
    private readonly SemaphoreSlim writer = new(1, 1);

    public IReadOnlyList<PaletteTimerItem> Load()
    {
        try
        {
            if (!File.Exists(path)) return [];
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<PaletteTimerItem>(Math.Min(document.RootElement.GetArrayLength(), Math.Max(1, capacity)));
            foreach (var element in document.RootElement.EnumerateArray())
            {
                PaletteTimerItem? item;
                try { item = element.Deserialize<PaletteTimerItem>(JsonStore.Options); }
                catch (JsonException) { continue; } // one bad row never hides the rest
                if (item is null || !IsValid(item) || !seen.Add(item.Id)) continue;
                result.Add(item);
                if (result.Count >= Math.Max(1, capacity)) break;
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return [];
        }
    }

    public async Task SaveAsync(IReadOnlyList<PaletteTimerItem> items)
    {
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            string json = JsonSerializer.Serialize(items.ToArray(), JsonStore.Options);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json).ConfigureAwait(false);
            File.Move(tmp, path, true);
        }
        finally { writer.Release(); }
    }

    private static bool IsValid(PaletteTimerItem item) =>
        !string.IsNullOrWhiteSpace(item.Id) && item.Id.Length <= 64 && Enum.IsDefined(item.Kind) &&
        item.Label is not null && item.Label.Length <= PaletteTimers.MaxLabelLength &&
        item.DurationTicks >= 0 && item.DurationTicks <= TimeSpan.MaxValue.Ticks;
}
