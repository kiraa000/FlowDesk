using FlowDesk.Core.Palette;
using FlowDesk.Core.Placement;

namespace FlowDesk.App.Services;

/// <summary>
/// Plain app settings persisted beside the workspace file. Lists are id maps so the frozen core model
/// does not need per-workspace flags: a missing id means the default (autosave on, Always add off).
/// </summary>
public sealed class AppSettings
{
    public const int MinLaunchTimeoutSeconds = LaunchTimeoutValue.Min;
    public const int MaxLaunchTimeoutSeconds = LaunchTimeoutValue.Max;
    public const int DefaultLaunchTimeoutSeconds = LaunchTimeoutValue.Default;
    public const int MaxEmojiRecent = 30;
    public const int MaxEmojiPinned = 200;
    public const int MaxEmojiIdLength = 200;

    public string Theme { get; set; } = "System";
    public bool MinimizePrevious { get; set; } = true;
    /// <summary>How long to wait for a launched app's window, in seconds (Settings: 10-60).</summary>
    public int LaunchTimeoutSeconds { get; set; } = DefaultLaunchTimeoutSeconds;
    public int Width { get; set; } = 1100;
    public int Height { get; set; } = 720;
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool WindowMaximized { get; set; }
    public string LastPage { get; set; } = "Workspaces";
    public bool AutoGameMode { get; set; }
    /// <summary>The workspace whose last Open succeeded; resumed on startup. Null means none.</summary>
    public string? ActiveWorkspaceId { get; set; }
    public Dictionary<string, string> FocusIconPaths { get; set; } = [];

