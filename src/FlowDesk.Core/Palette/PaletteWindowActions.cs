using FlowDesk.Core.Desktops;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Palette;

/// <summary>Explicit-target actions. Never reads or activates the foreground window.</summary>
public sealed class PaletteWindowActions(IWindowOps ops, IWindowSystem windows, IVirtualDesktops desktops)
{
    public bool Snap(long handle, WindowDirection horizontal, WindowDirection? vertical, Func<bool> valid)
    {
        if (!valid() || ops.IsShellWindow(handle) || ops.IsOwnWindow(handle)) return false;
        var metrics = ops.GetMetrics(handle);
        if (!metrics.Exists) return false;
        // Place handles restore + placement together, avoiding an asynchronous SW_RESTORE race.
        PixelRect target = WindowGeometry.Snap(metrics.WorkArea, horizontal);
        if (vertical is { } direction)
        {
            var height = WindowGeometry.Snap(metrics.WorkArea, direction);
            target = new(target.X, height.Y, target.Width, height.Height);
        }
        return valid() && windows.Place(handle, target, WindowShow.Normal) == PlaceOutcome.Ok;
    }

    public bool MoveMonitor(long handle, bool next, Func<bool> valid)
    {
        if (!valid() || ops.IsShellWindow(handle) || ops.IsOwnWindow(handle)) return false;
        var info = windows.Get(handle);
        var monitors = windows.GetMonitors();
        if (info is null || monitors.Count < 2) return false;
        int index = monitors.ToList().FindIndex(m => m.Device.Equals(info.MonitorDevice, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        return MoveToMonitor(handle, monitors[(index + (next ? 1 : monitors.Count - 1)) % monitors.Count].Device, valid);
    }

    public bool MoveToMonitor(long handle, string device, Func<bool> valid)
    {
        if (!valid() || ops.IsShellWindow(handle) || ops.IsOwnWindow(handle)) return false;
        var info = windows.Get(handle);
        var monitors = windows.GetMonitors();
        var from = monitors.SingleOrDefault(m => m.Device == info?.MonitorDevice);
        var to = monitors.SingleOrDefault(m => m.Device == device);
        if (info is null || from is null || to is null) return false;
        var source = from.WorkArea;
        var destination = to.WorkArea;
        var rect = info.NormalRect;
        int width = Math.Min(rect.Width, destination.Width), height = Math.Min(rect.Height, destination.Height);
        if (width <= 0 || height <= 0) return false;
        var target = new PixelRect(destination.X + Math.Clamp(rect.X - source.X, 0, destination.Width - width),
            destination.Y + Math.Clamp(rect.Y - source.Y, 0, destination.Height - height), width, height);
        // WindowPlacer deliberately skips placement when a window is already minimized.
        // Restore minimized targets so their new monitor actually takes effect.
        return valid() && windows.Place(handle, target, info.Show == WindowShow.Minimized ? WindowShow.Normal : info.Show) == PlaceOutcome.Ok;
    }

    public bool MoveDesktop(long handle, int index, Func<bool> valid)
    {
        // Match the existing backend's zero-based index contract. Do not switch the user's desktop.
        return valid() && !ops.IsShellWindow(handle) && !ops.IsOwnWindow(handle) && desktops.IsAvailable &&
            desktops.GetCount() is int count && index >= 0 && index < count && valid() && desktops.MoveWindow(handle, index);
    }
}
