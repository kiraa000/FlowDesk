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
        if (outcome != PlaceOutcome.Ok || !probeAfterRestore) return outcome;
        var after = windows.GetInvisibleBorders(window.Handle);
        if (after == default) return outcome;
        // Same non-activating call as the first placement; the visible frame now fills the zone.
        return place(window.Handle, DisplayMapper.ToOuter(visible, after), show);
    }
}
