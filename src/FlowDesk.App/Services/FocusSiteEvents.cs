using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

/// <summary>
/// Foreground and window-title events used to re-check a browser address without polling background
/// windows. Only a flag is set here; UI Automation never runs on the hook thread.
/// </summary>
internal sealed class FocusSiteEvents : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectNameChange = 0x800C;
    private const int ObjIdWindow = 0;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private readonly WinEventDelegate callback; // keeps the delegate alive for the hook
    private readonly Action changed;
    private nint foregroundHook;
    private nint nameHook;

    public FocusSiteEvents(Action changed)
    {
        this.changed = changed;
        callback = OnWindowEvent;
        foregroundHook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, callback, 0, 0,
            WineventOutOfContext | WineventSkipOwnProcess);
        nameHook = SetWinEventHook(EventObjectNameChange, EventObjectNameChange, 0, callback, 0, 0,
            WineventOutOfContext | WineventSkipOwnProcess);
    }

    private void OnWindowEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (eventType == EventSystemForeground) { TryNotify(); return; }
        // Only a whole window's title (the active tab in a browser) matters, not a child control's name.
        if (eventType == EventObjectNameChange && idObject == ObjIdWindow && hwnd != 0) TryNotify();
    }

    private void TryNotify()
    {
        try { changed(); }
        catch (Exception) { /* an event that arrives during shutdown must not throw on a hook thread */ }
    }

    public void Dispose()
    {
        if (foregroundHook != 0) UnhookWinEvent(foregroundHook);
        if (nameHook != 0) UnhookWinEvent(nameHook);
        foregroundHook = nameHook = 0;
    }

    private delegate void WinEventDelegate(nint hook, uint eventType, nint hwnd, int idObject, int idChild,
        uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventDelegate callback,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
}