    /// <summary>Workspace ids whose "Keep this workspace up to date" toggle is off.</summary>
    public List<string> AutosaveOff { get; set; } = [];
    /// <summary>Workspace ids that add newly opened windows without asking.</summary>
    public List<string> AlwaysAddNewWindows { get; set; } = [];
    /// <summary>Workspace ids that show the "New window" bar for newly opened windows. Opt-in: off by default,
    /// also for files written before this existed, so one stray click can no longer add an app.</summary>
    public List<string> AskNewWindows { get; set; } = [];
    /// <summary>Browser notice keys the user has acknowledged (one per browser family).</summary>
    public List<string> BrowserRestoreNoticesSeen { get; set; } = [];
    /// <summary>Optional global Alt window shortcuts. Off by default, also for files written before this existed.</summary>
    public bool WindowShortcutsEnabled { get; set; }
    /// <summary>
    /// Resize the windows that touch the one being resized, shared-border style. On unless turned off; absent
    /// in older files means on. Off keeps Alt+Shift+Wheel growing around the centre and moves only the
    /// active window's border for Alt+Ctrl+arrows.
    /// </summary>
    public bool ResizeTouchingWindowsTogether { get; set; } = true;
    public bool ShortcutDiagnostics { get; set; }
    /// <summary>Look for a newer FlowDesk release in the background. On by default, including for older files.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Release version the user chose "Not now" for. Per machine; never exported.</summary>
    public string? SkippedUpdateVersion { get; set; }
    /// <summary>Last completed update check. Per machine; never exported.</summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public bool AdvancedModeEnabled { get; set; }
    public DateTimeOffset? AdvancedModeAgreedAt { get; set; }
    /// <summary>Advanced tool ids the user opens with FlowDesk at startup. Off for every tool in older files.</summary>
    public List<string> AutoStartTools { get; set; } = [];
    /// <summary>Startup app ids (Calm Windows) FlowDesk opens 1 minute after a sign-in launch instead of Windows.</summary>
    public List<string> DelayedStartup { get; set; } = [];
    public List<string> DisabledShortcuts { get; set; } = [];
    [System.Text.Json.Serialization.JsonConverter(typeof(ShortcutOverridesConverter))]
    public Dictionary<string, string> ShortcutOverrides { get; set; } = [];
    public FlowDesk.Core.Hotkeys.HotkeyBinding EffectiveShortcut(string id) =>
        FlowDesk.Core.Hotkeys.ShortcutRebinding.Effective(ShortcutOverrides).Single(b => b.Id == id);
    // One preference shared with the Hotkeys tab; no independent switch that can drift out of sync.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CommandPaletteEnabled
    {
        get => !(DisabledShortcuts ?? []).Contains(FlowDesk.Core.Hotkeys.HotkeyCatalog.PaletteId);
        set
        {
            DisabledShortcuts ??= [];
            DisabledShortcuts.RemoveAll(id => id == FlowDesk.Core.Hotkeys.HotkeyCatalog.PaletteId);
            if (!value) DisabledShortcuts.Add(FlowDesk.Core.Hotkeys.HotkeyCatalog.PaletteId);
        }
    }
    /// <summary>Plain Space previews in Explorer/desktop; opt-in, including for older settings files.</summary>
    public bool QuickLookEnabled { get; set; }
    /// <summary>Opt-in, memory-only clipboard history; absent in old files means off.</summary>
    public bool ClipboardHistoryEnabled { get; set; }
    public bool PaletteWindowsKey { get; set; }
    /// <summary>Which monitor the palette opens on. Active matches the window that had focus; older files use it.</summary>
    public FlowDesk.Core.Palette.PaletteMonitorMode PaletteMonitor { get; set; } = FlowDesk.Core.Palette.PaletteMonitorMode.Active;
    public bool PaletteWindowsEnabled { get; set; } = true;
    public bool PaletteFilesEnabled { get; set; } = true;
    public bool PaletteEdgeBookmarks { get; set; } = true;
    public bool PaletteChromeBookmarks { get; set; } = true;
    public bool PaletteFirefoxBookmarks { get; set; } = true;
    public FlowDesk.Core.Palette.CustomCommandSettings CustomCommands { get; set; } = new();
    public FlowDesk.Core.Palette.AiOptions Ai { get; set; } = new();
    public AiCommandSettings AiCommands { get; set; } = AiCommandRules.FirstRun();
    /// <summary>Saved snippets, bounded and validated by SnippetRules. Empty on older files.</summary>
    public List<FlowDesk.Core.Palette.SnippetDefinition> Snippets { get; set; } = [];
    /// <summary>Opt-in keyword expansion; absent in old files means off.</summary>
    public bool TextExpansionEnabled { get; set; }
    /// <summary>Opt-in clipboard history persistence; absent in old files means memory only.</summary>
    public bool ClipboardPersistenceEnabled { get; set; }
    /// <summary>Emoji ids used recently, newest first.</summary>
    public List<string> EmojiRecent { get; set; } = [];
    /// <summary>Emoji ids the user pinned.</summary>
    public List<string> EmojiPinned { get; set; } = [];
    /// <summary>Workspaces that open when their saved monitor set connects (workspace id -> match key). Empty on old files.</summary>
    public Dictionary<string, string> WorkspaceMonitorSignatures { get; set; } = [];
    /// <summary>Per-app placement rules. Empty on old files; the UI caps the list and drops unusable entries.</summary>
    public List<PlacementRule> PlacementRules { get; set; } = [];
    public bool PaletteCalculatorEnabled { get; set; } = true;
    public bool PaletteSystemEnabled { get; set; } = true;
    public bool PaletteWebEnabled { get; set; } = true;
    public bool PaletteWebFallback { get; set; } = true;
    public FlowDesk.Core.Palette.WebEngine PaletteWebEngine { get; set; }
    public string PaletteWebTemplate { get; set; } = "";
    public bool HotCornersEnabled { get; set; }
    public FlowDesk.Core.HotCorners.HotCornerAction HotCornerTopLeft { get; set; } = FlowDesk.Core.HotCorners.HotCornerAction.TaskView;
    public FlowDesk.Core.HotCorners.HotCornerAction HotCornerTopRight { get; set; }
    public FlowDesk.Core.HotCorners.HotCornerAction HotCornerBottomLeft { get; set; }
    public FlowDesk.Core.HotCorners.HotCornerAction HotCornerBottomRight { get; set; } = FlowDesk.Core.HotCorners.HotCornerAction.ShowDesktop;
    /// <summary>Empty uses Windows Terminal's app execution alias, falling back to Command Prompt.</summary>
    public string TerminalProgram { get; set; } = "";
    public bool TrayCloseNoticeShown { get; set; }
    public bool FirstCalmCheckDone { get; set; }
    /// <summary>Calm findings at the last offer; null = not recorded yet (installs from before this setting).</summary>
    public List<string>? CalmOfferedFindings { get; set; }

    public static int ClampLaunchTimeout(int seconds) => LaunchTimeoutValue.Clamp(seconds);

