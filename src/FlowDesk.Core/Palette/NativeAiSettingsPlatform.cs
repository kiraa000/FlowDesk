using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FlowDesk.Core.Palette;

internal sealed partial class NativeAiSettingsPlatform : IWindowsAiSettingsPlatform
{
    public int ReadSpi(uint action)
    {
        if (action == 0) return checked((int)GetDoubleClickTime());
        if (!GetSpi(action, 0, out int value, 0)) throw new Win32Exception();
        return value;
    }
    public void WriteSpi(uint action, uint parameter, nint value)
    {
        if (!SetSpi(action, parameter, value, 3)) throw new Win32Exception();
    }
    public int[] ReadMouse()
    {
        int[] tuple = new int[3];
        if (!MouseSpi(3, 0, tuple, 0)) throw new Win32Exception();
        return tuple;
    }
    public void WriteMouse(int[] tuple)
    {
        if (!MouseSpi(4, 0, tuple, 3)) throw new Win32Exception();
    }
    public AiRegistryValue ReadRegistry(string key, string name)
    {
        using var registry = Registry.CurrentUser.OpenSubKey(key);
        if (registry is null || !registry.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return new();
        var kind = registry.GetValueKind(name);
        object? value = registry.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new(true, (int)kind, value as int?, value as string);
    }
    public void WriteRegistry(string key, string name, AiRegistryValue value)
    {
        if (!value.Exists)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(key, true);
            existing?.DeleteValue(name, false); return;
        }
        using var registry = Registry.CurrentUser.CreateSubKey(key, true);
        registry.SetValue(name, (object?)value.Number ?? value.Text!, (RegistryValueKind)value.Kind);
    }
    public void Broadcast(string section)
    {
        // Bounded broadcast; a hung third-party window must not hang Apply or Undo.
        SendMessageTimeout(0xffff, 0x1a, 0, section, 2, 250, out _);
    }
    // SPI_SETCURSORS reloads the scheme but returns FALSE with no error code on current Windows 11
    // builds. Treating that as a failure rolled back every pointer change and made its Undo retry forever.
    public void ReloadCursors() => _ = SetSpi(0x57, 0, 0, 3);
    public void RefreshExplorer()
    {
        SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED | SHCNF_IDLIST
        InSta(() =>
        {
            object? shell = null, windows = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new("13709620-C279-11CE-A49E-444553540000"), true)!);
                windows = ((dynamic)shell!).Windows();
                int count = Math.Min((int)((dynamic)windows).Count, 128);
                for (int i = 0; i < count; i++)
                {
                    object? window = null;
                    try
                    {
                        window = ((dynamic)windows).Item(i);
                        string exe = ((dynamic)window!).FullName;
                        if (Path.GetFileName(exe).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) ((dynamic)window).Refresh();
                    }
                    catch (COMException) { /* An Explorer window may close while enumerating. */ }
                    finally { Release(window); }
                }
            }
            finally { Release(windows); Release(shell); }
            return true;
        });
    }
    public int GetTaskbarState()
    {
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>() };
        return checked((int)SHAppBarMessage(4, ref data));
    }
    public void SetTaskbarState(int state)
    {
        nint window = FindWindow("Shell_TrayWnd", null);
        if (window == 0) throw new InvalidOperationException("The primary taskbar is not available.");
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = window, Parameter = state };
        SHAppBarMessage(10, ref data);
    }
    public int GetBlink() => unchecked((int)GetCaretBlinkTime());
    public void SetBlink(int milliseconds)
    {
        if (!SetCaretBlinkTime(unchecked((uint)milliseconds))) throw new Win32Exception();
    }
    private static T InSta<T>(Func<T> work)
    {
        T result = default!; Exception? error = null;
        var thread = new Thread(() => { try { result = work(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }
    private static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value); }
    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size; public nint Window; public uint Callback, Edge; public int Left, Top, Right, Bottom; public nint Parameter;
    }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSpi(uint action, uint parameter, out int value, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetSpi(uint action, uint parameter, nint value, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool MouseSpi(uint action, uint parameter, [In, Out] int[] value, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern uint GetCaretBlinkTime();
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCaretBlinkTime(uint time);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);
    [DllImport("shell32.dll")] private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(uint eventId, uint flags, nint item1, nint item2);
}
