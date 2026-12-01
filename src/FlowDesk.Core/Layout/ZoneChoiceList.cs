using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Layout;

/// <summary>One destination offered after choosing an app: a zone of this desktop, or the tray.</summary>
public sealed record ZoneChoice(string Label, string? MonitorStableId, int? ZoneIndex)
{
    public bool IsPlaced => MonitorStableId is not null && ZoneIndex is not null;
}

/// <summary>Zone destinations for the current desktop, named like the editor's automation names.</summary>
public static class ZoneChoiceList
{
    public const string NotPlacedLabel = "Not placed yet";

    public static IReadOnlyList<ZoneChoice> Build(Workspace workspace, int desktopIndex,
        IReadOnlyList<MonitorInfo> monitors)
    {
        var result = new List<ZoneChoice>();
        var desktop = workspace.Desktops.FirstOrDefault(d => d.Index == desktopIndex);
        foreach (var plan in desktop?.Monitors ?? [])
        {
            if (plan.Preset is not { } preset) continue;
            string label = Label(plan, monitors);
            for (int zone = 0; zone < ZoneGeometry.Count(preset); zone++)
                result.Add(new($"{label}, zone {zone + 1}", plan.MonitorStableId, zone));
        }
        result.Add(new(NotPlacedLabel, null, null));
        return result;
    }

    private static string Label(MonitorPlan plan, IReadOnlyList<MonitorInfo> monitors) =>
        monitors.FirstOrDefault(m => MonitorFold.Identity(m) == plan.MonitorStableId) is { } live
            ? MonitorFold.Label(live)
            : string.IsNullOrWhiteSpace(plan.MonitorName) ? plan.MonitorStableId : plan.MonitorName;
}
