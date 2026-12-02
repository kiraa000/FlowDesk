using System.Globalization;

namespace FlowDesk.Core.Palette;

/// <summary>
/// Everything the palette needs from the App-side timer service. Querying only reads a snapshot; starting,
/// cancelling and restarting happen when the row's named action runs.
/// </summary>
public sealed record PaletteTimerCallbacks(
    Func<IReadOnlyList<PaletteTimerItem>> Snapshot,
    Func<DateTimeOffset> Now,
    Func<TimeSpan, string?, Task> Start,
    Func<DateTimeOffset, string, Task> Remind,
    Func<string, Task> Cancel,
    Func<string, Task> Restart,
    Func<Task> CancelAllTimers,
    Func<CultureInfo>? Culture = null,
    Func<TimeZoneInfo>? TimeZone = null);

/// <summary>
/// Palette rows for "timer …", "remind …", "timers" and "reminders". A bad request becomes one inert
/// error row instead of a guess; no action runs while typing or highlighting.
/// </summary>
public sealed class PaletteTimerCommandSource(PaletteTimerCallbacks callbacks) : ICommandSource
{
    private const double Score = 30_000;
    private const double ListScore = 28_000;
    private const string TimerGlyph = "\uE916", ReminderGlyph = "\uE787", CancelGlyph = "\uE711",
        RestartGlyph = "\uE72C", ErrorGlyph = "\uE783";

    public string Name => "Timers and reminders";

    public IEnumerable<CommandMatch> Query(string query)
    {
        string trimmed = (query ?? "").Trim();
        if (trimmed.Length == 0) yield break;
        DateTimeOffset now = callbacks.Now();
        CultureInfo culture = callbacks.Culture?.Invoke() ?? CultureInfo.CurrentCulture;
        var parsed = PaletteTimers.Parse(trimmed, now, culture, callbacks.TimeZone?.Invoke());
        switch (parsed.Kind)
        {
            case PaletteTimerQueryKind.Timer:
                if (parsed.Error is { } timerError) { yield return ErrorRow("timer:error", "Timer not understood", timerError); yield break; }
                yield return NewTimerRow(parsed, now);
                yield break;
            case PaletteTimerQueryKind.Reminder:
                if (parsed.Error is { } reminderError) { yield return ErrorRow("reminder:error", "Reminder not understood", reminderError); yield break; }
                yield return NewReminderRow(parsed, now);
                yield break;
            case PaletteTimerQueryKind.TimerHelp: yield return HelpRow("timer:help", "Start a timer",
                "Type a length and a label, e.g. timer 10m tea", TimerGlyph); yield break;
            case PaletteTimerQueryKind.ReminderHelp: yield return HelpRow("reminder:help", "Add a reminder",
                "Type a time and what to remember, e.g. remind 17:00 call mom", ReminderGlyph); yield break;
            case PaletteTimerQueryKind.TimerList:
                foreach (var row in TimerList(now)) yield return row;
                yield break;
            case PaletteTimerQueryKind.ReminderList:
                foreach (var row in ReminderList(now)) yield return row;
                yield break;
        }
    }

    private CommandMatch NewTimerRow(PaletteTimerParseResult parsed, DateTimeOffset now)
    {
        string title = "Start timer · " + PaletteTimers.DurationText(parsed.Duration);
        if (parsed.Text.Length > 0) title += " · " + parsed.Text;
        string subtitle = "Timer · Ends at " + PaletteTimers.ClockText(now.Add(parsed.Duration));
        var item = new CommandItem("timer:new", title, subtitle, CommandKind.Action, TimerGlyph,
            () => callbacks.Start(parsed.Duration, parsed.Text.Length == 0 ? null : parsed.Text),
            Synonyms: "timer countdown stopwatch", ActionHint: "Start", RecordUsage: false);
        return new(item, Score, []);
    }

    private CommandMatch NewReminderRow(PaletteTimerParseResult parsed, DateTimeOffset now)
    {
        DateTimeOffset due = parsed.DueLocal ?? now;
        string title = "Remind me " + PaletteTimers.RemindPhrase(due, now) + " · " + parsed.Text;
        string subtitle = "Reminder · " + PaletteTimers.RemainingText(due, now);
        var item = new CommandItem("reminder:new", title, subtitle, CommandKind.Action, ReminderGlyph,
            () => callbacks.Remind(due, parsed.Text),
            Synonyms: "reminder remind alarm", ActionHint: "Add reminder", RecordUsage: false);
        return new(item, Score, []);
    }

