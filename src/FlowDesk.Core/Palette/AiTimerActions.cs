using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FlowDesk.Core.Palette;

public sealed record AiTimedAction(int? Seconds = null, DateTimeOffset? At = null, string? Text = null);

/// <summary>Closed timer schemas. Local wall times are resolved once; execution rechecks the captured instant.</summary>
public static class AiTimerActions
{
    public const string Prompt = "set_timer {minutes:integer 1..1440 OR seconds:integer 1..86400, label:optional string up to 200 characters}; " +
        "set_reminder {at:local yyyy-MM-ddTHH:mm, text:required string up to 200 characters}, future only, at most 30 days away. " +
        "Use exactly one timer duration field. Never reinterpret a past reminder as tomorrow. ";
    public static bool Handles(string? name) => name is "set_timer" or "set_reminder";
    public static bool Handles(AiSafeActionKind kind) => kind is AiSafeActionKind.SetTimer or AiSafeActionKind.SetReminder;
    internal static JsonArray ToolSchemas(bool anthropic)
    {
        var functions = JsonNode.Parse("""
            [{"name":"set_timer","parameters":{"type":"object","properties":{"minutes":{"type":"integer","minimum":1,"maximum":1440},"seconds":{"type":"integer","minimum":1,"maximum":86400},"label":{"type":"string","maxLength":200}},"oneOf":[{"required":["minutes"]},{"required":["seconds"]}],"additionalProperties":false}},
             {"name":"set_reminder","parameters":{"type":"object","properties":{"at":{"type":"string","pattern":"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}$"},"text":{"type":"string","minLength":1,"maxLength":200}},"required":["at","text"],"additionalProperties":false}}]
            """)!.AsArray();
        var result = new JsonArray();
        foreach (var node in functions)
        {
            var function = node!.DeepClone().AsObject();
            if (anthropic)
            {
                var schema = function["parameters"]!.DeepClone(); function.Remove("parameters"); function["input_schema"] = schema;
                result.Add(function);
            }
            else result.Add(new JsonObject { ["type"] = "function", ["function"] = function });
        }
        return result;
    }
    public static AiActionDecision Parse(string name, JsonElement args, DateTimeOffset now, bool named, TimeZoneInfo? zone = null)
    {
        if (!Handles(name) || args.ValueKind != JsonValueKind.Object) return Refused();
        string[] keys = name == "set_timer" ? ["minutes", "seconds", "label"] : ["at", "text"];
        var properties = args.EnumerateObject().ToArray();
        if (properties.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != properties.Length ||
            properties.Any(p => !(named && p.Name == "name") && !keys.Contains(p.Name))) return Refused();
        AiTimedAction timed;
        AiSafeActionKind kind;
        if (name == "set_timer")
        {
            bool minutes = args.TryGetProperty("minutes", out var min), seconds = args.TryGetProperty("seconds", out var sec);
            var duration = minutes ? min : sec;
            if (minutes == seconds || duration.ValueKind != JsonValueKind.Number || !duration.TryGetInt32(out int n) ||
                n < 1 || n > (minutes ? 1440 : 86400)) return Refused();
            string? label = null;
            if (args.TryGetProperty("label", out var value))
            {
                if (value.ValueKind != JsonValueKind.String) return Refused();
                label = value.GetString();
            }
            timed = new(minutes ? n * 60 : n, Text: label);
            kind = AiSafeActionKind.SetTimer;
        }
        else
        {
            if (!args.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.String ||
                !args.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String ||
                !TryLocalTime(at.GetString(), now, zone ?? TimeZoneInfo.Local, out var due)) return Refused();
            timed = new(At: due, Text: text.GetString());
            kind = AiSafeActionKind.SetReminder;
        }
        var action = new AiSafeAction(kind, "", Timer: timed);
        if (!IsValid(action, now)) return Refused();
        string display = kind == AiSafeActionKind.SetTimer
            ? "Timer · " + PaletteTimers.DurationText(TimeSpan.FromSeconds(timed.Seconds!.Value)) + (string.IsNullOrEmpty(timed.Text) ? "" : " · " + timed.Text)
            : "Reminder · " + timed.At!.Value.ToString("ddd HH:mm", CultureInfo.CurrentCulture) + " · " + timed.Text +
                " (" + timed.At.Value.ToString("d MMM", CultureInfo.CurrentCulture) + ")";
        return new(action, display, null);
    }
    public static bool TryLocalTime(string? text, DateTimeOffset now, TimeZoneInfo zone, out DateTimeOffset due)
    {
        due = default;
        if (!DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        return TryResolveLocalTime(parsed, now, zone, out due);
    }
    public static bool TryResolveLocalTime(DateTime parsed, DateTimeOffset now, TimeZoneInfo zone, out DateTimeOffset due)
    {
        due = default;
        var local = DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified);
        // A wall-clock-only schema cannot disambiguate a repeated DST hour. Refuse rather than guess.
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) return false;
        try { due = new DateTimeOffset(local, zone.GetUtcOffset(local)); }
        catch (ArgumentException) { return false; }
        return Future(due, now);
    }
    public static bool IsValid(AiSafeAction action, DateTimeOffset now)
    {
        if (!Handles(action.Kind) || action.Value != "" || action.Mode is not null || action.Setting is not null || action.Guide is not null ||
            action.App is not null || action.Position is not null || action.Monitor is not null || action.BlockedApps is not null || action.Timer is not { } timed) return false;
        return action.Kind == AiSafeActionKind.SetTimer
            ? timed.Seconds is >= 1 and <= 86400 && timed.At is null && ValidText(timed.Text, false)
            : timed.Seconds is null && timed.At is { } due && due.Second == 0 && due.Ticks % TimeSpan.TicksPerMinute == 0 && Future(due, now) && ValidText(timed.Text, true);
    }
    private static bool Future(DateTimeOffset due, DateTimeOffset now) => due > now && due - now <= PaletteTimers.MaxReminderLead;
    private static bool ValidText(string? text, bool required) => text is null ? !required :
        text.Length <= 200 && (!required || text.Length > 0) && text == text.Trim() && !text.Any(char.IsControl);
    public static bool Execute(AiSafeAction action, Func<TimeSpan, string?, bool> start, Func<DateTimeOffset, string, bool> remind, DateTimeOffset? now = null)
    {
        if (!IsValid(action, now ?? DateTimeOffset.Now)) throw new AiTimerActionException(action.Kind);
        var timed = action.Timer!;
        bool result = action.Kind == AiSafeActionKind.SetTimer ? start(TimeSpan.FromSeconds(timed.Seconds!.Value), timed.Text) : remind(timed.At!.Value, timed.Text!);
        if (!result) throw new AiTimerActionException(action.Kind);
        return true;
    }
    private static AiActionDecision Refused() => new(null, "Not allowed", "Invalid timer or reminder time, duration or text — skipped");
}

/// <summary>Only fixed, code-owned failure text can reach the per-step result.</summary>
public sealed class AiTimerActionException(AiSafeActionKind kind) : Exception(kind == AiSafeActionKind.SetReminder
    ? "Failed: the reminder time passed, or the timer list is full or unavailable."
    : "Failed: the timer list is full or unavailable.");
