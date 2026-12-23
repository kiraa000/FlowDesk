using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Layout;

/// <summary>Explicit editing operations. Merely opening an editor never migrates pixel positions.</summary>
public static class WorkspacePlanEditor
{
    /// <summary>The first desktop that has an app, or desktop 0 for a workspace without placed apps.</summary>
    public static int FirstUsedDesktop(Workspace workspace) => workspace.Items
        .Where(i => i.Window is not null).Select(i => i.Window!.Zone?.DesktopIndex ?? i.Window!.DesktopIndex ?? 0)
        .DefaultIfEmpty(0).Min();

    public static void SetPreset(Workspace workspace, int desktopIndex, MonitorInfo monitor, ZonePreset preset)
    {
        var desktop = workspace.Desktops.FirstOrDefault(d => d.Index == desktopIndex);
        if (desktop is null) { desktop = new() { Index = desktopIndex }; workspace.Desktops.Add(desktop); }
        string id = MonitorFold.Identity(monitor);
        var plan = desktop.Monitors.FirstOrDefault(m => m.MonitorStableId == id);
        if (plan is null) { plan = new() { MonitorStableId = id, MonitorName = monitor.FriendlyName }; desktop.Monitors.Add(plan); }
        plan.Preset = preset;
        var work = monitor.WorkArea.IsEmpty ? new PixelRect(0, 0, 1920, 1080) : monitor.WorkArea;
        // Zoned apps first (in their old visual order), then free windows on this monitor (legacy snap).
        var movers = workspace.Items.Where(i => i.Window is { } w &&
                     (w.Zone?.DesktopIndex ?? w.DesktopIndex ?? 0) == desktopIndex &&
                     (w.Zone?.MonitorStableId == id || (w.Zone is null &&
                         (w.MonitorStableId == id || w.MonitorDevice == monitor.Device))))
            .OrderBy(i => i.Window!.Zone is null ? 1 : 0)
            .ThenBy(i => i.Window!.Zone?.ZoneIndex ?? 0).ThenBy(i => i.Window!.Zone?.Slot ?? 0)
            .ToList();
        int count = ZoneGeometry.Count(preset);
        var used = new HashSet<int>();
        foreach (var item in movers)
        {
            var window = item.Window!;
            // Where the app is now on screen: its old zone's area, or its saved pixels for a free window.
            var from = window.Zone is { } old && old.ZoneIndex >= 0 && old.ZoneIndex < ZoneGeometry.Count(old.Preset)
                ? ZoneGeometry.Rect(old.Preset, old.ZoneIndex, work) : window.Rect;
            double Distance(int z)
            {
                var rect = ZoneGeometry.Rect(preset, z, work);
                double dx = rect.X + rect.Width / 2.0 - from.X - from.Width / 2.0;
                double dy = rect.Y + rect.Height / 2.0 - from.Y - from.Height / 2.0;
                return dx * dx + dy * dy;
            }
            // Nearest empty zone first, so a layout change spreads apps out instead of piling them up.
            var zones = Enumerable.Range(0, count).OrderBy(Distance).ToList();
            int target = zones.FirstOrDefault(z => !used.Contains(z), zones[0]);
            used.Add(target);
            Place(workspace, item, desktopIndex, id, target);
        }
    }

    /// <summary>
    /// The editor's drag/drop move. Dropping on the app's own zone does nothing. Dropping a zoned app on another
    /// zone of the same desktop swaps: the apps already there move to the dragged app's old zone. Anything else
    /// (from the tray, another desktop, a new app) goes on top of the target zone, so the zone shows what was
    /// just dropped.
    /// </summary>
    public static void Move(Workspace workspace, WorkspaceItem item, int desktopIndex, string monitorId, int zoneIndex)
    {
        var source = item.Window?.Zone;
        if (source is not null && source.DesktopIndex == desktopIndex && source.MonitorStableId == monitorId &&
            source.ZoneIndex == zoneIndex) return;
        var occupants = workspace.Items.Where(i => i.Id != item.Id && i.Window?.Zone is { } z &&
                z.DesktopIndex == desktopIndex && z.MonitorStableId == monitorId && z.ZoneIndex == zoneIndex)
            .OrderBy(i => i.Window!.Zone!.Slot).ToList();
        PlaceOnTop(workspace, item, desktopIndex, monitorId, zoneIndex);
        if (source is null || source.DesktopIndex != desktopIndex || occupants.Count == 0) return;
        var sourcePreset = workspace.Desktops.FirstOrDefault(d => d.Index == source.DesktopIndex)?.Monitors
            .FirstOrDefault(m => m.MonitorStableId == source.MonitorStableId)?.Preset;
        if (sourcePreset is null || source.ZoneIndex >= ZoneGeometry.Count(sourcePreset.Value)) return;
        foreach (var other in occupants) Place(workspace, other, source.DesktopIndex, source.MonitorStableId, source.ZoneIndex);
    }

