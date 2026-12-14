using System.Text.Json;

namespace FlowDesk.Core.Palette;

public sealed record AiSettingDefinition(string Id, string Label, int Min, int Max, bool Boolean = false,
    string[]? Choices = null, bool Colour = false)
{
    public bool Accepts(JsonElement value) => Choices is not null
        ? value.ValueKind == JsonValueKind.String && Choices.Contains(value.GetString(), StringComparer.Ordinal)
        : Colour ? value.ValueKind == JsonValueKind.String && TryColour(value.GetString(), out _)
        : Boolean
        ? value.ValueKind is JsonValueKind.True or JsonValueKind.False
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= Min && n <= Max;
    public bool AcceptsStored(int value) => value >= Min && value <= Max;
    public int Decode(JsonElement value) => Choices is not null ? Array.IndexOf(Choices, value.GetString()) :
        Colour ? TryColour(value.GetString(), out int c) ? c : throw new InvalidOperationException("Invalid colour.") :
        Boolean ? (value.GetBoolean() ? 1 : 0) : value.GetInt32();
    public string Display(int value) => Id == "pointer_style" && value == 3 ? "custom" : Choices is not null && value >= 0 && value < Choices.Length ? Choices[value] :
        Colour ? "#" + value.ToString("X6") : Boolean ? (value == 1 ? "On" : "Off") : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static bool TryColour(string? value, out int colour)
    {
        string? hex = value switch { "black" => "#000000", "white" => "#FFFFFF", "red" => "#FF0000", "green" => "#008000",
            "blue" => "#0078D4", "orange" => "#FF8C00", _ => value };
        colour = 0;
        return hex is { Length: 7 } && hex[0] == '#' && hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 &&
            int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out colour);
    }
}

/// <summary>Only documented, profile-persisted SPI settings. No model-supplied native constants or paths.</summary>
public static class AiWindowsSettings
{
    public static IReadOnlyList<AiSettingDefinition> All { get; } = Array.AsReadOnly<AiSettingDefinition>([
        new("pointer_speed", "Pointer speed", 1, 20),
        new("scroll_lines", "Scroll lines", 1, 100),
        new("double_click_ms", "Double-click time (ms)", 1, 5000),
        new("mouse_trails", "Mouse trails (0 or 1 off, 2–7 length)", 0, 7),
        new("keyboard_delay", "Keyboard repeat delay", 0, 3),
        new("keyboard_rate", "Keyboard repeat rate", 0, 31),
        new("client_animations", "App animation effects", 0, 1, true),
        new("pointer_precision", "Enhance pointer precision", 0, 1, true),
        new("pointer_size", "Pointer size", 1, 15),
        new("pointer_style", "Pointer style", 0, 2, Choices: ["white", "black", "inverted"]),
        new("app_theme", "App theme", 0, 1, Choices: ["dark", "light"]),
        new("windows_theme", "Windows theme", 0, 1, Choices: ["dark", "light"]),
        new("accent_colour", "Accent colour", 0, 0xffffff, Colour: true),
        new("accent_title_bars", "Accent on title bars", 0, 1, true),
        new("accent_taskbar", "Accent on Start and taskbar (dark Windows theme)", 0, 1, true),
        new("transparency", "Transparency effects", 0, 1, true),
        new("taskbar_alignment", "Taskbar alignment", 0, 1, Choices: ["left", "centre"]),
        new("taskbar_autohide", "Auto-hide primary taskbar", 0, 1, true),
        new("file_extensions", "Show file extensions", 0, 1, true),
        new("hidden_files", "Show hidden files", 0, 1, true),
        new("background_colour", "Solid-colour background", 0, 0xffffff, Colour: true),
        new("cursor_blink_ms", "Cursor blink time (ms, 0 stops blinking)", 0, 1200)
    ]);
    public static AiSettingDefinition? Find(string? id) => All.FirstOrDefault(s => s.Id == id);
    /// <summary>Background colour counts as a change while a picture is active, even if the stored colour equals the request.</summary>
    public static bool IsPictureBackground(AiSettingChange change) =>
        change.Id == "background_colour" && change.Snapshot?.Wallpaper is { Enabled: true, SolidColour: false };
    /// <summary>Only real setting changes become reviewable/executable rows; other decisions are preserved.</summary>
    public static IReadOnlyList<AiActionDecision> Preview(IReadOnlyList<AiActionDecision> decisions, IReadOnlyList<AiSettingChange> changes)
    {
        var result = new List<AiActionDecision>();
        foreach (var decision in decisions)
        {
            if (decision.Action is not { } action || action.Kind is not (AiSafeActionKind.SetSetting or AiSafeActionKind.Theme))
            { result.Add(decision); continue; }
            var rows = changes.Where(c => (c.Before != c.After || IsPictureBackground(c)) && (action.Kind == AiSafeActionKind.Theme
                ? c.Id is "app_theme" or "windows_theme" : c.Id == action.Setting)).ToArray();
            if (rows.Length == 0) continue;
            result.Add(decision with { Display = string.Join("\n   ", rows.Select(c =>
            {
                var entry = Find(c.Id)!;
                if (c.Id == "background_colour")
                    return entry.Label + ": " + (IsPictureBackground(c) ? "Picture" : ColourName(c.Before)) + " → " + ColourName(c.After);
                return entry.Label + ": " + entry.Display(c.Before) + " → " + entry.Display(c.After);
            })) });
        }
        return result;
    }
    private static string ColourName(int value) => value switch
    {
        0x000000 => "Black", 0xFFFFFF => "White", 0xFF0000 => "Red", 0x008000 => "Green",
        0x0078D4 => "Blue", 0xFF8C00 => "Orange", _ => "#" + value.ToString("X6"),
    };
    public static string Prompt => "set_setting uses {\"name\":\"set_setting\",\"setting\":\"pointer_speed\",\"value\":14}. " +
        "Only these setting ids are allowed (numbers must be JSON integers, switches JSON booleans): " +
        string.Join("; ", All.Select(s => $"{s.Id}: {s.Label}, " + (s.Choices is not null ? "string " + string.Join('/', s.Choices) :
            s.Colour ? "string #RRGGBB or black/white/red/green/blue/orange" : s.Boolean ? "boolean" : $"integer {s.Min}..{s.Max}"))) +
        ". For generic light/dark mode or theme requests, including 'switch Windows to light mode', use " +
        "{\"name\":\"theme\",\"value\":\"light\"} (or dark): this sets BOTH app_theme and windows_theme and is undoable. " +
        "Do not use windows_theme alone for generic Windows light/dark mode. Use a separate id ONLY when the user explicitly requests apps only or Windows only. " +
        "Background colour refuses slideshows; accent_taskbar is only visible with dark Windows theme. Never change the theme just to enable taskbar accent. ";

