namespace FlowDesk.Core.Palette;

/// <summary>
/// Session-only result memory for the few pins whose live payload cannot be rebuilt from a stable
/// locator (clipboard text, calculator/web/help/AI rows and parameterized custom commands). It holds
/// the original <see cref="CommandItem"/> so its delegates stay valid for this session only. Nothing
/// here is ever serialized, exported or written to disk; callers remove entries on unpin, on a privacy
/// clear/delete and when the owning service is disposed.
/// </summary>
public sealed class PaletteSessionPins
{
    /// <summary>Matches the shared palette pin budget; the holder never grows past it.</summary>
    public const int MaxEntries = PalettePersonalizationData.MaxPins;

    private readonly object gate = new();
    private readonly Dictionary<string, CommandItem> entries = new(StringComparer.Ordinal);

    public int Count { get { lock (gate) return entries.Count; } }

    /// <summary>Stores the live item by id. Updating an existing id never consumes another slot.</summary>
    public bool Remember(CommandItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (gate)
        {
            if (!entries.ContainsKey(item.Id) && entries.Count >= MaxEntries) return false;
            entries[item.Id] = item;
            return true;
        }
    }

    /// <summary>Thread-safe lookup for background search threads; returns the exact live item.</summary>
    public CommandItem? Find(string id)
    {
        if (id is null) return null;
        lock (gate) return entries.TryGetValue(id, out var item) ? item : null;
    }

    public bool Remove(string id)
    {
        if (id is null) return false;
        lock (gate) return entries.Remove(id);
    }

    /// <summary>Drops every entry whose item matches; used for by-kind privacy clears.</summary>
    public int RemoveWhere(Func<CommandItem, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        lock (gate)
        {
            var remove = entries.Values.Where(predicate).Select(item => item.Id).ToArray();
            foreach (string id in remove) entries.Remove(id);
            return remove.Length;
        }
    }

    public void Clear()
    {
        lock (gate) entries.Clear();
    }
}
