using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;
using FlowDesk.Core.Capture;

namespace FlowDesk.Core.Layout;

public enum LayoutPreset { TwoColumns = 0, PrimarySidebar = 1, Grid = 2, Full = 4, Thirds = 5 }

/// <summary>Layout maths in fractions of a work area (ported from the Blazor demo). Pure.</summary>
public static class LayoutEngine
{
    /// <summary>Gap between tiled windows and around the edge, as a fraction of the work area width.</summary>
    public const double Gap = 0.006;

    /// <summary>One rect per window, in order; the first window is the "primary".</summary>
    public static IReadOnlyList<FractionRect> Compute(LayoutPreset preset, int count, double aspect = 16.0 / 9)
    {
        if (count <= 0) return [];
        ZonePreset zonePreset = preset switch
        {
            LayoutPreset.TwoColumns => ZonePreset.Halves,
            LayoutPreset.PrimarySidebar => ZonePreset.MainSide,
            LayoutPreset.Grid => ZonePreset.Grid,
            LayoutPreset.Full => ZonePreset.Full,
            LayoutPreset.Thirds => ZonePreset.Thirds,
            _ => throw new ArgumentOutOfRangeException(nameof(preset)),
        };
        int zones = ZoneGeometry.Count(zonePreset);
        if (count <= zones)
        {
            var list = new List<FractionRect>(count);
            for (int i = 0; i < count; i++)
            {
                var rect = ZoneGeometry.Rect(zonePreset, i, new(0, 0, 10000, 10000));
                list.Add(new(rect.X / 10000.0, rect.Y / 10000.0, rect.Width / 10000.0, rect.Height / 10000.0));
            }
            return list;
        }
        // More windows than zones: never stack one exactly on another. The grid grows its rows/columns;
        // every other preset keeps its first zones and splits the last zone vertically among the extras.
        if (preset == LayoutPreset.Grid)
        {
            int columns = count <= 9 ? 3 : 4;
            int rows = (int)Math.Ceiling(count / (double)columns);
            var grid = new List<FractionRect>(count);
            for (int i = 0; i < count; i++)
                grid.Add(new((i % columns) / (double)columns, (i / columns) / (double)rows, 1.0 / columns, 1.0 / rows));
            return grid;
        }
        var result = new List<FractionRect>(count);
        for (int i = 0; i < zones - 1; i++)
        {
            var rect = ZoneGeometry.Rect(zonePreset, i, new(0, 0, 10000, 10000));
            result.Add(new(rect.X / 10000.0, rect.Y / 10000.0, rect.Width / 10000.0, rect.Height / 10000.0));
        }
        var last = ZoneGeometry.Rect(zonePreset, zones - 1, new(0, 0, 10000, 10000));
        double left = last.X / 10000.0, top = last.Y / 10000.0,
            width = last.Width / 10000.0, height = last.Height / 10000.0;
        int extra = count - (zones - 1);
        for (int i = 0; i < extra; i++)
            result.Add(new(left, top + height * i / extra, width, height / extra));
        return result;
    }
}

/// <summary>Arranges a workspace's open windows on one monitor using a preset.</summary>
public sealed class LayoutApplier(IWindowSystem windows)
{
    /// <summary>
    /// Places <paramref name="ordered"/> windows (first = primary) on the monitor <paramref name="monitorDevice"/>
    /// (null = the monitor holding the first window). Visible frames line up exactly; invisible borders are accounted for.
    /// </summary>
    public IReadOnlyList<(long Handle, PlaceOutcome Outcome)> Apply(LayoutPreset preset, IReadOnlyList<WindowInfo> ordered, string? monitorDevice = null)
    {
        // Workspace capture can see every desktop. Layouts remain local, including if a window
        // changed desktops after the UI refreshed its list. Unknown metadata preserves old behavior.
        ordered = ordered.Where(w => DesktopCaptureFilter.IsLocalForLayout(windows.Get(w.Handle) ?? w)).ToList();
        var monitors = windows.GetMonitors();
        if (ordered.Count == 0 || monitors.Count == 0) return [];
        var mon = monitors.FirstOrDefault(m => m.Device == (monitorDevice ?? ordered[0].MonitorDevice))
                  ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        var rects = LayoutEngine.Compute(preset, ordered.Count, (double)mon.WorkArea.Width / Math.Max(1, mon.WorkArea.Height));

        var results = new List<(long, PlaceOutcome)>();
        for (int i = 0; i < ordered.Count; i++)
        {
            var w = ordered[i];
            if (!DesktopCaptureFilter.IsLocalForLayout(windows.Get(w.Handle) ?? w))
            { results.Add((w.Handle, PlaceOutcome.Failed)); continue; }
            var visible = DisplayMapper.FromFraction(rects[i], mon.WorkArea);
            // Measure borders in the normal state; a maximized window reports none.
            if (w.Show != WindowShow.Normal) windows.Place(w.Handle, w.NormalRect, WindowShow.Normal);
            var outer = DisplayMapper.ToOuter(visible, windows.GetInvisibleBorders(w.Handle));
            results.Add((w.Handle, windows.Place(w.Handle, outer, WindowShow.Normal)));
        }
        // Primary on top, then the rest in order.
        for (int i = ordered.Count - 1; i >= 0; i--)
            if (DesktopCaptureFilter.IsLocalForLayout(windows.Get(ordered[i].Handle) ?? ordered[i]))
                windows.BringToFront(ordered[i].Handle);
        return results;
    }
}