    /// <summary>Make provider-selected theme ids obey the request's scope before preview and snapshot capture.</summary>
    public static IReadOnlyList<AiActionDecision> NormalizeThemeScope(IReadOnlyList<AiActionDecision> decisions, string request, AiActionCatalog catalog)
    {
        bool IsTheme(AiActionDecision d) => d.Allowed && (d.Action is { Kind: AiSafeActionKind.Theme } ||
            d.Action is { Kind: AiSafeActionKind.SetSetting, Setting: "app_theme" or "windows_theme" });
        var themes = decisions.Where(IsTheme).ToArray();
        if (themes.Length == 0) return decisions;
        string Value(AiActionDecision d) => d.Action!.Kind == AiSafeActionKind.Theme ? d.Action.Value :
            JsonSerializer.Deserialize<string>(d.Action.Value)!;
        var values = themes.Select(Value).Distinct(StringComparer.Ordinal).ToArray();
        // An intentionally mixed theme plan must not be silently flattened to an arbitrary value.
        if (values.Length != 1) return decisions;
        bool Match(string pattern) => System.Text.RegularExpressions.Regex.IsMatch(request, pattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        bool Only(string side) => Match(@"\b(?:(?:" + side + @")(?:\s+(?:theme|mode))?\s+only|only\s+(?:the\s+)?(?:" + side + @")(?:\s+(?:theme|mode))?)\b");
        bool appsOnly = Only("apps?|applications?");
        bool windowsOnly = Only("Windows|system");
        // An app-side request ("set the app theme") is not a generic theme request even without the word
        // "only"; neither is a request that explicitly leaves Windows alone. Generic Windows light/dark
        // requests ("switch Windows to light mode") still change both halves.
        bool mentionsAppTheme = Match(@"\b(?:apps?|applications?)\b") && Match(@"\b(?:theme|mode)\b");
        bool keepsWindowsUnchanged =
            Match(@"\b(?:leave|keep)\s+(?:the\s+)?Windows\b(?:\s+\S+){0,4}?\s+(?:as\s+(?:it\s+)?is|unchanged|untouched|alone|the\s+same)\b") ||
            Match(@"\b(?:without|do\s+not|don't|not)\s+(?:changing|change|touching|touch)\s+(?:the\s+)?Windows\b") ||
            Match(@"\bWindows\b(?:\s+\S+){0,2}?\s+(?:unchanged|untouched|as\s+(?:it\s+)?is)\b");
        bool mentionsWindows = Match(@"\bWindows\b");
        appsOnly = appsOnly || keepsWindowsUnchanged || (mentionsAppTheme && !mentionsWindows);
        if (appsOnly && windowsOnly) return decisions;
        var replacement = AiSafeActions.Validate("theme", values[0], null, catalog);
        if (appsOnly || windowsOnly)
        {
            string id = appsOnly ? "app_theme" : "windows_theme";
            replacement = new(new(AiSafeActionKind.SetSetting, JsonSerializer.Serialize(values[0]), Setting: id),
                Find(id)!.Label + ": " + values[0], null);
        }
        var result = new List<AiActionDecision>();
        bool added = false;
        foreach (var decision in decisions)
            if (!IsTheme(decision)) result.Add(decision);
            else if (!added) { result.Add(replacement); added = true; }
        return result;
    }
}

public interface IAiWindowsSettingsBackend
{
    int Read(string id);
    void Apply(string id, int value);
    AiSettingSnapshot Capture(string id) => new(Read(id));
    void Restore(string id, AiSettingSnapshot state) => Apply(id, state.Value);
    void ValidateSnapshot(string id, AiSettingSnapshot state)
    {
        if (AiWindowsSettings.Find(id) is not { } entry || !entry.AcceptsStored(state.Value))
            throw new InvalidOperationException("The current setting cannot be safely restored.");
    }
}
public sealed record AiSettingChange(string Id, int Before, int After, AiSettingSnapshot? Snapshot = null);
public sealed record AiSettingSnapshot(int Value, AiRegistryValue[]? Registry = null, int[]? Mouse = null,
    AiWallpaperSnapshot? Wallpaper = null, int? Native = null);
public sealed record AiRegistryValue(bool Exists = false, int Kind = 0, int? Number = null, string? Text = null);
public sealed record AiWallpaperMonitor(string Monitor, string Path);
public sealed record AiWallpaperSnapshot(int Colour, int Position, bool Enabled, bool Slideshow, AiWallpaperMonitor[] Monitors)
{
    /// <summary>A solid-colour background has no picture path on any monitor (Windows reports an empty path).</summary>
    public bool SolidColour => Monitors.Length > 0 && Monitors.All(m => m.Path.Length == 0);
}
public sealed class AiSettingRefusedException(string message) : InvalidOperationException(message);

/// <summary>Write-ahead undo journal. A later plan merges into it without losing first snapshots. All I/O and
/// native calls are serialized, including recovery. A failed restore retains the journal for retry.</summary>
public sealed class AiSettingsTransaction(IAiWindowsSettingsBackend backend, string journalPath)
{
    private readonly object gate = new();
    public bool HasUndo { get { lock (gate) return File.Exists(journalPath); } }
    public IReadOnlyList<AiSettingChange> Prepare(IEnumerable<AiSafeAction> actions)
    {
        lock (gate)
        {
            var changes = new List<AiSettingChange>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var input = actions.ToArray();
            if (input.Length > AiSafeActions.MaxActions) throw new InvalidOperationException("Too many actions.");
            var expanded = input.SelectMany(a => a.Kind == AiSafeActionKind.Theme
                ? new[] { new AiSafeAction(AiSafeActionKind.SetSetting, JsonSerializer.Serialize(a.Value), Setting: "app_theme"),
                    new AiSafeAction(AiSafeActionKind.SetSetting, JsonSerializer.Serialize(a.Value), Setting: "windows_theme") }
                : new[] { a });
            foreach (var action in expanded.Where(a => a.Kind == AiSafeActionKind.SetSetting))
            {
                var entry = AiWindowsSettings.Find(action.Setting) ?? throw new InvalidOperationException("Unknown setting.");
                using var value = JsonDocument.Parse(action.Value);
                if (!entry.Accepts(value.RootElement)) throw new InvalidOperationException("Invalid setting value.");
                if (!seen.Add(entry.Id)) throw new InvalidOperationException("Choose each setting only once.");
                var before = backend.Capture(entry.Id);
                // E.g. scroll-by-page cannot be represented by this catalogue: refuse instead of losing it.
                backend.ValidateSnapshot(entry.Id, before);
                int after = entry.Decode(value.RootElement);
                // Windows reports mouse trails as 0 (off) or 2..7; 1 is accepted by SET but reads back as 0.
                if (entry.Id == "mouse_trails" && after == 1) after = 0;
                var change = new AiSettingChange(entry.Id, before.Value, after, before);
                if (before.Value != after || AiWindowsSettings.IsPictureBackground(change)) changes.Add(change);
            }
            if (changes.Count > AiSafeActions.MaxActions * 2) throw new InvalidOperationException("Too many settings.");
            return changes.AsReadOnly();
        }
    }
    /// <summary>A later plan joins the saved batch: settings already in it keep their first snapshot, so Undo
    /// always returns to the state before the first AI change. Refusing later plans until Undo made the feature
    /// usable only once (light mode, then dark mode was refused).</summary>
    public void Apply(IReadOnlyList<AiSettingChange> changes)
    {
        lock (gate)
        {
            if (changes.Count == 0) return;
            Validate(changes);
            var pending = ReadJournal();
            foreach (var c in changes)
                if (!Same(backend.Capture(c.Id), c.Snapshot ?? new(c.Before))) throw new InvalidOperationException("A setting changed since the preview. Create a new plan.");
            var combined = (pending ?? []).ToList();
            foreach (var c in changes)
            {
                int index = combined.FindIndex(p => p.Id == c.Id);
                if (index < 0) combined.Add(c); else combined[index] = combined[index] with { After = c.After };
            }
            Validate(combined);
            WriteJournal(combined);
            try
            {
                foreach (var c in changes)
                {
                    backend.Apply(c.Id, c.After);
                    if (backend.Read(c.Id) != c.After || (c.Id == "background_colour" && backend.Capture(c.Id).Wallpaper is { Enabled: true }))
                        throw new InvalidOperationException("Windows did not accept the setting.");
                }
            }
            catch
            {
                foreach (var c in changes.Reverse()) { try { backend.Restore(c.Id, c.Snapshot ?? new(c.Before)); } catch (Exception) { } }
                // A verified rollback puts the journal back as it was before this plan (none, or the earlier
                // batch). Otherwise keep the combined journal so Undo can still restore everything.
                if (AllRestored(changes)) { if (pending is null) File.Delete(journalPath); else WriteJournal(pending); }
                throw;
            }
            // Settings that are now exactly as first saved (light, then dark again) have nothing left to undo.
            var remaining = combined.Where(c => !AllRestored([c])).ToList();
            if (remaining.Count == 0) File.Delete(journalPath);
            else if (remaining.Count != combined.Count) WriteJournal(remaining);
        }
    }
    private List<AiSettingChange>? ReadJournal()
    {
        if (!File.Exists(journalPath)) return null;
        if (new FileInfo(journalPath).Length > 131072) throw new InvalidOperationException("The undo file is invalid.");
        var changes = JsonSerializer.Deserialize<AiSettingChange[]>(File.ReadAllText(journalPath)) ?? [];
        Validate(changes);
        return changes.ToList();
    }
    private void WriteJournal(IReadOnlyList<AiSettingChange> changes)
    {
        byte[] journal = JsonSerializer.SerializeToUtf8Bytes(changes);
        if (journal.Length > 131072) throw new InvalidOperationException("The settings snapshot is too large to restore safely.");
        Directory.CreateDirectory(Path.GetDirectoryName(journalPath)!);
        using (var stream = new FileStream(journalPath + ".new", FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            stream.Write(journal);
            stream.Flush(true);
        }
        File.Move(journalPath + ".new", journalPath, true);
    }
    private bool AllRestored(IEnumerable<AiSettingChange> changes)
    {
        try { return changes.All(c => Same(backend.Capture(c.Id), c.Snapshot ?? new(c.Before))); }
        catch (Exception) { return false; }
    }
    public void Undo()
    {
        lock (gate)
        {
            if (ReadJournal() is not { } changes) return;
            foreach (var c in Enumerable.Reverse(changes))
                try { backend.Restore(c.Id, c.Snapshot ?? new(c.Before)); } catch (Exception) { }
            // The verified state decides, not whether a write or refresh call reported an error: a setting that
            // reads back exactly as saved is restored even if a signal was refused.
            if (!AllRestored(changes)) throw new InvalidOperationException("Some settings could not be restored. Try Undo again.");
            File.Delete(journalPath);
        }
    }
    private static bool Same(AiSettingSnapshot a, AiSettingSnapshot b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
    private void Validate(IReadOnlyList<AiSettingChange> changes)
    {
        if (changes.Count < 1 || changes.Count > AiWindowsSettings.All.Count || changes.Any(c => c is null) || changes.Select(c => c.Id).Distinct().Count() != changes.Count ||
            changes.Any(c => AiWindowsSettings.Find(c.Id) is not { } s || !s.AcceptsStored(c.After) || c.Before != (c.Snapshot?.Value ?? c.Before)))
            throw new InvalidOperationException("The undo file or settings plan is invalid.");
        foreach (var c in changes) backend.ValidateSnapshot(c.Id, c.Snapshot ?? new(c.Before));
    }
}
