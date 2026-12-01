namespace FlowDesk.Core.Palette;

/// <summary>Where the command palette opens. Active follows the window that had focus.</summary>
public enum PaletteMonitorMode { Active, Main, Pointer }

/// <summary>One monitor's virtual-screen bounds. The primary flag is the Windows "main display".</summary>
public readonly record struct PaletteMonitorRect(int X, int Y, int Width, int Height, bool IsPrimary)
{
    public bool Contains(double x, double y) =>
        x >= X && x < X + (double)Width && y >= Y && y < Y + (double)Height;
}

/// <summary>
/// Picks one monitor from the display list. Kept pure so the same rule is used for both the
/// initial palette placement and any future window that needs a monitor choice.
/// </summary>
public static class PaletteMonitorChoice
{
    public const int None = -1;

    /// <param name="monitors">Monitors in display order, as returned by EnumDisplayMonitors.</param>
    /// <param name="pointerX">Physical cursor x, only used by <see cref="PaletteMonitorMode.Pointer"/>.</param>
    /// <param name="pointerY">Physical cursor y, only used by <see cref="PaletteMonitorMode.Pointer"/>.</param>
    /// <param name="activeWindow">The last foreground window's bounds, when one was known.</param>
    public static int Pick(IReadOnlyList<PaletteMonitorRect> monitors, PaletteMonitorMode mode,
        int pointerX, int pointerY, PaletteRect? activeWindow = null)
    {
        if (monitors.Count == 0) return None;
        int primary = PrimaryIndex(monitors);
        return mode switch
        {
            PaletteMonitorMode.Main => primary,
            PaletteMonitorMode.Pointer => IndexAt(monitors, pointerX, pointerY, primary),
            // A missing/closed active-window rectangle keeps today's cursor fallback.
            PaletteMonitorMode.Active => activeWindow is { } window
                ? LargestOverlap(monitors, window, primary)
                : IndexAt(monitors, pointerX, pointerY, primary),
            _ => primary
        };
    }

    public static int PrimaryIndex(IReadOnlyList<PaletteMonitorRect> monitors)
    {
        for (int index = 0; index < monitors.Count; index++)
            if (monitors[index].IsPrimary) return index;
        return 0;
    }

    private static int IndexAt(IReadOnlyList<PaletteMonitorRect> monitors, double x, double y, int fallback)
    {
        for (int index = 0; index < monitors.Count; index++)
            if (monitors[index].Contains(x, y)) return index;
        return fallback;
    }

    private static int LargestOverlap(IReadOnlyList<PaletteMonitorRect> monitors, PaletteRect window, int fallback)
    {
        int best = None;
        long bestArea = 0;
        for (int index = 0; index < monitors.Count; index++)
        {
            long area = Overlap(monitors[index], window);
            if (area > bestArea) { bestArea = area; best = index; }
        }
        return best == None ? fallback : best;
    }

    private static long Overlap(PaletteMonitorRect monitor, PaletteRect window)
    {
        long left = Math.Max(monitor.X, window.X);
        long top = Math.Max(monitor.Y, window.Y);
        long right = Math.Min((long)monitor.X + monitor.Width, (long)window.X + window.Width);
        long bottom = Math.Min((long)monitor.Y + monitor.Height, (long)window.Y + window.Height);
        return right > left && bottom > top ? (right - left) * (bottom - top) : 0;
    }
}
