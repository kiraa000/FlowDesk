using FlowDesk.Core.Model;

namespace FlowDesk.Core.Windows;

/// <summary>
/// Places a zone's VISIBLE-frame rect. Windows places by the outer frame, and DWM reports no
/// invisible borders while a window is iconic or zoomed, so a window that starts minimized is
/// placed once, measured again in its normal state, and corrected once if borders appeared.
/// </summary>
public static class ZoneFrame
{
    public static PlaceOutcome PlaceVisible(IWindowSystem windows, WindowInfo window, PixelRect visible,
        WindowShow show, Func<long, PixelRect, WindowShow, PlaceOutcome> place)
    {
        var borders = windows.GetInvisibleBorders(window.Handle);
        // Iconic/zoomed windows report (0,0,0,0); only a restore to normal makes the borders readable.
        bool probeAfterRestore = borders == default && window.Show != WindowShow.Normal && show == WindowShow.Normal;
        var outcome = place(window.Handle,
            borders == default ? visible : DisplayMapper.ToOuter(visible, borders), show);
        if (outcome != PlaceOutcome.Ok) return outcome;
        if (probeAfterRestore && windows.GetInvisibleBorders(window.Handle) is var after && after != default)
        {
            // Same non-activating call as the first placement; the visible frame now fills the zone.
            outcome = place(window.Handle, DisplayMapper.ToOuter(visible, after), show);
            if (outcome != PlaceOutcome.Ok) return outcome;
        }
        return show == WindowShow.Normal ? KeepOnMonitor(windows, window.Handle, visible, show, place) : outcome;
    }

    /// <summary>
    /// Apps with a minimum size (chat apps, Settings) grow past a small zone. Growing to the right or down
    /// can push them off the screen; slide such a window back so all of it stays on the zone's monitor.
    /// </summary>
    private static PlaceOutcome KeepOnMonitor(IWindowSystem windows, long handle, PixelRect visible, WindowShow show,
        Func<long, PixelRect, WindowShow, PlaceOutcome> place)
    {
        if (windows.Get(handle) is not { } live || live.NormalRect.IsEmpty) return PlaceOutcome.Ok;
        if (DisplayMapper.BestOverlap(visible, windows.GetMonitors()) is not { } monitor) return PlaceOutcome.Ok;
        var b = windows.GetInvisibleBorders(handle);
        var outer = live.NormalRect;
        var frame = new PixelRect(outer.X + b.L, outer.Y + b.T, outer.Width - b.L - b.R, outer.Height - b.T - b.B);
        var inside = DisplayMapper.KeepVisible(frame, monitor.WorkArea, borderSlack: 0);
        if (inside == frame || inside.Width != frame.Width || inside.Height != frame.Height) return PlaceOutcome.Ok;
        // Only a move, never a resize: the app already chose its smallest size.
        return place(handle, DisplayMapper.ToOuter(inside, b), show);
    }
}
