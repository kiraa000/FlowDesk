using System.Text.Json;
using System.Text.Json.Serialization;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Palette;

/// <summary>
/// A saved palette result. <see cref="Target"/> is a stable locator (a path, URL, command line,
/// <c>ms-settings:</c> URI or workspace id) and never a window handle. Ephemeral results are
/// session pins only: they stay in memory and are never written to disk or to a settings export.
/// </summary>
public sealed record PalettePin(
    string Id, string Title, string Subtitle, CommandKind Kind, string Icon,
    string? Target = null, string Synonyms = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SessionOnly = false)
{
    public const int MaxIdLength = 512;
    public const int MaxTitleLength = 256;
    public const int MaxSubtitleLength = 512;
    public const int MaxTargetLength = 2048;
    public const int MaxSynonymsLength = 2048;
    public const int MaxIconLength = 2048;
    public const string DefaultIcon = "\uE8A5";

    public static bool IsEphemeral(CommandKind kind) => kind is CommandKind.Window or CommandKind.Clipboard or CommandKind.Ai
        or CommandKind.Calculator or CommandKind.Web or CommandKind.Help;

    public static bool IsEphemeral(CommandKind kind, string id) => IsEphemeral(kind) &&
        !(kind == CommandKind.Ai && id.StartsWith("ai-command:", StringComparison.Ordinal));
    public bool IsPersistent => !SessionOnly && !IsEphemeral(Kind, Id);

    public const string QueryResultMessage = "Tool, colour and emoji results cannot be pinned or given an alias. Emoji have their own Pin action.";

    /// <summary>
    /// Developer-tool, colour and emoji rows are results of the typed text, not stable commands: nothing can
    /// rebuild them later, so a pin or alias on one would never resolve (1.3.0 saved such ghosts).
    /// </summary>
    public static bool IsQueryResultId(string? id) => id is not null &&
        (id.StartsWith("tool:", StringComparison.Ordinal) || id.StartsWith("color:", StringComparison.Ordinal) ||
         id.StartsWith("emoji:", StringComparison.Ordinal));

    /// <summary>Captures only display/identity data; handles and clipboard text are never copied into a target.</summary>
    public static PalettePin Capture(CommandItem item, string? target = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        bool ephemeral = IsEphemeral(item.Kind, item.Id);
        // A long display title (notably clipboard text) must not make an otherwise valid
        // result impossible to pin. The live result retains its complete action payload.
        return new(item.Id, LimitDisplay(item.Title, MaxTitleLength), LimitDisplay(item.Subtitle, MaxSubtitleLength), item.Kind, item.Icon,
            ephemeral ? null : target, LimitDisplay(item.Synonyms, MaxSynonymsLength), SessionOnly: ephemeral);
    }

    private static string LimitDisplay(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";

    public static bool TryNormalize(PalettePin? source, out PalettePin? result, out string? error)
    {
        result = null; error = null;
        if (source is null) { error = "The pin is empty."; return false; }
        if (!Enum.IsDefined(source.Kind)) { error = "The pin has an unknown result type."; return false; }
        if (!Text(source.Id, MaxIdLength, required: true, out string id)) { error = "The pin has no stable id."; return false; }
        if (IsQueryResultId(id)) { error = QueryResultMessage; return false; }
        if (!Text(source.Title, MaxTitleLength, required: true, out string title)) { error = "The pin has no title."; return false; }
        if (!Text(source.Subtitle, MaxSubtitleLength, required: false, out string subtitle)) { error = "The pin subtitle is too long."; return false; }
        if (!Text(source.Synonyms, MaxSynonymsLength, required: false, out string synonyms)) { error = "The pin search terms are too long."; return false; }
        if (!Text(source.Target, MaxTargetLength, required: false, out string target)) { error = "The pin target is invalid."; return false; }
        string icon = NormalizeIcon(source.Icon);
        bool ephemeral = IsEphemeral(source.Kind, id);
        result = new(id, title, subtitle, source.Kind, icon,
            ephemeral ? null : target.Length == 0 ? null : target, synonyms, source.SessionOnly || ephemeral);
        return true;
    }

    /// <summary>
    /// Real app/file/bookmark icons are executable paths or <c>shell:AppsFolder\...</c> AUMIDs, not
    /// single glyphs. Preserve any bounded, control-character-free icon and fall back to the default
    /// glyph for an unusable value, so a real icon never makes the whole pin invalid.
    /// </summary>
    internal static string NormalizeIcon(string? value)
    {
        string raw = (value ?? "").Trim();
        if (raw.Length == 0) return DefaultIcon;
        foreach (char c in raw) if (char.IsControl(c)) return DefaultIcon;
        // An imported pin must never point the icon loader at a network share or device.
        if (FlowDesk.Core.Icons.AppIconResolver.IsRemoteOrDevicePath(raw)) return DefaultIcon;
        return raw.Length <= MaxIconLength ? raw : DefaultIcon;
    }

    internal static bool Text(string? value, int max, bool required, out string text)
    {
        string raw = value ?? "";
        foreach (char c in raw) if (char.IsControl(c) && c != '\t') { text = ""; return false; }
        text = raw.Trim();
        if (required && text.Length == 0) return false;
        return text.Length <= max;
    }
}

public sealed record PaletteAlias(string Alias, string CommandId)
{
    public const int MaxAliasLength = 64;
    public const int MaxCommandIdLength = 512;

    public static bool TryNormalize(string? alias, string? commandId, out PaletteAlias? result, out string? error)
    {
        result = null; error = null;
        string cleanAlias = (alias ?? "").Trim();
        if (cleanAlias.Length == 0) { error = "Enter an alias."; return false; }
        if (cleanAlias.Length > MaxAliasLength) { error = "The alias is too long."; return false; }
        foreach (char c in cleanAlias) if (char.IsControl(c)) { error = "The alias contains invalid characters."; return false; }
        if (PalettePrefixes.Match(cleanAlias) is not null || cleanAlias.StartsWith(RegistryCommandSource.Prefix, StringComparison.OrdinalIgnoreCase))
        { error = "Choose an alias that does not start with a palette mode prefix."; return false; }
        string cleanId = (commandId ?? "").Trim();
        if (cleanId.Length == 0) { error = "Choose a command for the alias."; return false; }
        if (cleanId.Length > MaxCommandIdLength) { error = "The command id is too long."; return false; }
        if (PalettePin.IsQueryResultId(cleanId)) { error = PalettePin.QueryResultMessage; return false; }
        foreach (char c in cleanId) if (char.IsControl(c)) { error = "The command id is invalid."; return false; }
        result = new(cleanAlias, cleanId);
        return true;
    }
}

/// <summary>Bounded persistence/transfer model: pins keep their order; aliases are unique case-insensitively.</summary>
public sealed class PalettePersonalizationData
{
    public const int CurrentVersion = 1;
    public const int MaxPins = 50;
    public const int MaxAliases = 100;

    public int Version { get; set; } = CurrentVersion;
    public List<PalettePin> Pins { get; set; } = [];
    public List<PaletteAlias> Aliases { get; set; } = [];

    public static PalettePersonalizationData Empty => new();

    public PalettePersonalizationData Clone() => new() { Version = Version, Pins = [.. Pins], Aliases = [.. Aliases] };

    /// <summary>Drops invalid/duplicate/over-capacity entries. Persistent data only unless asked otherwise.</summary>
    public static PalettePersonalizationData Sanitize(PalettePersonalizationData? source, bool includeSessionPins, bool rejectInvalid)
    {
        var result = new PalettePersonalizationData();
        if (source is null) return result;
        if (source.Version != CurrentVersion)
        {
            if (rejectInvalid) throw new JsonException("Unsupported palette personalization version.");
            return result;
        }
        foreach (var raw in source.Pins ?? [])
        {
            if (PalettePin.IsQueryResultId(raw?.Id?.Trim())) continue; // ghost from 1.3.0: drop, never fail an import
            if (!PalettePin.TryNormalize(raw, out var normalized, out string? error))
            {
                if (rejectInvalid) throw new JsonException(error ?? "Invalid pin.");
                continue;
            }
            PalettePin pin = normalized!;
            if (!includeSessionPins && !pin.IsPersistent) continue;
            if (result.Pins.Count >= MaxPins) break;
            if (result.Pins.Any(p => string.Equals(p.Id, pin.Id, StringComparison.Ordinal))) continue;
            result.Pins.Add(pin);
        }
        foreach (var raw in source.Aliases ?? [])
        {
            if (PalettePin.IsQueryResultId(raw?.CommandId?.Trim())) continue;
            if (!PaletteAlias.TryNormalize(raw?.Alias, raw?.CommandId, out var normalized, out string? error))
            {
                if (rejectInvalid) throw new JsonException(error ?? "Invalid alias.");
                continue;
            }
            PaletteAlias alias = normalized!;
            if (result.Aliases.Count >= MaxAliases) break;
            if (result.Aliases.Any(a => string.Equals(a.Alias, alias.Alias, StringComparison.OrdinalIgnoreCase))) continue;
            result.Aliases.Add(alias);
        }
        return result;
    }
}

/// <summary>Sibling of the palette usage file. Session pins are memory-only and never saved.</summary>
public sealed class PalettePersonalizationStore(string path)
{
    private readonly object gate = new();
    private readonly SemaphoreSlim writer = new(1, 1);
    private PalettePersonalizationData data = new();

    public IReadOnlyList<PalettePin> Pins { get { lock (gate) return data.Pins.ToArray(); } }
    public IReadOnlyList<PaletteAlias> Aliases { get { lock (gate) return data.Aliases.ToArray(); } }
    public PalettePersonalizationData Snapshot() { lock (gate) return data.Clone(); }
    public PalettePersonalizationData Transferable() { lock (gate) return PalettePersonalizationData.Sanitize(data, includeSessionPins: false, rejectInvalid: false); }

    public bool Pin(PalettePin pin, out string? error)
    {
        if (!PalettePin.TryNormalize(pin, out var normalized, out error)) return false;
        PalettePin clean = normalized!;
        lock (gate)
        {
            int index = data.Pins.FindIndex(p => string.Equals(p.Id, clean.Id, StringComparison.Ordinal));
            if (index >= 0) { data.Pins[index] = clean; return true; }
            // Persistent and session pins share one 50-entry budget: replacing the whole list is a
            // deliberate import operation, never a side effect of adding pins one at a time.
            if (data.Pins.Count >= PalettePersonalizationData.MaxPins)
            { error = "You can pin up to 50 results."; return false; }
            data.Pins.Add(clean);
            return true;
        }
    }

    /// <summary>
    /// Replaces the in-memory list with a sanitized persistent copy (session pins never arrive from an
    /// import). The caller persists separately with <see cref="SaveAsync"/> so lock duration stays short.
    /// Returns the sanitized data that was actually stored.
    /// </summary>
    public PalettePersonalizationData Replace(PalettePersonalizationData? source)
    {
        var safe = PalettePersonalizationData.Sanitize(source, includeSessionPins: false, rejectInvalid: false);
        lock (gate) data = safe;
        return safe.Clone();
    }

    public bool Unpin(string id)
    {
        lock (gate) return data.Pins.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal)) > 0;
    }

    public void ClearSessionPins()
    {
        lock (gate) data.Pins.RemoveAll(p => !p.IsPersistent);
    }

    public bool SetAlias(string alias, string commandId, out string? error)
    {
        if (!PaletteAlias.TryNormalize(alias, commandId, out var normalized, out error)) return false;
        PaletteAlias clean = normalized!;
        lock (gate)
        {
            var existing = data.Aliases.FirstOrDefault(a => string.Equals(a.Alias, clean.Alias, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                if (!string.Equals(existing.CommandId, clean.CommandId, StringComparison.Ordinal))
                { error = "That alias is already used by another command."; return false; }
                data.Aliases[data.Aliases.IndexOf(existing)] = clean;
                return true;
            }
            if (data.Aliases.Count >= PalettePersonalizationData.MaxAliases)
            { error = "You can add up to 100 aliases."; return false; }
            data.Aliases.Add(clean);
            return true;
        }
    }

    public bool RemoveAlias(string alias)
    {
        string text = (alias ?? "").Trim();
        lock (gate) return data.Aliases.RemoveAll(a => string.Equals(a.Alias, text, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    public string? ResolveAlias(string alias)
    {
        string text = (alias ?? "").Trim();
        if (text.Length == 0) return null;
        lock (gate) return data.Aliases.FirstOrDefault(a => string.Equals(a.Alias, text, StringComparison.OrdinalIgnoreCase))?.CommandId;
    }

    public void Load()
    {
        PalettePersonalizationData next;
        try
        {
            next = File.Exists(path)
                ? PalettePersonalizationData.Sanitize(
                    JsonSerializer.Deserialize<PalettePersonalizationData>(File.ReadAllText(path), JsonStore.Options),
                    includeSessionPins: false, rejectInvalid: false)
                : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        { next = new(); }
        lock (gate) data = next;
    }

    public async Task SaveAsync()
    {
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            PalettePersonalizationData snapshot;
            lock (gate) snapshot = PalettePersonalizationData.Sanitize(data, includeSessionPins: false, rejectInvalid: false);
            string json = JsonSerializer.Serialize(snapshot, JsonStore.Options);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json).ConfigureAwait(false);
            File.Move(tmp, path, true);
        }
        finally { writer.Release(); }
    }
}

/// <summary>
/// Search-side adapter: promotes pins on an empty Commands query and an exactly typed alias even when the
/// normal fuzzy query would not return its command. The App supplies the two resolvers; an unresolvable
/// pin or alias is ignored, so removed apps/workspaces leave harmless entries behind.
/// </summary>
public sealed class PalettePersonalization(PalettePersonalizationStore store)
{
    public PalettePersonalizationStore Store => store;
    public Func<PalettePin, CommandItem?> ResolvePin { get; set; } = _ => null;
    public Func<string, CommandItem?> ResolveCommand { get; set; } = _ => null;

    public IReadOnlyList<CommandItem> PinnedItems()
    {
        var result = new List<CommandItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pin in store.Pins)
        {
            if (!seen.Add(pin.Id)) continue;
            CommandItem? item;
            try { item = ResolvePin(pin); } catch { item = null; }
            if (item is not null) result.Add(item);
        }
        return result;
    }

    public CommandItem? ResolveAliasItem(string query)
    {
        string text = (query ?? "").Trim();
        if (text.Length == 0) return null;
        string? id = store.ResolveAlias(text);
        if (string.IsNullOrEmpty(id)) return null;
        try { return ResolveCommand(id); } catch { return null; }
    }

    /// <summary>
    /// Re-applies pin/alias promotion after another merge (for example a streaming batch merge).
    /// Pinned and exact-alias rows are put back at the front, and are re-added if a later merge or
    /// result cap dropped them: grouping (for example a Bookmark below an Action) never demotes them.
    /// </summary>
    public IReadOnlyList<CommandMatch> Promote(IReadOnlyList<CommandMatch> matches, string query, PaletteMode mode)
    {
        if (mode != PaletteMode.Commands) return matches;
        string text = (query ?? "").Trim();
        if (text.Length > 0)
        {
            var target = ResolveAliasItem(text);
            if (target is null) return matches;
            var result = new List<CommandMatch>(matches.Count + 1) { new(target, 1_000_000, []) };
            foreach (var match in matches) if (match.Item.Id != target.Id) result.Add(match);
            return LimitResults(result);
        }
        var pinned = PinnedItems();
        if (pinned.Count == 0) return matches;
        var byId = new Dictionary<string, CommandMatch>(StringComparer.Ordinal);
        foreach (var match in matches) byId.TryAdd(match.Item.Id, match);
        var promoted = new List<CommandMatch>(Math.Max(matches.Count, pinned.Count));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < pinned.Count; i++)
        {
            var item = pinned[i];
            if (!seen.Add(item.Id)) continue;
            promoted.Add(byId.TryGetValue(item.Id, out var match)
                ? match with { Score = Math.Max(match.Score, 900_000 - i) }
                : new(item, 900_000 - i, []));
        }
        foreach (var match in matches) if (seen.Add(match.Item.Id)) promoted.Add(match);
        return LimitResults(promoted);
    }

    private static IReadOnlyList<CommandMatch> LimitResults(List<CommandMatch> rows)
    {
        if (rows.Count <= 80) return rows;
        var first = rows.Take(80).ToArray();
        var fallback = rows.LastOrDefault(m => m.Item.Kind == CommandKind.Ai || m.Score == WebSearch.FallbackScore);
        if (fallback is not null && !first.Any(m => m.Item.Id == fallback.Item.Id)) first[79] = fallback;
        return first;
    }
}
