using System.Text.Json;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Palette;

public static class AiFocusActions
{
    public const string Prompt = "start_focus may include blocked_apps: up to 10 unique exact app catalogue names, only for this session (replaces the saved blocked-app list, not the saved profile). ";
    public static AiActionDecision Parse(JsonElement args, AiActionCatalog catalog, bool named)
    {
        if (args.EnumerateObject().Any(p => p.Name is not ("value" or "mode" or "blocked_apps") && !(named && p.Name == "name"))) return Refused();
        var blocked = args.GetProperty("blocked_apps");
        if (blocked.ValueKind != JsonValueKind.Array || blocked.GetArrayLength() is < 1 or > 10 || blocked.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String)) return Refused();
        var names = blocked.EnumerateArray().Select(v => v.GetString()!).ToArray();
        string? value = args.TryGetProperty("value", out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
        string? mode = args.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        var decision = AiSafeActions.Validate("start_focus", value, mode, catalog);
        if (!decision.Allowed || !ValidNames(names, catalog)) return Refused();
        return decision with { Action = decision.Action! with { BlockedApps = names }, Display = decision.Display + " · Block for this session: " + string.Join(", ", names) };
    }
    public static bool ValidNames(IReadOnlyList<string> names, AiActionCatalog catalog) => names.Count is > 0 and <= 10 &&
        names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count && names.All(n => AiDesktopActions.ValidName(n) && catalog.Apps.Count(a => a == n) == 1);
    public static IReadOnlyList<FocusAppRule>? Resolve(IReadOnlyList<string> names, IReadOnlyList<CommandItem> apps)
    {
        var rules = new List<FocusAppRule>();
        foreach (string name in names)
        {
            var matches = apps.Where(a => a.Title == name).Take(2).ToArray();
            if (matches.Length != 1 || matches[0].FocusApp is not { } rule || (string.IsNullOrEmpty(rule.Aumid) && string.IsNullOrEmpty(rule.ExeName))) return null;
            rules.Add(new() { Name = name, ExeName = rule.ExeName, Aumid = rule.Aumid });
        }
        return rules;
    }
    public static FocusSettings SessionSettings(FocusSettings saved, int minutes, IReadOnlyList<FocusAppRule> blocked)
    {
        if (minutes is < 1 or > 240 || blocked.Count is < 1 or > 10) throw new ArgumentException("Invalid Focus session.");
        return new() { DurationMinutes = minutes, Strictness = FocusStrictness.Normal,
            Blocked = blocked.Select(r => new FocusAppRule { Name = r.Name, ExeName = r.ExeName, Aumid = r.Aumid }).ToList(),
            Allowed = [], BlockAllExceptAllowed = false, BlockedSites = [.. saved.BlockedSites], BreakAfterSession = saved.BreakAfterSession };
    }
    private static AiActionDecision Refused() => new(null, "Not allowed", "Invalid blocked apps for this Focus session — skipped");
}
