using System.Text.Json;

namespace FlowDesk.Core.Palette;

/// <summary>Typed, closed schemas for actions targeting running apps, never window titles or paths.</summary>
public static class AiDesktopActions
{
    public const string Prompt = "snap_window {app,position:left|right|top|bottom|top_left|top_right|bottom_left|bottom_right|maximize|center}; " +
        "move_window_to_monitor {app,monitor:next or exact monitor name}; focus_window {app}; minimize_other_windows {app optional}; " +
        "window app must be an exact RunningApps name. If it has several windows use the most recent. " +
        "save_workspace {workspace_name:new name} saves open windows, never overwrites. ";
    public static readonly string[] Positions = ["left", "right", "top", "bottom", "top_left", "top_right", "bottom_left", "bottom_right", "maximize", "center"];
    public static bool Handles(string? name) => name is "snap_window" or "move_window_to_monitor" or "focus_window" or "minimize_other_windows" or "save_workspace";
    public static bool Handles(AiSafeActionKind kind) => kind is AiSafeActionKind.SnapWindow or AiSafeActionKind.MoveWindowToMonitor or AiSafeActionKind.FocusWindow or AiSafeActionKind.MinimizeOtherWindows or AiSafeActionKind.SaveWorkspace;
    public static AiActionDecision Parse(string name, JsonElement args, AiActionCatalog catalog, bool named)
    {
        string[] keys = name switch
        {
            "snap_window" => ["app", "position"], "move_window_to_monitor" => ["app", "monitor"],
            "save_workspace" => named ? ["workspace_name"] : ["name"], _ => ["app"]
        };
        bool Ignored(JsonProperty p) => p.Name == "value" && p.Value.ValueKind == JsonValueKind.Null;
        if (args.EnumerateObject().Any(p => !Ignored(p) && !(named && p.Name == "name") && !keys.Contains(p.Name)) ||
            args.EnumerateObject().Any(p => !Ignored(p) && p.Value.ValueKind != JsonValueKind.String)) return Refused();
        string? Get(string key) => args.TryGetProperty(key, out var v) ? v.GetString() : null;
        var kind = name switch { "snap_window" => AiSafeActionKind.SnapWindow, "move_window_to_monitor" => AiSafeActionKind.MoveWindowToMonitor,
            "focus_window" => AiSafeActionKind.FocusWindow, "save_workspace" => AiSafeActionKind.SaveWorkspace, _ => AiSafeActionKind.MinimizeOtherWindows };
        var action = new AiSafeAction(kind, Get(named ? "workspace_name" : "name") ?? "", App: Get("app"), Position: Get("position"), Monitor: Get("monitor"));
        if (!IsValid(action, catalog)) return Refused();
        string label = kind switch
        {
            AiSafeActionKind.SnapWindow => $"Put {action.App} {action.Position!.Replace('_', ' ')} (most recent window if several)",
            AiSafeActionKind.MoveWindowToMonitor => $"Move {action.App} to {action.Monitor} monitor (most recent window if several)",
            AiSafeActionKind.FocusWindow => $"Focus {action.App} (most recent window if several)",
            AiSafeActionKind.SaveWorkspace => $"Save open windows as workspace \"{action.Value}\"",
            _ => action.App is null ? "Minimize all app windows except FlowDesk" : $"Minimize other windows, keeping {action.App} and FlowDesk"
        };
        return new(action, label, null);
    }
    public static bool IsValid(AiSafeAction action, AiActionCatalog catalog)
    {
        if (action.Mode is not null || action.Setting is not null || action.Guide is not null || action.BlockedApps is not null || action.Timer is not null) return false;
        if (action.Kind == AiSafeActionKind.SaveWorkspace)
            return action.App is null && action.Position is null && action.Monitor is null && ValidName(action.Value) &&
                !catalog.Workspaces.Any(n => string.Equals(n.Trim(), action.Value, StringComparison.OrdinalIgnoreCase));
        if (action.Value != "" || (action.App is null ? action.Kind != AiSafeActionKind.MinimizeOtherWindows : !Unique(catalog.RunningApps, action.App))) return false;
        return action.Kind switch
        {
            AiSafeActionKind.SnapWindow => Positions.Contains(action.Position) && action.Monitor is null,
            AiSafeActionKind.MoveWindowToMonitor => action.Position is null && (action.Monitor == "next" || Unique(catalog.Monitors, action.Monitor)),
            AiSafeActionKind.FocusWindow or AiSafeActionKind.MinimizeOtherWindows => action.Position is null && action.Monitor is null,
            _ => false
        };
    }
    public static bool ValidName(string? name) => name is { Length: > 0 and <= 200 } && name == name.Trim() && !name.Any(char.IsControl);
    private static bool Unique(IReadOnlyList<string>? names, string? name) => ValidName(name) && names?.Count(n => n == name) == 1;
    private static AiActionDecision Refused() => new(null, "Not allowed", "Unknown, ambiguous or invalid desktop action — skipped");
}

public sealed class AiWindowAccessException : Exception;
