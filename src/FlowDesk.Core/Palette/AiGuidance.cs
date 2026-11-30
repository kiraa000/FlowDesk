using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace FlowDesk.Core.Palette;

public sealed record AiGuide(string? Page, IReadOnlyList<string> Steps);

public static class AiGuidance
{
    public const int MaxSteps = 5;
    public const int MaxStepLength = 160;
    public static string Prompt => "Prefer set_setting whenever the fixed settings catalogue covers the request. " +
        "Otherwise guide the user, without changing the setting: {\"name\":\"guide\",\"page\":\"night-light\",\"steps\":[\"Turn Night light on.\",\"Choose a strength that feels comfortable.\"]}. " +
        "Guide opens only the selected page; the user makes the change. Up to 5 short plain-text steps, each at most 160 characters. " +
        "Never put links, commands, scripts or paths in steps. page must be one of these fixed ids, not a URI or executable: " +
        JsonSerializer.Serialize(SettingsPageCatalog.Targets.Select(p => new { p.Id, p.Title })) + ". " +
        "Use guide for unsupported night light, display scale/resolution, power, network, primary mouse button, privacy permissions, updates and default apps. " +
        "Refuse requests to perform destructive actions (delete, format, disable security). If explicitly asked how to do it themselves, you may point to a relevant page, but never perform it. ";

    public static AiActionDecision Parse(JsonElement item)
    {
        if (item.EnumerateObject().Any(p => p.Name is not ("name" or "page" or "steps")) ||
            !item.TryGetProperty("page", out var page) || page.ValueKind != JsonValueKind.String ||
            page.GetString() is not { Length: > 0 and <= 128 } pageId || pageId.Any(char.IsControl) ||
            !item.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() is < 1 or > MaxSteps)
            return Refused();
        var lines = new List<string>();
        foreach (var step in steps.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.String || step.GetString() is not { } text || !ValidStep(text)) return Refused();
            lines.Add(text);
        }
        // An unknown page is intentionally discarded. Text may still be shown, but cannot launch anything.
        var target = SettingsPageCatalog.Find(pageId);
        var guide = new AiGuide(target?.Id, lines.AsReadOnly());
        return new(new(AiSafeActionKind.Guide, "", Guide: guide),
            (target is null ? "I can't open that page" : "Open " + target.Title) + "\n   " + string.Join("\n   ", lines), null);
    }
    private static AiActionDecision Refused() => new(null, "Not allowed", "Guide needs a page id and 1–5 short text steps (160 characters each).");
    private static bool ValidStep(string text) => text.Length is > 0 and <= MaxStepLength && !string.IsNullOrWhiteSpace(text) &&
        !text.Any(c => char.IsControl(c) || c is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069');
    public static bool IsValid(AiGuide guide) => guide.Steps is { Count: > 0 and <= MaxSteps } && guide.Steps.All(s => s is not null && ValidStep(s)) &&
        (guide.Page is null || SettingsPageCatalog.Find(guide.Page) is not null);

    /// <summary>Only code-owned targets produce launch information. Display text never reaches ProcessStartInfo.</summary>
    public static ProcessStartInfo? LaunchInfo(string? page, string systemDirectory)
    {
        if (SettingsPageCatalog.Find(page) is not { } target) return null;
        if (target.Uri is { } uri) return new(uri) { UseShellExecute = true };
        var start = new ProcessStartInfo(Path.Combine(systemDirectory, "control.exe")) { UseShellExecute = false };
        start.ArgumentList.Add(Path.Combine(systemDirectory, target.Applet!));
        return start;
    }
    public static bool Open(AiGuide guide, string systemDirectory, Func<ProcessStartInfo, bool> launch)
    {
        if (!IsValid(guide)) return false;
        var start = LaunchInfo(guide.Page, systemDirectory);
        // Unknown id is a successful display-only guide, not a launch failure or arbitrary fallback.
        return start is null || launch(start);
    }
    public static string Display(IReadOnlyList<AiActionOutcome> outcomes)
    {
        var body = new StringBuilder();
        foreach (var outcome in outcomes)
        {
            if (outcome.Status == AiActionStatus.Skipped || outcome.Decision.Action?.Guide is not { } guide || !IsValid(guide)) continue;
            if (body.Length > 0) body.Append("\n\n");
            var target = SettingsPageCatalog.Find(guide.Page);
            body.Append(target is null || outcome.Status == AiActionStatus.Failed ? "I can't open that page" : target.Title).Append('\n');
            for (int i = 0; i < guide.Steps.Count; i++) body.Append(i + 1).Append(". ").Append(guide.Steps[i]).Append('\n');
        }
        return body.ToString().TrimEnd();
    }
}
