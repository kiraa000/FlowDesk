namespace FlowDesk.Core.Model;

public enum ZonePreset { Full, Halves, Thirds, MainSide, Grid }

public sealed record ZoneRef(int DesktopIndex, string MonitorStableId, ZonePreset Preset, int ZoneIndex, int Slot = 0);

public sealed class MonitorPlan
{
    public string MonitorStableId { get; set; } = "";
    public string MonitorName { get; set; } = "";
    // Null means layout first: apps cannot be assigned yet.
    public ZonePreset? Preset { get; set; }
    public MonitorPlan Clone() => (MonitorPlan)MemberwiseClone();
}

public sealed class DesktopPlan
{
    public int Index { get; set; }
    public List<MonitorPlan> Monitors { get; set; } = [];
    public DesktopPlan Clone() => new() { Index = Index, Monitors = Monitors.Select(m => m.Clone()).ToList() };
}

/// <summary>
/// Bounds for desktop indexes in stored and imported workspaces. A hand-edited or shared export must not
/// make a restore create dozens of desktops or move a window beyond a sane desktop number.
/// </summary>
public static class WorkspaceLimits
{
    /// <summary>Largest 0-based desktop a workspace may reference (twenty desktops).</summary>
    public const int MaxDesktopIndex = 19;

    /// <summary>Largest number of desktops one open may create, separate from the stored-index bound.</summary>
    public const int MaxCreatedDesktops = 8;

    /// <summary>Clamps persisted indexes and drops zones whose layout preset is unknown.</summary>
    public static void Sanitize(Workspace workspace)
    {
        workspace.Items ??= [];
        workspace.Desktops ??= [];
        foreach (var item in workspace.Items)
        {
            if (item?.Window is not { } window) continue;
            if (window.Zone is { } zone)
                window.Zone = Enum.IsDefined(zone.Preset)
                    ? zone with
                    {
                        DesktopIndex = Math.Clamp(zone.DesktopIndex, 0, MaxDesktopIndex),
                        ZoneIndex = Math.Max(0, zone.ZoneIndex),
                        Slot = Math.Max(0, zone.Slot),
                    }
                    : null;
        }
        foreach (var desktop in workspace.Desktops)
            if (desktop is not null) desktop.Index = Math.Clamp(desktop.Index, 0, MaxDesktopIndex);
    }
}
