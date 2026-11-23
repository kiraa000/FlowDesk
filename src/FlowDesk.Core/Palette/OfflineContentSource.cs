namespace FlowDesk.Core.Palette;

/// <summary>
/// Everything the palette needs from the App for offline content. The App owns persistence and only stores ids
/// such as <c>emoji:1F600</c>; Core never writes user data and never puts typed query text into an id.
/// </summary>
public sealed record OfflineContentCallbacks(
    Func<string, Task> Copy,
    Func<string, Task> Paste,
    Func<IReadOnlyList<string>> RecentIds,
    Func<IReadOnlyList<string>> PinnedIds,
    Func<string, Task> RecordRecent,
    Func<string, Task> TogglePinned);

/// <summary>
/// Palette source for the offline developer toolbox, colour conversion and emoji/symbol search. Querying only
/// builds inert rows; copy, paste, recent and pin callbacks run when a named action is invoked.
/// </summary>
public sealed class OfflineContentSource : ICommandSource
{
    public const int MaxQueryLength = 2_000;
    public const int MaxResults = 50;
    public const int PreviewLength = 200;
    private const double ToolScore = 20_000;
    private const double ColorScore = 19_000;
    private const double EmojiScore = 3_000;
    private const double MixedEmojiScore = -1;
    private const double DiscoveryScore = 2_000;
    private const int MixedEmojiLimit = 3;
    private const int EmojiOnlyLimit = 20;
    private const string EmojiPrefix = "emoji ";

    private readonly OfflineContentCallbacks callbacks;
    private readonly Func<EmojiCatalog> catalog;

    public OfflineContentSource(OfflineContentCallbacks callbacks, Func<EmojiCatalog>? catalog = null)
    {
        this.callbacks = callbacks ?? throw new ArgumentNullException(nameof(callbacks));
        this.catalog = catalog ?? (() => EmojiCatalog.Shared);
    }

    public string Name => "Offline tools";

    public IEnumerable<CommandMatch> Query(string query)
    {
        string raw = query ?? "";
        if (raw.Length > MaxQueryLength) yield break;
        string text = raw.Trim();
        if (text.Length == 0)
        {
            IReadOnlyList<string> pinned = Snapshot(callbacks.PinnedIds);
            IReadOnlyList<string> recent = Snapshot(callbacks.RecentIds);
            foreach (var row in HistoryRows(pinned, recent).Take(MaxResults)) yield return row;
            yield break;
        }

        // A leading "emoji " or ":" switches the whole palette query to emoji names/keywords only.
        if (TryEmojiQuery(text, out string emojiText))
        {
            var pinnedIds = new HashSet<string>(Snapshot(callbacks.PinnedIds), StringComparer.Ordinal);
            var only = catalog().Search(emojiText, EmojiOnlyLimit);
            for (int i = 0; i < only.Count; i++)
                yield return EmojiRow(only[i], pinnedIds.Contains(only[i].Id), EmojiScore - i);
            yield break;
        }

        // Tools take the raw query: only the prefix may trim, so the argument keeps the user's trailing whitespace.
        var invocation = DeveloperToolbox.Match(raw);
        if (invocation is not null)
        {
            yield return ToolRow(DeveloperToolbox.Run(invocation), ToolScore);
            yield break;
        }

        if (TryColorInput(text, out string colorText))
        {
            if (ColorConverter.TryConvert(colorText, out var formats, out string? colorError) && formats is not null)
                foreach (var row in ColorRows(formats)) yield return row;
            else
                yield return ErrorRow("color:error", "Colour not understood", colorError ?? "Enter a colour value.", ColorScore);
            yield break;
        }

        var definitions = DeveloperToolbox.Discover(text);
        foreach (var definition in definitions) yield return DiscoveryRow(definition);
        if (definitions.Count >= 8) yield break;

        var emoji = catalog().Search(text, MixedEmojiLimit);
        if (emoji.Count == 0) yield break;
        var emojiPinned = new HashSet<string>(Snapshot(callbacks.PinnedIds), StringComparer.Ordinal);
        for (int i = 0; i < emoji.Count; i++)
            yield return EmojiRow(emoji[i], emojiPinned.Contains(emoji[i].Id), MixedEmojiScore - i);
    }

    /// <summary>True for the documented emoji-only query forms; the rest of the text is the search query.</summary>
    public static bool TryEmojiQuery(string? text, out string query)
    {
        string trimmed = (text ?? "").Trim();
        if (trimmed.StartsWith(EmojiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            query = trimmed[EmojiPrefix.Length..].Trim();
            return true;
        }
        if (trimmed.Length > 1 && trimmed[0] == ':')
        {
            query = trimmed[1..].Trim();
            return true;
        }
        query = trimmed;
        return false;
    }

    private IEnumerable<CommandMatch> HistoryRows(IReadOnlyList<string> pinned, IReadOnlyList<string> recent)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (string id in pinned)
        {
            if (!seen.Add(id)) continue;
            if (catalog().Find(id) is { } entry) yield return EmojiRow(entry, pinned: true, 9_000 - index++, recordUsage: true);
        }
        foreach (string id in recent)
        {
            if (!seen.Add(id)) continue;
            if (catalog().Find(id) is { } entry) yield return EmojiRow(entry, pinned: false, 8_000 - index++, recordUsage: true);
        }
    }

