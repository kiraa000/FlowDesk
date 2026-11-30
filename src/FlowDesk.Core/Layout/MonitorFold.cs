using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Layout;

public sealed record FoldedZone(ZoneRef Source, MonitorInfo Monitor, ZonePreset Preset, int ZoneIndex);
public sealed record MonitorFoldResult(IReadOnlyList<FoldedZone> Zones, IReadOnlyList<string> Notes);

public static class MonitorFold
{
    public static string Identity(MonitorInfo monitor) => string.IsNullOrWhiteSpace(monitor.StableId) ? monitor.Device : monitor.StableId;

    /// <summary>Short user-facing monitor name: friendly model name, else the Windows device name.</summary>
    public static string Label(MonitorInfo monitor) =>
        string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.Device : monitor.FriendlyName.Trim();

    /// <summary>Retains connected monitors; folds missing monitors in zone/slot order without touching saved data.</summary>
    public static MonitorFoldResult Map(IReadOnlyList<DesktopPlan> plans, IReadOnlyList<MonitorInfo> liveMonitors,
        IReadOnlyList<ZoneRef> zones)
    {
        var result = new List<FoldedZone>();
        var notes = new List<string>();
        // Duplicate identities (clones/odd drivers) must not make restore fail: first monitor wins.
        var live = liveMonitors.DistinctBy(Identity).ToList();
        if (live.Count == 0) return new(result, ["No monitor is connected; saved zones could not be placed."]);
        foreach (var desktop in zones.GroupBy(z => z.DesktopIndex).OrderBy(g => g.Key))
        {
            var occupancy = new Dictionary<(string, int), int>();
            var presets = live.ToDictionary(Identity, m => plans.FirstOrDefault(d => d.Index == desktop.Key)?
                .Monitors.FirstOrDefault(p => string.Equals(p.MonitorStableId, Identity(m), StringComparison.OrdinalIgnoreCase))?.Preset ?? ZonePreset.Full);
            MonitorInfo? Find(string id) => live.FirstOrDefault(m => string.Equals(Identity(m), id, StringComparison.OrdinalIgnoreCase));
            void Add(ZoneRef zone, MonitorInfo monitor, ZonePreset preset, int index)
            {
                result.Add(new(zone, monitor, preset, index));
                var key = (Identity(monitor), index);
                occupancy[key] = occupancy.GetValueOrDefault(key) + 1;
            }
            foreach (var zone in desktop.Where(z => Find(z.MonitorStableId) is not null))
                Add(zone, Find(zone.MonitorStableId)!, zone.Preset, Math.Clamp(zone.ZoneIndex, 0, ZoneGeometry.Count(zone.Preset) - 1));
            foreach (var missing in desktop.Where(z => Find(z.MonitorStableId) is null).GroupBy(z => z.MonitorStableId))
            {
                var target = live.OrderByDescending(m => Enumerable.Range(0, ZoneGeometry.Count(presets[Identity(m)]))
                    .Count(i => !occupancy.ContainsKey((Identity(m), i)))).ThenByDescending(m => m.IsPrimary).First();
                var preset = presets[Identity(target)];
                var ordered = Enumerable.Range(0, ZoneGeometry.Count(preset)).OrderBy(i => occupancy.GetValueOrDefault((Identity(target), i))).ThenBy(i => i).ToArray();
                int n = 0;
                foreach (var zone in missing.OrderBy(z => z.ZoneIndex).ThenBy(z => z.Slot))
                    Add(zone, target, preset, ordered[n++ % ordered.Length]);
                string name = plans.FirstOrDefault(d => d.Index == desktop.Key)?.Monitors.FirstOrDefault(m => m.MonitorStableId == missing.Key)?.MonitorName ?? missing.Key;
                notes.Add($"{name} is not connected: {n} apps moved to {Label(target)}.");
            }
        }
        return new(result, notes);
    }
}
