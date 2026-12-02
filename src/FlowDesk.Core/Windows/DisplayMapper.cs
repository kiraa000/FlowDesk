using FlowDesk.Core.Model;

namespace FlowDesk.Core.Windows;

/// <summary>
/// Maps saved window rectangles onto the monitors that exist now. Pure functions:
/// the display setup may have changed (monitor unplugged, resolution or scaling changed).
/// </summary>
public static class DisplayMapper
{
    /// <summary>Picks the current monitor a saved window belongs to, or null when no monitors are known.</summary>
    public static MonitorInfo? ResolveTargetMonitor(SavedWindow saved, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0) return null;

        // Same monitor, same geometry: prefer stable hardware identity, then exact device+geometry, then device/overlap.
        var stable = string.IsNullOrWhiteSpace(saved.MonitorStableId) ? null : monitors.FirstOrDefault(m =>
            string.Equals(m.StableId, saved.MonitorStableId, StringComparison.OrdinalIgnoreCase));
        var same = monitors.FirstOrDefault(m => string.Equals(m.Device, saved.MonitorDevice, StringComparison.OrdinalIgnoreCase)
            && m.Bounds == saved.MonitorBounds && m.WorkArea == saved.MonitorWorkArea);

        return stable ?? same ?? monitors.FirstOrDefault(m => string.Equals(m.Device, saved.MonitorDevice, StringComparison.OrdinalIgnoreCase))
            ?? BestOverlap(saved.Rect, monitors)
            ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    /// <summary>Where a saved window should go on the current displays (outer rect, screen pixels).</summary>
    public static PixelRect Map(SavedWindow saved, IReadOnlyList<MonitorInfo> monitors)
    {
        var target = ResolveTargetMonitor(saved, monitors);
        if (target is null) return saved.Rect;
        if (target.Bounds == saved.MonitorBounds && target.WorkArea == saved.MonitorWorkArea)
            return KeepVisible(saved.Rect, target.WorkArea);
        var from = saved.MonitorWorkArea.IsEmpty ? target.WorkArea : saved.MonitorWorkArea;
        return KeepVisible(Relocate(saved.Rect, from, target.WorkArea, saved.MonitorDpi, target.Dpi), target.WorkArea);
    }

    /// <summary>
    /// Moves a window to a different work area the way a person expects: it keeps its real size (corrected for
    /// a DPI change) and its relative place on the screen. Only a side that spans nearly the whole work area
    /// (a maximized-looking window) or that sits on snap lines (a snapped window) stretches with the screen.
    /// </summary>
    public static PixelRect Relocate(PixelRect r, PixelRect from, PixelRect to, int fromDpi = 0, int toDpi = 0)
    {
        double size = fromDpi > 0 && toDpi > 0 ? (double)toDpi / fromDpi : 1;
        (int Pos, int Len) Axis(int pos, int len, int fromPos, int fromLen, int toPos, int toLen)
        {
            if (fromLen <= 0 || toLen <= 0) return (toPos, Math.Max(1, len));
            double scale = (double)toLen / fromLen;
            if (len >= fromLen * 0.9 || Snapped((pos - fromPos) / (double)fromLen, (pos + len - fromPos) / (double)fromLen))
                return (toPos + (int)Math.Round((pos - fromPos) * scale), Math.Max(1, (int)Math.Round(len * scale)));
            int newLen = Math.Max(1, (int)Math.Round(len * size));
            double center = (pos + len / 2.0 - fromPos) / fromLen;
            return (toPos + (int)Math.Round(center * toLen - newLen / 2.0), newLen);
        }
        var (x, w) = Axis(r.X, r.Width, from.X, from.Width, to.X, to.Width);
        var (y, h) = Axis(r.Y, r.Height, from.Y, from.Height, to.Y, to.Height);
        return new PixelRect(x, y, w, h);
    }

    /// <summary>
    /// True when both edges sit on a snap line (halves, thirds, quarters) and the window spans at least a
    /// quarter: a snapped or tiled window, which should keep its share of the screen.
    /// </summary>
    private static bool Snapped(double start, double end)
    {
        static bool OnLine(double f) => new[] { 2, 3, 4 }.Any(n => Math.Abs(f * n - Math.Round(f * n)) <= 0.03 * n);
        return end - start >= 0.24 && OnLine(start) && OnLine(end);
    }

    /// <summary>The monitor a rect mostly lies on (null if it lies on none).</summary>
    public static MonitorInfo? BestOverlap(PixelRect r, IReadOnlyList<MonitorInfo> monitors)
    {
        MonitorInfo? best = null;
        long bestArea = 0;
        foreach (var m in monitors)
        {
            long a = r.Intersect(m.Bounds).Area;
            if (a > bestArea) { bestArea = a; best = m; }
        }
        return best;
    }

    public static PixelRect Scale(PixelRect r, PixelRect from, PixelRect to)
    {
        double sx = (double)to.Width / Math.Max(1, from.Width), sy = (double)to.Height / Math.Max(1, from.Height);
        return new PixelRect(
            to.X + (int)Math.Round((r.X - from.X) * sx),
            to.Y + (int)Math.Round((r.Y - from.Y) * sy),
            Math.Max(1, (int)Math.Round(r.Width * sx)),
            Math.Max(1, (int)Math.Round(r.Height * sy)));
    }

    /// <summary>
    /// Shrinks the rect to fit the work area (allowing small invisible borders to overhang)
    /// and moves it so the whole window is reachable, title bar included.
    /// </summary>
    public static PixelRect KeepVisible(PixelRect r, PixelRect work, int borderSlack = 16)
    {
        int maxW = work.Width + 2 * borderSlack, maxH = work.Height + borderSlack;
        int w = Math.Min(r.Width, maxW), h = Math.Min(r.Height, maxH);
        int x = Math.Clamp(r.X, work.X - borderSlack, work.Right + borderSlack - w);
        int y = Math.Clamp(r.Y, work.Y, Math.Max(work.Y, work.Bottom + borderSlack - h));
        return new PixelRect(x, y, w, h);
    }

    /// <summary>Converts a layout fraction of a work area into a VISIBLE-frame pixel rect.</summary>
    public static PixelRect FromFraction(FractionRect f, PixelRect work) => new(
        work.X + (int)Math.Round(f.X * work.Width),
        work.Y + (int)Math.Round(f.Y * work.Height),
        (int)Math.Round(f.W * work.Width),
        (int)Math.Round(f.H * work.Height));

    /// <summary>Adds a window's invisible borders so its VISIBLE frame lands exactly on <paramref name="visible"/>.</summary>
    public static PixelRect ToOuter(PixelRect visible, (int L, int T, int R, int B) b) =>
        new(visible.X - b.L, visible.Y - b.T, visible.Width + b.L + b.R, visible.Height + b.T + b.B);
}