    private IEnumerable<CommandMatch> TimerList(DateTimeOffset now)
    {
        var timers = SafeSnapshot().Where(item => item.Kind == PaletteTimerKind.Timer)
            .OrderBy(item => item.DueUtc).ToArray();
        if (timers.Length == 0)
        {
            yield return HelpRow("timer:list-empty", "No timers running",
                "Type timer 10m tea to start one", TimerGlyph, ListScore);
            yield break;
        }
        for (int index = 0; index < timers.Length; index++)
            yield return TimerListRow(timers[index], now, ListScore - index);
        if (timers.Length >= 2)
        {
            var item = new CommandItem("timer:cancel-all", "Cancel all timers",
                FlowDesk.Core.CountText.Format(timers.Length, "timer") + " running", CommandKind.Action, CancelGlyph,
                callbacks.CancelAllTimers, ActionHint: "Cancel all", KeepsPaletteOpen: true, RecordUsage: false);
            yield return new(item, ListScore - timers.Length - 1, []);
        }
    }

    private IEnumerable<CommandMatch> ReminderList(DateTimeOffset now)
    {
        var reminders = SafeSnapshot().Where(item => item.Kind == PaletteTimerKind.Reminder)
            .OrderBy(item => item.DueUtc).ToArray();
        if (reminders.Length == 0)
        {
            yield return HelpRow("reminder:list-empty", "No reminders",
                "Type remind 17:00 call mom to add one", ReminderGlyph, ListScore);
            yield break;
        }
        for (int index = 0; index < reminders.Length; index++)
            yield return ReminderListRow(reminders[index], now, ListScore - index);
    }

    private CommandMatch TimerListRow(PaletteTimerItem timer, DateTimeOffset now, double score)
    {
        DateTimeOffset due = timer.DueUtc.ToOffset(now.Offset);
        string label = string.IsNullOrWhiteSpace(timer.Label) ? "Timer" : timer.Label;
        string title = label + " · " + PaletteTimers.TimeLeftText(due - now);
        string subtitle = "Timer · Ends at " + PaletteTimers.ClockText(due);
        var actions = new List<PaletteAction>
        {
            new("Cancel", () => callbacks.Cancel(timer.Id), CancelGlyph, "Enter", KeepsPaletteOpen: true),
            new("Restart", () => callbacks.Restart(timer.Id), RestartGlyph, "Ctrl+Enter", KeepsPaletteOpen: true)
        };
        var item = new CommandItem("timer:item:" + timer.Id, title, subtitle, CommandKind.Action, TimerGlyph,
            actions[0].Run, ActionHint: "Cancel", RecordUsage: false, NamedActions: actions);
        return new(item, score, []);
    }

    private CommandMatch ReminderListRow(PaletteTimerItem reminder, DateTimeOffset now, double score)
    {
        DateTimeOffset due = reminder.DueUtc.ToOffset(now.Offset);
        string title = reminder.Label + " · " + PaletteTimers.CompactDueText(due, now);
        string subtitle = "Reminder · " + PaletteTimers.RemainingText(due, now);
        var action = new PaletteAction("Cancel", () => callbacks.Cancel(reminder.Id), CancelGlyph, "Enter",
            KeepsPaletteOpen: true);
        var item = new CommandItem("reminder:item:" + reminder.Id, title, subtitle, CommandKind.Action,
            ReminderGlyph, action.Run, ActionHint: "Cancel", RecordUsage: false, NamedActions: [action]);
        return new(item, score, []);
    }

    private static CommandMatch HelpRow(string id, string title, string subtitle, string glyph, double score = Score)
    {
        var item = new CommandItem(id, title, subtitle, CommandKind.Help, glyph, () => Task.CompletedTask,
            ActionHint: "Type an example", RecordUsage: false, NamedActions: []);
        return new(item, score, []);
    }

    private static CommandMatch ErrorRow(string id, string title, string subtitle)
    {
        var item = new CommandItem(id, title, subtitle, CommandKind.Action, ErrorGlyph, () => Task.CompletedTask,
            RecordUsage: false, NamedActions: []);
        return new(item, Score, []);
    }

    private IReadOnlyList<PaletteTimerItem> SafeSnapshot()
    {
        try { return callbacks.Snapshot() ?? []; }
        catch (Exception) { return []; }
    }
}
