using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Layout;

/// <summary>Explicit editing operations. Merely opening an editor never migrates pixel positions.</summary>
public static class WorkspacePlanEditor
{
    public static void SetPreset(Workspace workspace, int desktopIndex, MonitorInfo monitor, ZonePreset preset)
    {
        var desktop = workspace.Desktops.FirstOrDefault(d => d.Index == desktopIndex);
        if (desktop is null) { desktop = new() { Index = desktopIndex }; workspace.Desktops.Add(desktop); }
        string id = MonitorFold.Identity(monitor);
        var plan = desktop.Monitors.FirstOrDefault(m => m.MonitorStableId == id);
        if (plan is null) { plan = new() { MonitorStableId = id, MonitorName = monitor.FriendlyName }; desktop.Monitors.Add(plan); }
        plan.Preset = preset;
        foreach (var item in workspace.Items.Where(i => i.Window is { } w &&
                     (w.Zone?.DesktopIndex ?? w.DesktopIndex ?? 0) == desktopIndex &&
                     (w.Zone?.MonitorStableId == id || (w.Zone is null &&
                         (w.MonitorStableId == id || w.MonitorDevice == monitor.Device)))))
        {
            var window = item.Window!;
            int nearest = Enumerable.Range(0, ZoneGeometry.Count(preset)).OrderBy(z =>
            {
                var rect = ZoneGeometry.Rect(preset, z, monitor.WorkArea);
                double dx = rect.X + rect.Width / 2.0 - window.Rect.X - window.Rect.Width / 2.0;
                double dy = rect.Y + rect.Height / 2.0 - window.Rect.Y - window.Rect.Height / 2.0;
                return dx * dx + dy * dy;
            }).First();
            if (window.Zone is { } old) nearest = Math.Min(old.ZoneIndex, ZoneGeometry.Count(preset) - 1);
            Place(workspace, item, desktopIndex, id, nearest);
        }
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