    private CommandMatch EmojiRow(EmojiEntry entry, bool pinned, double score, bool recordUsage = false)
    {
        var actions = new List<PaletteAction>
        {
            new("Paste", () => UseEmojiAsync(entry, paste: true), "\uE77F", "Enter"),
            new("Copy", () => UseEmojiAsync(entry, paste: false), "\uE8C8", "Ctrl+Enter"),
            new(pinned ? "Unpin" : "Pin", () => TogglePinAsync(entry.Id), "\uE840", KeepsPaletteOpen: true)
        };
        return new(new(entry.Id, entry.Symbol + " " + entry.Name, entry.Name, CommandKind.Action, "\uE76E",
            actions[0].Run, Synonyms: entry.Name + " " + string.Join(' ', entry.Keywords), ActionHint: "Paste",
            RecordUsage: recordUsage, NamedActions: actions), score, []);
    }

    private CommandMatch ToolRow(ToolOutput output, double score)
    {
        if (!output.Succeeded)
            return ErrorRow("tool:" + output.ToolId + ":error", output.Error ?? "Invalid input", "Fix the input and try again.", score);
        var actions = new List<PaletteAction> { new("Copy", () => CopyAsync(output.Value), "\uE8C8", "Enter") };
        foreach (var line in output.Details)
            actions.Add(new("Copy " + line.Label, () => CopyAsync(line.Value), "\uE8C8"));
        string preview = Preview(output.Value);
        string title = preview.Length > 0 ? preview : output.Title;
        string subtitle = output.Summary.Length > 0 ? output.Title + " · " + output.Summary : output.Title;
        return new(new("tool:" + output.ToolId, title, subtitle, CommandKind.Action, "\uE8A5", actions[0].Run,
            ActionHint: "Copy", RecordUsage: false, NamedActions: actions), score, []);
    }

    /// <summary>One-line preview of a tool result: newlines flattened and bounded for a row title.</summary>
    private static string Preview(string value)
    {
        string text = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        int length = Math.Min(text.Length, PreviewLength);
        if (length < text.Length && length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return length < text.Length ? text[..length] + "…" : text;
    }

    private IEnumerable<CommandMatch> ColorRows(ColorFormats formats)
    {
        yield return ColorRow(formats, 0);
        yield return ColorRow(formats, 1);
        yield return ColorRow(formats, 2);
    }

    private CommandMatch ColorRow(ColorFormats formats, int primary)
    {
        string[] values = [formats.Hex, formats.Rgb, formats.Hsl];
        string[] names = ["hex", "rgb", "hsl"];
        var actions = new List<PaletteAction>();
        Add(primary);
        for (int i = 0; i < values.Length; i++) if (i != primary) Add(i);
        string value = values[primary];
        string detail = string.Join(" · ", values.Where((_, index) => index != primary));
        return new(new("color:" + names[primary], value, detail, CommandKind.Action, "\uE790",
            () => CopyAsync(value), Synonyms: formats.Rgb + " " + formats.Hsl, ActionHint: "Copy",
            RecordUsage: false, NamedActions: actions), ColorScore - primary, []);

        void Add(int index)
        {
            string candidate = values[index];
            // The first action is always Enter, so it copies the same format the row is named after.
            bool enter = actions.Count == 0;
            actions.Add(new("Copy " + names[index], () => CopyAsync(candidate), "\uE8C8", enter ? "Enter" : null));
        }
    }

    private CommandMatch DiscoveryRow(ToolDefinition definition) => new(new("tool-help:" + definition.Id,
        definition.Name, "Type " + definition.Example + " · " + definition.Usage, CommandKind.Action, "\uE8F1",
        () => Task.CompletedTask, ActionHint: "Type an argument", RecordUsage: false, NamedActions: []), DiscoveryScore, []);

    private static CommandMatch ErrorRow(string id, string title, string subtitle, double score = 1) =>
        new(new(id, title, subtitle, CommandKind.Action, "\uE783", () => Task.CompletedTask, RecordUsage: false, NamedActions: []),
            score, []);

    private static bool TryColorInput(string query, out string colorText)
    {
        colorText = query;
        string[] prefixes = ["colour ", "color ", "clr "];
        foreach (string prefix in prefixes)
        {
            if (!query.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            colorText = query[prefix.Length..].Trim();
            return true;
        }
        return query.StartsWith('#') || query.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) ||
            query.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) ||
            query.StartsWith("hsl(", StringComparison.OrdinalIgnoreCase) ||
            query.StartsWith("hsla(", StringComparison.OrdinalIgnoreCase);
    }

    private Task CopyAsync(string text) => callbacks.Copy(text);

    private async Task UseEmojiAsync(EmojiEntry entry, bool paste)
    {
        await (paste ? callbacks.Paste(entry.Symbol) : callbacks.Copy(entry.Symbol)).ConfigureAwait(false);
        await callbacks.RecordRecent(entry.Id).ConfigureAwait(false);
    }

    private Task TogglePinAsync(string id) => callbacks.TogglePinned(id);

    private static IReadOnlyList<string> Snapshot(Func<IReadOnlyList<string>> callback)
    {
        try { return callback() ?? []; }
        catch { return []; }
    }
}
