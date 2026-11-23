using FlowDesk.Core.Model;

namespace FlowDesk.Core.Hotkeys;

/// <summary>
/// Picks the window an active-window shortcut acts on. A foreground that cannot be seen or
/// interacted with (an invisible or cloaked helper, a 1x1 overlay, a zero-area frame) is not a
/// usable app window, so the topmost usable window in z-order takes its place. The rule is
/// generic; it never looks at a class name beyond the shell classes the focus filter already skips.
/// </summary>
public static class ActiveWindowPicker
{
    /// <summary>Smaller than this in either direction is not a window a user can work in.</summary>
    public const int MinimumExtent = 16;

    /// <param name="foreground">The enabled window flags, or null when the handle was not enumerable.</param>
    /// <param name="windows">All top-level windows in EnumWindows z-order (front to back).</param>
    /// <param name="onCurrentDesktop">Optional filter for fallback candidates; the foreground is always current.</param>
    /// <returns>The foreground handle when usable, else the topmost usable candidate, else 0.</returns>
    public static long Select(FocusWindow? foreground, IReadOnlyList<FocusWindow> windows,
        Func<long, bool>? onCurrentDesktop = null)
    {
        if (foreground is not null && Usable(foreground)) return foreground.Handle;
        foreach (var window in windows)
        {
            if (window.Handle == foreground?.Handle) continue;
            if (!Usable(window)) continue;
            if (onCurrentDesktop is not null && !onCurrentDesktop(window.Handle)) continue;
            return window.Handle;
        }
        return 0;
    }

    private static bool Usable(FocusWindow window) =>
        window.Rect.Width >= MinimumExtent && window.Rect.Height >= MinimumExtent &&
        DirectionalFocus.IsUsable(window);
}