    /// <summary>
    /// Reads app-settings.json with the same options it is written with (enums as strings, e.g. hot corner
    /// actions). Reading with default options failed on every file saved since hot corners existed.
    /// </summary>
    public static AppSettings FromJson(string json)
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, FlowDesk.Core.Storage.JsonStore.Options)
            ?? throw new System.Text.Json.JsonException("Empty settings file");
        settings.FocusIconPaths ??= [];
        settings.AutosaveOff ??= []; settings.AlwaysAddNewWindows ??= []; settings.AskNewWindows ??= [];
        settings.BrowserRestoreNoticesSeen ??= []; settings.DisabledShortcuts ??= [];
        settings.ShortcutOverrides ??= [];
        settings.AutoStartTools ??= [];
        settings.CustomCommands ??= new(); settings.CustomCommands.Entries ??= [];
        settings.CustomCommands.Entries.RemoveAll(e => e is null);
        settings.Ai ??= new();
        settings.AiCommands ??= AiCommandRules.FirstRun();
        AiCommandRules.SeedOnce(settings.AiCommands);
        settings.Snippets = NormalizeSnippets(settings.Snippets);
        settings.EmojiRecent = NormalizeEmojiIds(settings.EmojiRecent, MaxEmojiRecent);
        settings.EmojiPinned = NormalizeEmojiIds(settings.EmojiPinned, MaxEmojiPinned);
        settings.PlacementRules = NormalizePlacementRules(settings.PlacementRules);
        settings.WorkspaceMonitorSignatures = NormalizeMonitorSignatures(settings.WorkspaceMonitorSignatures);
        settings.Theme ??= "System"; settings.TerminalProgram ??= ""; settings.PaletteWebTemplate ??= "";
        return settings;
    }

    /// <summary>Drops unusable rules from damaged/shared files; a missing list stays empty.</summary>
    internal static List<PlacementRule> NormalizePlacementRules(List<PlacementRule>? source)
    {
        var result = new List<PlacementRule>(Math.Min(source?.Count ?? 0, 200));
        if (source is null) return result;
        foreach (var stored in source)
        {
            if (result.Count >= 200) break;
            if (stored is null || string.IsNullOrWhiteSpace(stored.AppKey)) continue;
            if (!Enum.IsDefined(stored.Zone)) continue;
            stored.AppKey = stored.AppKey.Trim();
            stored.ExePath ??= "";
            stored.DisplayName ??= "";
            stored.MonitorId ??= "";
            if (stored.MonitorIndex < 0) stored.MonitorIndex = 0;
            result.Add(stored);
        }
        return result;
    }

    private static Dictionary<string, string> NormalizeMonitorSignatures(Dictionary<string, string>? source)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (source is null) return result;
        foreach (var pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)) continue;
            result[pair.Key] = pair.Value;
        }
        return result;
    }

    /// <summary>
    /// Keeps only usable snippets: null fields normalized, duplicate ids and keywords (case-insensitive)
    /// dropped, and the retained list capped so a damaged file cannot grow it without bound.
    /// </summary>
    internal static List<SnippetDefinition> NormalizeSnippets(List<SnippetDefinition>? source)
    {
        var result = new List<SnippetDefinition>(Math.Min(source?.Count ?? 0, SnippetRules.MaxSnippets));
        if (source is null) return result;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stored in source)
        {
            if (result.Count >= SnippetRules.MaxSnippets) break;
            if (stored is null) continue;
            var snippet = stored with
            {
                Id = stored.Id ?? "",
                Name = stored.Name ?? "",
                Keyword = stored.Keyword ?? "",
                Text = stored.Text ?? ""
            };
            if (SnippetRules.Validate(snippet, []) is not null) continue;
            if (!ids.Add(snippet.Id)) continue;
            if (!keywords.Add(snippet.Keyword.Trim())) continue;
            result.Add(snippet);
        }
        return result;
    }

    /// <summary>Keeps unique, non-empty ids up to <paramref name="max"/>, dropping oversized entries.</summary>
    private static List<string> NormalizeEmojiIds(List<string>? source, int max)
    {
        var result = new List<string>(Math.Min(source?.Count ?? 0, max));
        if (source is null) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? id in source)
        {
            if (result.Count >= max) break;
            if (string.IsNullOrEmpty(id) || id.Length > MaxEmojiIdLength) continue;
            if (seen.Add(id)) result.Add(id);
        }
        return result;
    }

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, FlowDesk.Core.Storage.JsonStore.Options);

    public bool IsAutosaveEnabled(string workspaceId) =>
        !(AutosaveOff ?? []).Contains(workspaceId, StringComparer.Ordinal);

    public void SetAutosaveEnabled(string workspaceId, bool enabled)
    {
        AutosaveOff ??= [];
        bool off = AutosaveOff.Contains(workspaceId, StringComparer.Ordinal);
        if (enabled && off) AutosaveOff.RemoveAll(id => string.Equals(id, workspaceId, StringComparison.Ordinal));
        else if (!enabled && !off) AutosaveOff.Add(workspaceId);
    }

    public bool AlwaysAddsNewWindows(string workspaceId) =>
        (AlwaysAddNewWindows ?? []).Contains(workspaceId, StringComparer.Ordinal);

    /// <summary>True when the Advanced tool opens with FlowDesk at startup.</summary>
    public bool StartsWithFlowDesk(string toolId) =>
        (AutoStartTools ?? []).Contains(toolId, StringComparer.Ordinal);

    public void SetStartsWithFlowDesk(string toolId, bool start)
    {
        AutoStartTools ??= [];
        bool on = AutoStartTools.Contains(toolId, StringComparer.Ordinal);
        if (start && !on) AutoStartTools.Add(toolId);
        else if (!start && on) AutoStartTools.RemoveAll(id => string.Equals(id, toolId, StringComparison.Ordinal));
    }

    public bool AsksAboutNewWindows(string workspaceId) =>
        (AskNewWindows ?? []).Contains(workspaceId, StringComparer.Ordinal);

    public void SetAskNewWindows(string workspaceId, bool ask)
    {
        AskNewWindows ??= [];
        bool on = AskNewWindows.Contains(workspaceId, StringComparer.Ordinal);
        if (ask && !on) AskNewWindows.Add(workspaceId);
        else if (!ask && on) AskNewWindows.RemoveAll(id => string.Equals(id, workspaceId, StringComparison.Ordinal));
    }

    public void SetAlwaysAddNewWindows(string workspaceId, bool always)
    {
        AlwaysAddNewWindows ??= [];
        bool on = AlwaysAddNewWindows.Contains(workspaceId, StringComparer.Ordinal);
        if (always && !on) AlwaysAddNewWindows.Add(workspaceId);
        else if (!always && on) AlwaysAddNewWindows.RemoveAll(id => string.Equals(id, workspaceId, StringComparison.Ordinal));
    }

    /// <summary>Clears the stored startup workspace only when it is the one being deleted.</summary>
    public bool ClearActiveWorkspaceIfMatches(string workspaceId)
    {
        if (!string.Equals(ActiveWorkspaceId, workspaceId, StringComparison.Ordinal)) return false;
        ActiveWorkspaceId = null;
        return true;
    }

    public bool HasSeenBrowserNotice(string key) =>
        (BrowserRestoreNoticesSeen ?? []).Contains(key, StringComparer.Ordinal);

    public void MarkBrowserNoticeSeen(string key)
    {
        BrowserRestoreNoticesSeen ??= [];
        if (string.IsNullOrEmpty(key) || BrowserRestoreNoticesSeen.Contains(key, StringComparer.Ordinal)) return;
        BrowserRestoreNoticesSeen.Add(key);
    }
}

/// <summary>Bad override values must not invalidate unrelated settings in an otherwise valid file.</summary>
public sealed class ShortcutOverridesConverter : System.Text.Json.Serialization.JsonConverter<Dictionary<string, string>>
{
    public override bool HandleNull => true;
    public override Dictionary<string, string> Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options)
    {
        using var doc = System.Text.Json.JsonDocument.ParseValue(ref reader);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) { values["invalid-override-container"] = ""; return values; }
        foreach (var p in doc.RootElement.EnumerateObject())
            values[p.Name] = p.Value.ValueKind == System.Text.Json.JsonValueKind.String ? p.Value.GetString() ?? "" : "";
        return values;
    }
    public override void Write(System.Text.Json.Utf8JsonWriter writer, Dictionary<string, string> value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var p in FlowDesk.Core.Hotkeys.ShortcutRebinding.Normalize(value)) writer.WriteString(p.Key, p.Value);
        writer.WriteEndObject();
    }
}
