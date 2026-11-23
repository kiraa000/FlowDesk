using System.Text;

namespace FlowDesk.Core.Palette;

/// <summary>One symbol from the bundled Unicode/CLDR table. The symbol itself is the result text.</summary>
public sealed record EmojiEntry(string Symbol, string Name, IReadOnlyList<string> Keywords)
{
    /// <summary>Stable id derived from the code points, safe for an app to persist as a recent/pin id.</summary>
    public string Id => EmojiCatalog.IdFor(Symbol);
}

/// <summary>
/// Offline emoji and symbol search. The table is embedded as <c>FlowDesk.Core.Palette.UnicodeEmoji.tsv</c> and is
/// parsed only on the first lookup, so creating the catalog or an empty query costs nothing.
/// </summary>
public sealed class EmojiCatalog
{
    public const int MaxQueryLength = 64;
    public const int MaxResults = 50;
    private const string ResourceName = "FlowDesk.Core.Palette.UnicodeEmoji.tsv";

    private sealed record Indexed(EmojiEntry Entry, string Name, string[] NameWords, string[] KeywordWords);

    private static readonly Lazy<EmojiCatalog> shared = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly object gate = new();
    private readonly Func<IEnumerable<string>>? loader;
    private Indexed[] entries = [];
    private Dictionary<string, EmojiEntry> byId = new(StringComparer.Ordinal);
    private Dictionary<string, EmojiEntry> bySymbol = new(StringComparer.Ordinal);
    private Dictionary<string, EmojiEntry> byBaseSymbol = new(StringComparer.Ordinal);
    // Volatile publishes the arrays/dictionaries above to lock-free readers on the fast path.
    private volatile bool loaded;

    /// <summary>Shared lazy catalog used by the palette source.</summary>
    public static EmojiCatalog Shared => shared.Value;

    /// <summary>Loads the embedded table immediately. Prefer <see cref="Shared"/> so loading stays lazy.</summary>
    public EmojiCatalog() : this(null) { }

    internal EmojiCatalog(Func<IEnumerable<string>>? loader) => this.loader = loader ?? ReadEmbedded;

    public bool IsLoaded { get { lock (gate) return loaded; } }

    public int Count { get { EnsureLoaded(); return entries.Length; } }

    public EmojiEntry? Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        EnsureLoaded();
        return byId.GetValueOrDefault(id);
    }

    public bool TryGet(string symbol, out EmojiEntry entry)
    {
        entry = null!;
        if (string.IsNullOrEmpty(symbol)) return false;
        EnsureLoaded();
        return bySymbol.TryGetValue(symbol, out entry!) ||
            byBaseSymbol.TryGetValue(WithoutVariation(symbol), out entry!);
    }

    /// <summary>Name/keyword/symbol search, bounded by <paramref name="limit"/> and a fixed scan of the table.</summary>
    public IReadOnlyList<EmojiEntry> Search(string query, int limit = MaxResults)
    {
        if (limit <= 0) return [];
        query = (query ?? "").Trim();
        if (query.Length == 0 || query.Length > MaxQueryLength) return [];
        EnsureLoaded();
        if (bySymbol.TryGetValue(query, out var exact) ||
            byBaseSymbol.TryGetValue(WithoutVariation(query), out exact)) return [exact];

        string folded = Fold(query);
        if (folded.Length == 0) return [];
        string[] tokens = folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = new List<(Indexed Item, int Score, int Order)>();
        for (int index = 0; index < entries.Length; index++)
        {
            var item = entries[index];
            int score = 0;
            if (item.Name == folded) score = 9_000;
            else if (item.Name.StartsWith(folded, StringComparison.Ordinal)) score = 8_000;
            else if (item.Name.Contains(folded, StringComparison.Ordinal)) score = 7_000;
            else
            {
                // Keywords are whole tags; name words may be typed partially. Neither matches inside a word.
                bool allName = true, all = true;
                foreach (string token in tokens)
                {
                    bool inName = item.NameWords.Any(word => word.StartsWith(token, StringComparison.Ordinal));
                    bool inKeyword = item.KeywordWords.Contains(token, StringComparer.Ordinal);
                    if (!inName) allName = false;
                    if (!inName && !inKeyword) { all = false; break; }
                }
                if (all) score = (allName ? 6_000 : 4_000) + Math.Min(900, tokens.Length * 100);
            }
            if (score > 0) matches.Add((item, score, index));
            if (matches.Count >= 4_000) break; // hard bound even if the table grows
        }
        // Equal scores keep the bundled table's order, so "grinning face" stays ahead of "grinning cat".
        matches.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order));
        int take = Math.Min(Math.Min(limit, MaxResults), matches.Count);
        var result = new EmojiEntry[take];
        for (int i = 0; i < take; i++) result[i] = matches[i].Item.Entry;
        return result;
    }

    /// <summary>Stable, query-independent id: <c>emoji:</c> followed by uppercase code points joined by '-'.</summary>
    public static string IdFor(string symbol)
    {
        var id = new StringBuilder("emoji:");
        bool first = true;
        foreach (var rune in symbol.EnumerateRunes())
        {
            if (!first) id.Append('-');
            id.Append(rune.Value.ToString("X"));
            first = false;
        }
        return id.ToString();
    }

    private void EnsureLoaded()
    {
        if (loaded) return;
        lock (gate)
        {
            if (loaded) return;
            var next = new List<Indexed>();
            var ids = new Dictionary<string, EmojiEntry>(StringComparer.Ordinal);
            var symbols = new Dictionary<string, EmojiEntry>(StringComparer.Ordinal);
            var baseSymbols = new Dictionary<string, EmojiEntry>(StringComparer.Ordinal);
            foreach (string line in loader!())
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 2) continue;
                string symbol = parts[0];
                string name = parts[1].Trim();
                if (symbol.Length == 0 || name.Length == 0 || symbols.ContainsKey(symbol)) continue;
                string[] keywords = parts.Length > 2
                    ? parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : [];
                var entry = new EmojiEntry(symbol, name, keywords);
                string foldedName = Fold(name);
                var indexed = new Indexed(entry, foldedName, Words(foldedName), Words(Fold(string.Join(' ', keywords))));
                next.Add(indexed);
                ids.TryAdd(entry.Id, entry);
                symbols.Add(symbol, entry);
                baseSymbols.TryAdd(WithoutVariation(symbol), entry);
            }
            entries = [.. next];
            byId = ids;
            bySymbol = symbols;
            byBaseSymbol = baseSymbols;
            loaded = true;
        }
    }

    private static string WithoutVariation(string symbol) => symbol.Replace("\uFE0F", "").Replace("\uFE0E", "");

    private static string[] Words(string folded) => folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Fold(string value)
    {
        var text = new StringBuilder(value.Length);
        bool space = false;
        foreach (char c in value)
        {
            if (c is ':' or '_' or '-' || char.IsWhiteSpace(c))
            {
                if (!space && text.Length > 0) { text.Append(' '); space = true; }
                continue;
            }
            text.Append(char.ToLowerInvariant(c));
            space = false;
        }
        return text.ToString().TrimEnd();
    }

    private static IEnumerable<string> ReadEmbedded()
    {
        using var stream = typeof(EmojiCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded Unicode table '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static EmojiCatalog LoadEmbedded() => new(ReadEmbedded);
}
