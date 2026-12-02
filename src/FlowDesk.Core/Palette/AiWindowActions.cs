using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Palette;

public sealed record AiRunningApp(string Name, string Key, IReadOnlyList<WindowInfo> Windows);

/// <summary>All OS operations use injected seams; enumeration is front-to-back (most recent first).</summary>
public sealed class AiWindowActions(IWindowSystem windows, IWindowOps ops, PaletteWindowActions placement,
    Func<WindowInfo, string> displayName, Func<WindowInfo, bool> canControl)
{
    public IReadOnlyList<AiRunningApp> Snapshot() => windows.GetAppWindows()
        .Where(w => w.ProcessId != windows.OwnProcessId && !w.IsHidden && !w.Unresolved && w.CloakReason == 0 &&
            !ops.IsShellWindow(w.Handle) && !ops.IsOwnWindow(w.Handle))
        .GroupBy(w => w.AppKey, StringComparer.OrdinalIgnoreCase)
        .Select(g => new AiRunningApp(displayName(g.First()), g.Key, g.ToArray()))
        .Where(a => AiDesktopActions.ValidName(a.Name)).ToArray();

    public bool Execute(AiSafeAction action)
    {
        var apps = Snapshot();
        AiRunningApp? app = null;
        if (action.App is not null)
        {
            var matches = apps.Where(a => a.Name == action.App).Take(2).ToArray();
            if (matches.Length != 1) return false;
            app = matches[0];
        }
        if (action.Kind == AiSafeActionKind.MinimizeOtherWindows)
        {
            var others = apps.Where(a => a.Key != app?.Key).SelectMany(a => a.Windows).Where(Same).ToArray();
            // Validate the complete batch before changing any window, so a refused batch has no effects.
            if (others.Any(other => !canControl(other))) throw new AiWindowAccessException();
            foreach (var other in others)
            {
                if (!Same(other)) continue;
                if (Same(other)) windows.Minimize(other.Handle);
            }
            return true;
        }
        if (app is null) return false;
        var target = app.Windows[0];
        bool Valid() => Same(target);
        if (!Valid()) return false;
        if (!canControl(target)) throw new AiWindowAccessException();
        if (action.Kind == AiSafeActionKind.FocusWindow) return Valid() && windows.Activate(target.Handle);
        if (action.Kind == AiSafeActionKind.MoveWindowToMonitor)
        {
            if (action.Monitor == "next") return placement.MoveMonitor(target.Handle, true, Valid);
            var monitors = windows.GetMonitors().Where(m => MonitorName(m) == action.Monitor).Take(2).ToArray();
            return monitors.Length == 1 && placement.MoveToMonitor(target.Handle, monitors[0].Device, Valid);
        }
        if (action.Kind != AiSafeActionKind.SnapWindow) return false;
        string position = action.Position ?? "";
        if (position is "maximize" or "center")
        {
            var metrics = ops.GetMetrics(target.Handle);
            if (!metrics.Exists) return false;
            var area = metrics.WorkArea;
            int width = Math.Min(target.NormalRect.Width, area.Width), height = Math.Min(target.NormalRect.Height, area.Height);
            var rect = position == "maximize" ? target.NormalRect : new PixelRect(area.X + (area.Width - width) / 2,
                area.Y + (area.Height - height) / 2, width, height);
            var result = Valid() ? windows.Place(target.Handle, rect, position == "maximize" ? WindowShow.Maximized : WindowShow.Normal) : PlaceOutcome.WindowGone;
            if (result == PlaceOutcome.AccessDenied) throw new AiWindowAccessException();
            return result == PlaceOutcome.Ok;
        }
        WindowDirection direction = position switch { "right" or "top_right" or "bottom_right" => WindowDirection.Right,
            "top" => WindowDirection.Up, "bottom" => WindowDirection.Down, _ => WindowDirection.Left };
        WindowDirection? vertical = position.StartsWith("top_", StringComparison.Ordinal) ? WindowDirection.Up :
            position.StartsWith("bottom_", StringComparison.Ordinal) ? WindowDirection.Down : null;
        return AiDesktopActions.Positions.Contains(position) && placement.Snap(target.Handle, direction, vertical, Valid);
    }
    private bool Same(WindowInfo target) => windows.Get(target.Handle) is { IsHidden: false } live &&
        live.ProcessId == target.ProcessId && live.AppKey == target.AppKey && live.ProcessId != windows.OwnProcessId &&
        !ops.IsOwnWindow(target.Handle) && !ops.IsShellWindow(target.Handle);
    public static string MonitorName(MonitorInfo monitor) => string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.Device : monitor.FriendlyName;
}
