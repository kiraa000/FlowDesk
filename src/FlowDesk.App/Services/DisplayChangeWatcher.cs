using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

/// <summary>
/// Hidden top-level window on its own message thread. It receives the broadcast WM_DISPLAYCHANGE and
/// WM_DEVICECHANGE messages that a message-only window can miss; the callback only raises a cheap signal.
/// </summary>
internal sealed class DisplayChangeWatcher : IDisposable
{
    private const string ClassName = "FlowDesk.DisplayChangeSink";
    private const uint WM_DISPLAYCHANGE = 0x007E, WM_DEVICECHANGE = 0x0219, WM_QUIT = 0x0012;
    private const uint WS_POPUP = 0x80000000;
    private const uint DBT_DEVNODES_CHANGED = 0x0007, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private readonly Action changed;
    private readonly ManualResetEventSlim ready = new(false);
    private Thread? thread;
    private WndProcDelegate? callback;
    private nint window;
    private volatile uint threadId;
    private volatile bool stopped;

    public DisplayChangeWatcher(Action changed) => this.changed = changed;

    public void Start()
    {
        if (thread is not null) return;
        thread = new Thread(Run) { IsBackground = true, Name = "FlowDesk display changes" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        // Give the hidden window a moment so a change right after startup is not lost.
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        threadId = GetCurrentThreadId();
        callback = WindowProc;
        nint instance = GetModuleHandleW(null);
        var info = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(callback),
            hInstance = instance,
            lpszClassName = ClassName,
        };
        try { RegisterClassExW(ref info); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { ready.Set(); return; }
        window = CreateWindowExW(0, ClassName, "", WS_POPUP, 0, 0, 0, 0, 0, 0, instance, 0);
        ready.Set();
        if (window == 0) return;
        try
        {
            while (!stopped && GetMessageW(out var message, 0, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { /* no watcher */ }
        if (window != 0) DestroyWindow(window);
        window = 0;
        try { UnregisterClassW(ClassName, instance); } catch (Exception) { /* class may already be gone */ }
    }

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        uint change = unchecked((uint)wParam);
        if (message == WM_DISPLAYCHANGE ||
            (message == WM_DEVICECHANGE &&
             (change == DBT_DEVNODES_CHANGED || change == DBT_DEVICEARRIVAL || change == DBT_DEVICEREMOVECOMPLETE)))
        {
            try { changed(); } catch (Exception) { /* never unwind through a native callback */ }
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        stopped = true;
        ready.Wait(TimeSpan.FromSeconds(1));
        if (threadId != 0) PostThreadMessageW(threadId, WM_QUIT, 0, 0);
        try { thread?.Join(TimeSpan.FromSeconds(1)); } catch (Exception) { /* already exited */ }
        thread = null;
    }

    private delegate nint WndProcDelegate(nint hwnd, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public POINT point;
        public uint lPrivate;
    }

    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern bool PostThreadMessageW(uint threadId, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, nint instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG message, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref MSG message);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);
}
