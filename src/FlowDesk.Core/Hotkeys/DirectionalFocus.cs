using FlowDesk.Core.Model;

namespace FlowDesk.Core.Hotkeys;

/// <summary>The four directions used by snapping and directional focus.</summary>
public enum WindowDirection { Left, Right, Up, Down }

/// <summary>
/// One top-level window as seen by the shortcut layer. Flags are supplied by the OS layer so the
/// filter and ranking below stay pure and testable without touching real windows.
/// </summary>
public sealed record FocusWindow(
    long Handle,
    PixelRect Rect,
    int ZIndex,
    bool IsVisible,
    bool IsCloaked,
    bool IsMinimized,
    string Title,
    string ClassName,
    bool IsToolWindow);

/// <summary>
/// Focus-candidate filter and ranking for directional focus (Alt+Shift+arrows) and Alt+Q.
/// Candidates arrive in EnumWindows order (front to back); ties keep that order.
/// </summary>
public static class DirectionalFocus
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    /// <summary>
    /// Tool windows and click-through overlays (WS_EX_LAYERED with WS_EX_TRANSPARENT: game, chat and
    /// screen-capture overlays). The user cannot click or move an overlay, so it must not pin an edge or take focus.
    /// </summary>
    public static bool IsHelperStyle(long exStyle) => (exStyle & 0x80) != 0 || (exStyle & 0x80020) == 0x80020;

    /// <summary>
    /// Usable windows: not the active one, visible, not DWM-cloaked (on the current desktop),
    /// not minimized, non-empty title, not a shell window, no WS_EX_TOOLWINDOW, non-zero size.
    /// </summary>
    public static IReadOnlyList<FocusWindow> Usable(IReadOnlyList<FocusWindow> windows, long activeHandle)
    {
        var result = new List<FocusWindow>(windows.Count);
        foreach (var window in windows)
        {
            if (window.Handle == activeHandle) continue;
            if (IsUsable(window)) result.Add(window);
        }
        return result;
    }

    /// <summary>
    /// One window's own usability, ignoring which window is active: visible, not DWM-cloaked
    /// (so it lives on the current desktop), not minimized, non-empty title, not a shell window,
    /// no WS_EX_TOOLWINDOW, not zero-sized. Geometry thresholds are the caller's.
    /// </summary>
    public static bool IsUsable(FocusWindow window) =>
        window.IsVisible && !window.IsCloaked && !window.IsMinimized &&
        window.Rect.Width > 0 && window.Rect.Height > 0 &&
        !string.IsNullOrEmpty(window.Title) && !window.IsToolWindow &&
        !ShellClasses.Contains(window.ClassName);

    /// <summary>
    /// Directional candidates: the window must extend past the active window in the pressed
    /// direction, must not start behind it on the same axis (a full-screen background window is not
    /// "to the right"), and its centre must be on that side. Windows in line with the active one come
    /// first ("above" must not jump to a tall window on the monitor beside it), then the gap between the
    /// facing edges, then the overlap on the cross axis (more overlap wins), then z-order.
    /// </summary>
    public static IReadOnlyList<FocusWindow> Rank(
        PixelRect activeRect, IEnumerable<FocusWindow> usable, WindowDirection direction)
    {
        double ax = CenterX(activeRect), ay = CenterY(activeRect);
        var scored = new List<(FocusWindow Window, double Gap, double Overlap)>();
        foreach (var window in usable)
        {
            double cx = CenterX(window.Rect), cy = CenterY(window.Rect);
            bool inDirection = direction switch
            {
                WindowDirection.Right => cx > ax && window.Rect.Right > activeRect.Right && window.Rect.X >= activeRect.X,
                WindowDirection.Left => cx < ax && window.Rect.X < activeRect.X && window.Rect.Right <= activeRect.Right,
                WindowDirection.Down => cy > ay && window.Rect.Bottom > activeRect.Bottom && window.Rect.Y >= activeRect.Y,
                WindowDirection.Up => cy < ay && window.Rect.Y < activeRect.Y && window.Rect.Bottom <= activeRect.Bottom,
                _ => false,
            };
            if (!inDirection) continue;
            scored.Add((window, Gap(activeRect, window.Rect, direction), Overlap(activeRect, window.Rect, direction)));
        }
        return scored
            .OrderBy(item => item.Overlap > 0 ? 0 : 1)
            .ThenBy(item => item.Gap)
            .ThenByDescending(item => item.Overlap)
            .ThenBy(item => item.Window.ZIndex)
            .Select(item => item.Window)
            .ToList();
    }

    /// <summary>The min(steps, count)-th ranked window (1-based), or null when none qualifies.</summary>
    public static long? Pick(
        PixelRect activeRect, IReadOnlyList<FocusWindow> usable, WindowDirection direction, int steps)
    {
        if (steps <= 0) return null;
        var ranked = Rank(activeRect, usable, direction);
        if (ranked.Count == 0) return null;
        return ranked[Math.Min(steps, ranked.Count) - 1].Handle;
    }

    private static double Gap(PixelRect active, PixelRect window, WindowDirection direction)
    {
        double gap = direction switch
        {
            WindowDirection.Left => active.X - window.Right,
            WindowDirection.Right => window.X - active.Right,
            WindowDirection.Up => active.Y - window.Bottom,
            WindowDirection.Down => window.Y - active.Bottom,
            _ => 0,
        };
        return Math.Max(0, gap);
    }

    private static double Overlap(PixelRect active, PixelRect window, WindowDirection direction)
    {
        double overlap = direction is WindowDirection.Left or WindowDirection.Right
            ? Math.Min(active.Bottom, window.Bottom) - Math.Max(active.Y, window.Y)
            : Math.Min(active.Right, window.Right) - Math.Max(active.X, window.X);
        return Math.Max(0, overlap);
    }

    private static double CenterX(PixelRect rect) => rect.X + rect.Width / 2.0;
    private static double CenterY(PixelRect rect) => rect.Y + rect.Height / 2.0;
}
