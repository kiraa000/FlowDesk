using System.Text.Json;

namespace FlowDesk.Core.Palette;

public sealed record PaletteUsage(int Count, DateTimeOffset LastUsed);
public sealed class PaletteUsageStore(string path, int capacity = 256)
{
    private readonly object gate = new();
    private readonly SemaphoreSlim writer = new(1, 1);
    private Dictionary<string, PaletteUsage> entries = [];
    private const string RunPrefix = "run-history:";
    private const string PickPrefix = "pick:";
    public const int MaxPicks = 200, MaxPickQueryLength = 200;
    public IReadOnlyList<string> RunHistory()
    {
        lock (gate) return entries.Where(p => p.Key.StartsWith(RunPrefix, StringComparison.Ordinal))
            .OrderByDescending(p => p.Value.LastUsed).Take(20).Select(p => p.Key[RunPrefix.Length..]).ToArray();
    }
    public void RecordRun(string line, DateTimeOffset now)
    {
        lock (gate)
        {
            if (RunLineParser.Parse(line) is not { } parsed) return;
            entries[RunPrefix + parsed.Original] = new(1, now);
            foreach (var key in entries.Where(p => p.Key.StartsWith(RunPrefix, StringComparison.Ordinal)).OrderByDescending(p => p.Value.LastUsed).Skip(20).Select(p => p.Key).ToArray()) entries.Remove(key);
        }
    }
    public void DeleteRun(string line) { lock (gate) entries.Remove(RunPrefix + line); }
    public void ClearRunHistory()
    {
        lock (gate) foreach (string key in entries.Keys.Where(k => k.StartsWith(RunPrefix, StringComparison.Ordinal)).ToArray()) entries.Remove(key);
    }
    public PaletteUsage Get(string id) { lock (gate) return entries.GetValueOrDefault(id) ?? new(0, DateTimeOffset.MinValue); }
    public double Boost(string id) => Math.Min(40, Math.Log2(1.0 + Get(id).Count) * 6);

    /// <summary>Per-search memory: the result picked for this exact text (case and spacing ignored) in this mode.</summary>
    public void RecordPick(PaletteMode mode, string? query, string id, DateTimeOffset now)
    {
        if (PickKey(mode, query) is not { } prefix || string.IsNullOrEmpty(id) || id.Length > 512) return;
        lock (gate)
        {
            string key = prefix + id;
            var old = entries.GetValueOrDefault(key);
            entries[key] = new(Math.Min(1_000_000, (old?.Count ?? 0) + 1), now);
            entries = Trim(entries);
        }
    }

    /// <summary>
    /// The result picked for this text. An exact text wins; otherwise the latest pick whose saved text starts with
    /// what was typed (3+ characters) or is one typo away ("dispaly", "dsipl" find the pick saved for "display").
    /// </summary>
    public string? Remembered(PaletteMode mode, string? query)
    {
        if (PickKey(mode, query) is not { } prefix) return null;
        string modePrefix = PickPrefix + mode + ":";
        string typed = prefix[modePrefix.Length..^1];
        int allowed = FuzzyText.Allowed(typed.Length);
        lock (gate)
        {
            string? exact = null, near = null; DateTimeOffset exactWhen = DateTimeOffset.MinValue, nearWhen = DateTimeOffset.MinValue;
            foreach (var (key, value) in entries)
            {
                if (!key.StartsWith(modePrefix, StringComparison.Ordinal)) continue;
                int split = key.IndexOf('\u001F', modePrefix.Length);
                if (split < 0) continue;
                string saved = key[modePrefix.Length..split], id = key[(split + 1)..];
                if (saved == typed) { if (value.LastUsed > exactWhen) { exact = id; exactWhen = value.LastUsed; } continue; }
                if (value.LastUsed <= nearWhen || !Near(typed, saved, allowed)) continue;
                near = id; nearWhen = value.LastUsed;
            }
            return exact ?? near;
        }
    }

    /// <summary>Forgets every remembered pick; frequency counts and run history stay.</summary>
    public int ClearPicks()
    {
        lock (gate)
        {
            string[] keys = entries.Keys.Where(IsPick).ToArray();
            foreach (string key in keys) entries.Remove(key);
            return keys.Length;
        }
    }

    private static bool Near(string typed, string saved, int allowed)
    {
        if (typed.Length >= 3 && saved.StartsWith(typed, StringComparison.Ordinal)) return true;
        if (allowed == 0) return false;
        if (FuzzyText.Distance(typed, saved, allowed) <= allowed) return true;
        // A typo in a text that is not typed out yet: compare with the start of the saved text.
        return saved.Length > typed.Length && FuzzyText.Distance(typed, saved[..typed.Length], allowed) <= allowed;
    }

    private static string? PickKey(PaletteMode mode, string? query)
    {
        string text = string.Join(' ', (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        if (text.Length == 0 || text.Length > MaxPickQueryLength || text.Contains('\u001F')) return null;
        return PickPrefix + mode + ":" + text + "\u001F";
    }
    private static bool IsPick(string key) => key.StartsWith(PickPrefix, StringComparison.Ordinal);
    public void Load()
    {
        Dictionary<string, PaletteUsage> next;
        try
        {
            next = Trim((JsonSerializer.Deserialize<Dictionary<string, PaletteUsage>>(File.ReadAllText(path)) ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value is not null && p.Value.Count > 0)
                .ToDictionary(p => p.Key, p => p.Value with { Count = Math.Min(1_000_000, p.Value.Count) }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { next = []; }
        lock (gate) entries = next;
    }
    public void Record(string id, DateTimeOffset now)
    {
        lock (gate)
        {
            var old = entries.GetValueOrDefault(id);
            entries[id] = new(Math.Min(1_000_000, (old?.Count ?? 0) + 1), now);
            entries = Trim(entries);
        }
    }
    private Dictionary<string, PaletteUsage> Trim(Dictionary<string, PaletteUsage> values) => values
        .Where(p => !p.Key.StartsWith(RunPrefix, StringComparison.Ordinal) && !IsPick(p.Key)).OrderByDescending(p => p.Value.LastUsed).Take(Math.Max(1, capacity))
        .Concat(values.Where(p => p.Key.StartsWith(RunPrefix, StringComparison.Ordinal)).OrderByDescending(p => p.Value.LastUsed).Take(20))
        .Concat(values.Where(p => IsPick(p.Key)).OrderByDescending(p => p.Value.LastUsed).Take(MaxPicks)).ToDictionary();
    public async Task SaveAsync()
    {
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            string json; lock (gate) json = JsonSerializer.Serialize(entries);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json).ConfigureAwait(false);
            File.Move(tmp, path, true);
        }
        finally { writer.Release(); }
    }
}
