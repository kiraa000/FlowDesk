using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Docking;

/// <summary>One physical monitor as it appears in the current topology.</summary>
public sealed record MonitorSetEntry(string Identity, string DisplayName, PixelRect Bounds, bool IsPrimary);

/// <summary>
/// Identity of the connected monitor set. Two signatures match when they contain the same monitors; position,
/// resolution and primary changes are kept for display text only, so moving a monitor does not look like a dock.
/// </summary>
public sealed record MonitorSetSignature(IReadOnlyList<MonitorSetEntry> Monitors, string MatchKey, string DisplayText)
{
    public static MonitorSetSignature Empty { get; } = new([], "", "No monitors");

    public bool Matches(MonitorSetSignature? other) =>
        other is not null && MatchKey.Length > 0 && string.Equals(MatchKey, other.MatchKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>Builds the signature from a live monitor list in any order.</summary>
    public static MonitorSetSignature From(IEnumerable<MonitorInfo> monitors)
    {
        var source = monitors.ToArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<MonitorSetEntry>();
        foreach (var monitor in source.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)
                     .ThenBy(m => m.Device, StringComparer.OrdinalIgnoreCase))
        {
            string identity = Identity(monitor);
            if (identity.Length == 0 || !seen.Add(identity)) continue;
            entries.Add(new MonitorSetEntry(identity, "", monitor.Bounds, monitor.IsPrimary));
        }
        if (entries.Count == 0) return Empty;

        var names = NameEntries(entries, source);
        var result = new List<MonitorSetEntry>(entries.Count);
        for (int i = 0; i < entries.Count; i++) result.Add(entries[i] with { DisplayName = names[i] });

        // The match key is sorted; display keeps the physical left-to-right order.
        string matchKey = string.Join(";", result.Select(e => e.Identity).OrderBy(i => i, StringComparer.OrdinalIgnoreCase));
        string display = result.Count == 1
            ? $"1 monitor: {result[0].DisplayName}"
            : $"{result.Count} monitors: {string.Join(", ", result.Select(e => e.DisplayName))}";
        return new(result, matchKey, display);
    }

    /// <summary>Stable hardware id when the driver gives one; otherwise the adapter/target names.</summary>
    public static string Identity(MonitorInfo monitor)
    {
        if (!string.IsNullOrWhiteSpace(monitor.StableId)) return "id:" + monitor.StableId.Trim().ToLowerInvariant();
        string device = monitor.Device.Trim().ToLowerInvariant();
        string name = monitor.FriendlyName.Trim().ToLowerInvariant();
        return device.Length == 0 && name.Length == 0 ? "" : "gdi:" + device + "|" + name;
    }

    private static string[] NameEntries(IReadOnlyList<MonitorSetEntry> entries, IEnumerable<MonitorInfo> source)
    {
        // Match by identity so the calling order never changes the displayed order.
        var byIdentity = new Dictionary<string, MonitorInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in source) byIdentity.TryAdd(Identity(monitor), monitor);
        var baseNames = new List<string>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var monitor = byIdentity.GetValueOrDefault(entries[i].Identity);
            string name = monitor is null ? "" : monitor.FriendlyName.Trim();
            if (name.Length == 0) name = monitor?.IsInternal == true ? "Built-in display" : $"Display {i + 1}";
            baseNames.Add(name);
        }
        var counts = baseNames.GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return baseNames.Select(name =>
        {
            seen.TryGetValue(name, out int occurrence);
            seen[name] = ++occurrence;
            return counts[name] > 1 ? $"{name} ({occurrence})" : name;
        }).ToArray();
    }
}