    /// <summary>Places the item first in its zone (slot 0), above apps already there (renumbered 1..n; slots stay >= 0).</summary>
    public static void PlaceOnTop(Workspace workspace, WorkspaceItem item, int desktopIndex, string monitorId, int zoneIndex)
    {
        Place(workspace, item, desktopIndex, monitorId, zoneIndex);
        var others = workspace.Items.Where(i => i.Id != item.Id && i.Window?.Zone is { } z &&
                z.DesktopIndex == desktopIndex && z.MonitorStableId == monitorId && z.ZoneIndex == zoneIndex)
            .OrderBy(i => i.Window!.Zone!.Slot).ToList();
        item.Window!.Zone = item.Window.Zone! with { Slot = 0 };
        for (int n = 0; n < others.Count; n++) others[n].Window!.Zone = others[n].Window!.Zone! with { Slot = n + 1 };
    }

    /// <summary>
    /// Takes the item out of its zone. A saved position is kept, so it opens where it was ("Custom position");
    /// an item that never had a real position just loses its window plan.
    /// </summary>
    public static void Unplace(WorkspaceItem item)
    {
        if (item.Window is null) return;
        if (item.Window.Rect.IsEmpty) { item.Window = null; return; }
        item.Window.Zone = null;
    }

    public static void Place(Workspace workspace, WorkspaceItem item, int desktopIndex, string monitorId, int zoneIndex)
    {
        var preset = workspace.Desktops.FirstOrDefault(d => d.Index == desktopIndex)?.Monitors
            .FirstOrDefault(m => m.MonitorStableId == monitorId)?.Preset
            ?? throw new InvalidOperationException("Choose a layout first.");
        if (zoneIndex < 0 || zoneIndex >= ZoneGeometry.Count(preset)) throw new ArgumentOutOfRangeException(nameof(zoneIndex));
        int slot = workspace.Items.Where(i => i.Id != item.Id && i.Window?.Zone is { } z &&
                z.DesktopIndex == desktopIndex && z.MonitorStableId == monitorId && z.ZoneIndex == zoneIndex)
            .Select(i => i.Window!.Zone!.Slot).DefaultIfEmpty(-1).Max() + 1;
        item.Window ??= new();
        item.Window.Zone = new(desktopIndex, monitorId, preset, zoneIndex, slot);
        item.Window.DesktopIndex = desktopIndex;
        item.Window.DesktopId = null;
    }

    public static void FitCaptured(Workspace workspace, IReadOnlyList<MonitorInfo> monitors)
    {
        foreach (var group in workspace.Items.Where(i => i.Window is not null)
                     .GroupBy(i => (Desktop: i.Window!.DesktopIndex ?? 0, i.Window!.MonitorDevice)))
        {
            var monitor = monitors.FirstOrDefault(m => m.Device == group.Key.MonitorDevice);
            if (monitor is null) continue;
            // Fit is an explicit capture action, never called on loading a legacy workspace.
            var items = group.ToList();
            var fit = PresetFit.Best(items.Select(i => i.Window!.Rect).ToList(), monitor.WorkArea);
            var desktop = workspace.Desktops.FirstOrDefault(d => d.Index == group.Key.Desktop);
            if (desktop is null) { desktop = new() { Index = group.Key.Desktop }; workspace.Desktops.Add(desktop); }
            string id = MonitorFold.Identity(monitor);
            var plan = desktop.Monitors.FirstOrDefault(m => string.Equals(m.MonitorStableId, id, StringComparison.OrdinalIgnoreCase));
            if (plan is null) { plan = new() { MonitorStableId = id, MonitorName = monitor.FriendlyName }; desktop.Monitors.Add(plan); }
            plan.MonitorStableId = id;
            plan.Preset = fit.Preset;
            for (int i = 0; i < items.Count; i++)
                if (fit.Zones[i] is { } zone) Place(workspace, items[i], group.Key.Desktop, id, zone);
                // No preset zone fits: keep the captured pixel position so it restores exactly and shows as
                // "Custom position" in the tray instead of losing its saved window.
                else items[i].Window!.Zone = null;
        }
    }
}
