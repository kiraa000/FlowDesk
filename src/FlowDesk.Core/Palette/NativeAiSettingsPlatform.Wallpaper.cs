using System.Runtime.InteropServices;

namespace FlowDesk.Core.Palette;

internal sealed partial class NativeAiSettingsPlatform
{
    private static T WithWallpaper<T>(Func<IDesktopWallpaper, T> work) => InSta(() =>
    {
        object instance = Activator.CreateInstance(Type.GetTypeFromCLSID(new("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"), true)!)!;
        try { return work((IDesktopWallpaper)instance); }
        finally { Release(instance); }
    });
    public AiWallpaperSnapshot GetWallpaper() => WithWallpaper<AiWallpaperSnapshot>(wallpaper =>
    {
        uint status = wallpaper.GetStatus();
        uint count = wallpaper.GetMonitorDevicePathCount();
        if (count is 0 or > 16) throw new InvalidOperationException("The wallpaper monitor list cannot be safely restored.");
        var monitors = new List<AiWallpaperMonitor>();
        for (uint i = 0; i < count; i++)
        {
            string monitor = wallpaper.GetMonitorDevicePathAt(i);
            monitors.Add(new(monitor, wallpaper.GetWallpaper(monitor)));
        }
        return new(WindowsAiSettingsBackend.SwapColour((int)wallpaper.GetBackgroundColor()), wallpaper.GetPosition(),
            (status & 1) != 0, (status & 2) != 0, monitors.ToArray());
    });
    public void SetSolidBackground(int colour) => WithWallpaper(wallpaper =>
    {
        if ((wallpaper.GetStatus() & 2) != 0) throw new AiSettingRefusedException("A slideshow is active. Choose a picture or solid colour in Windows Settings first.");
        wallpaper.SetBackgroundColor((uint)WindowsAiSettingsBackend.SwapColour(colour));
        // Disable, do not erase the picture paths. Undo re-enables exactly the old per-monitor pictures.
        wallpaper.Enable(false);
        return true;
    });
    public void RestoreWallpaper(AiWallpaperSnapshot state) => WithWallpaper(wallpaper =>
    {
        wallpaper.SetBackgroundColor((uint)WindowsAiSettingsBackend.SwapColour(state.Colour));
        wallpaper.SetPosition(state.Position);
        // SetWallpaper rejects an empty path. A solid-colour background (empty paths) is restored the
        // documented way: disable the desktop background so the background colour shows in its place.
        foreach (var monitor in state.Monitors)
            if (monitor.Path.Length > 0) wallpaper.SetWallpaper(monitor.Monitor, monitor.Path);
        wallpaper.Enable(!state.SolidColour && state.Enabled);
        return true;
    });
    // Vtable order is the SDK IDesktopWallpaper order, not the documentation's alphabetical list.
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Rect rect);
        void SetBackgroundColor(uint colour);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
        void SetSlideshow(nint items);
        void GetSlideshow(out nint items);
        void SetSlideshowOptions(uint options, uint interval);
        void GetSlideshowOptions(out uint options, out uint interval);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitor, int direction);
        uint GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
}
