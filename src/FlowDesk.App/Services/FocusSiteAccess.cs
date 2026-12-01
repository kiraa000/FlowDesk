using System.Runtime.InteropServices;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.Services;

/// <summary>
/// The OS side of website blocking: the foreground window, the browser address bar (UI Automation) and
/// the Ctrl+W keystroke. Called from the Focus watcher's worker thread, never from the UI thread.
/// </summary>
public sealed class FocusSiteAccess : IFocusForeground, IBrowserTabReader, IFocusInput
{
    private const byte VK_SHIFT = 0x10;
    private const byte VK_CONTROL = 0x11;
    private const byte VK_MENU = 0x12;
    private const byte VK_LWIN = 0x5B;
    private const byte VK_RWIN = 0x5C;
    private const byte VK_W = 0x57;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint INPUT_KEYBOARD = 1;

    private readonly Win32WindowSystem windows;
    private readonly UiaAddressBarReader reader = new();

    public FocusSiteAccess(Win32WindowSystem windows) => this.windows = windows;

    public WindowInfo? GetForegroundWindow()
    {
        try
        {
            nint handle = NativeGetForegroundWindow();
            return handle == 0 ? null : windows.Get((long)handle);
        }
        catch (Exception) { return null; }
    }

    public BrowserTab ReadActiveTab(long windowHandle) => reader.Read(windowHandle);

    public bool CanSendCloseTab()
    {
        try
        {
            return !IsDown(VK_SHIFT) && !IsDown(VK_MENU) && !IsDown(VK_LWIN) && !IsDown(VK_RWIN);
        }
        catch (Exception) { return false; }
    }

    public void SendCtrlW()
    {
        try
        {
            // SendInput targets the foreground window; the watcher checked it immediately before this call.
            INPUT[] inputs =
            [
                Key(VK_CONTROL, 0),
                Key(VK_W, 0),
                Key(VK_W, KEYEVENTF_KEYUP),
                Key(VK_CONTROL, KEYEVENTF_KEYUP),
            ];
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }
        catch (Exception) { /* an input failure must never end the focus session */ }
    }

    private static bool IsDown(byte key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    private static INPUT Key(byte virtualKey, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = virtualKey, dwFlags = flags } },
    };

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint NativeGetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
