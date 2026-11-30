using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Layout;

public sealed record MonitorFramePlacement(MonitorInfo Monitor, double Left, double Top, double Width, double Height);

public sealed record MonitorCanvasLayout(bool Compact, IReadOnlyList<MonitorFramePlacement> Frames)
{
    public double Height => Frames.Count == 0 ? 0 : Frames.Max(f => f.Top + f.Height);
}

/// <summary>Pure placement maths for the editor's monitor canvas. Frames never overlap and keep a 16 px gap;
/// when the minimum sizes would not fit, the frames are scaled down (the minimums shrink) before placing them.</summary>
public static class MonitorFrameLayout
{
    public const double Gap = 16;
    public const double MinWidth = 180;
    public const double MinHeight = 220;
    public const double MaxWidth = 520;
    public const double CompactBreakpoint = 820;

    public static MonitorCanvasLayout Arrange(IReadOnlyList<MonitorInfo> monitors, double availableWidth)
    {
        if (monitors.Count == 0) return new(false, []);
        double width = Math.Max(240, availableWidth);
        return width < CompactBreakpoint ? Stack(monitors, width) : Grid(monitors, width);
    }

    private static MonitorCanvasLayout Stack(IReadOnlyList<MonitorInfo> monitors, double width)
    {
        double frameWidth = Math.Min(width, MaxWidth);
        var frames = new List<MonitorFramePlacement>(monitors.Count);
        double y = 0;
        foreach (var monitor in Order(monitors))
        {
            double height = Math.Max(MinHeight, frameWidth * HeightRatio(monitor));
            frames.Add(new(monitor, 0, y, frameWidth, height));
            y += height + Gap;
        }
        return new(true, frames);
    }

    private static MonitorCanvasLayout Grid(IReadOnlyList<MonitorInfo> monitors, double width)
    {
        var ordered = Order(monitors).ToList();
        int left = ordered.Min(m => m.Bounds.X), right = ordered.Max(m => m.Bounds.Right);
        var columns = ordered.Select(m => m.Bounds.X).Distinct().OrderBy(x => x).ToList();
        var rows = ordered.Select(m => m.Bounds.Y).Distinct().OrderBy(y => y).ToList();
        double scale = Math.Min(MaxWidth / Math.Max(1.0, ordered.Max(m => m.Bounds.Width)),
            (width - Gap * Math.Max(0, columns.Count - 1)) / Math.Max(1, right - left));
        scale = Math.Max(0.05, scale);
        var sizes = ordered.Select(m =>
        {
            double w = Math.Max(MinWidth, m.Bounds.Width * scale);
            return (Monitor: m, Width: w, Height: Math.Max(MinHeight, w * HeightRatio(m)));
        }).ToList();
        var columnWidths = columns.Select(x => sizes.Where(s => s.Monitor.Bounds.X == x).Max(s => s.Width)).ToList();
        double usable = Math.Max(1, width - Gap * (columnWidths.Count - 1));
        double total = columnWidths.Sum();
        if (total > usable)
        {
            // Keep the gap and prevent min sizes from overlapping: shrink all frames proportionally.
            double factor = usable / total;
            sizes = sizes.Select(s => (s.Monitor, s.Width * factor, s.Height * factor)).ToList();
            columnWidths = columns.Select(x => sizes.Where(s => s.Monitor.Bounds.X == x).Max(s => s.Width)).ToList();
        }
        var rowHeights = rows.Select(y => sizes.Where(s => s.Monitor.Bounds.Y == y).Max(s => s.Height)).ToList();
        var columnLeft = new double[columns.Count]; double x0 = 0;
        for (int i = 0; i < columns.Count; i++) { columnLeft[i] = x0; x0 += columnWidths[i] + Gap; }
        var rowTop = new double[rows.Count]; double y0 = 0;
        for (int i = 0; i < rows.Count; i++) { rowTop[i] = y0; y0 += rowHeights[i] + Gap; }
        var frames = sizes.Select(s => new MonitorFramePlacement(s.Monitor,
            columnLeft[columns.IndexOf(s.Monitor.Bounds.X)], rowTop[rows.IndexOf(s.Monitor.Bounds.Y)], s.Width, s.Height)).ToList();
        return new(false, frames);
    }

    private static IEnumerable<MonitorInfo> Order(IReadOnlyList<MonitorInfo> monitors) =>
        monitors.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y);

    private static double HeightRatio(MonitorInfo monitor) => monitor.Bounds.Height / (double)Math.Max(1, monitor.Bounds.Width);
}
