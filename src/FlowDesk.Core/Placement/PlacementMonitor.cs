using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Placement;

/// <summary>Resolves a rule's monitor by stable id first, then by its saved index when that index still exists.</summary>
public static class PlacementMonitor
{
    public static IReadOnlyList<MonitorInfo> Ordered(IEnumerable<MonitorInfo> monitors) => monitors
        .OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)
        .ThenBy(m => m.Device, StringComparer.OrdinalIgnoreCase).ToList();

    public static string Identity(MonitorInfo monitor) =>
        string.IsNullOrWhiteSpace(monitor.StableId) ? monitor.Device : monitor.StableId.Trim();

    /// <summary>The monitor for a rule, or null when the saved id is gone AND the index no longer exists.</summary>
    public static MonitorInfo? Resolve(PlacementRule rule, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0) return null;
        var ordered = Ordered(monitors);
        if (!string.IsNullOrWhiteSpace(rule.MonitorId))
        {
            var byId = ordered.FirstOrDefault(m => string.Equals(Identity(m), rule.MonitorId!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byId is not null) return byId;
            // A recycled port/name is not another physical monitor: only the index may still identify it.
            if (rule.MonitorIndex < 0 || rule.MonitorIndex >= ordered.Count) return null;
            return ordered[rule.MonitorIndex];
        }
        return rule.MonitorIndex >= 0 && rule.MonitorIndex < ordered.Count ? ordered[rule.MonitorIndex] : null;
    }

    public static string Label(PlacementRule rule, IReadOnlyList<MonitorInfo> monitors)
    {
        var monitor = Resolve(rule, monitors);
        string number = $"Monitor {rule.MonitorIndex + 1}";
        if (monitor is null) return $"{number} (not connected)";
        string name = string.IsNullOrWhiteSpace(monitor.FriendlyName) ? "Display" : monitor.FriendlyName.Trim();
        return $"{number} ({name})";
    }
}
