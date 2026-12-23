using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

/// <summary>
/// Bounded work queue for one STA thread. The thread sleeps until work or a window message arrives (COM needs
/// its messages dispatched), instead of waking on a short timer while there is nothing to do.
/// </summary>
internal sealed class StaWorkQueue<T>(int capacity)
{
    private readonly Queue<T> items = new();
    private readonly AutoResetEvent signal = new(false);
    private bool completed;

    /// <summary>Never blocks. False when the queue is full or closed.</summary>
    public bool TryAdd(T item)
    {
        lock (items)
        {
            if (completed || items.Count >= capacity) return false;
            items.Enqueue(item);
        }
        signal.Set();
        return true;
    }

    public void CompleteAdding()
    {
        lock (items) completed = true;
        signal.Set();
    }

    /// <summary>Takes waiting work without blocking or dispatching messages.</summary>
    public bool TryTake([MaybeNullWhen(false)] out T item)
    {
        lock (items) return items.TryDequeue(out item);
    }

    /// <summary>Owner thread only: dispatches messages until work arrives. False once closed and empty.</summary>
    public bool WaitTake([MaybeNullWhen(false)] out T item)
    {
        while (true)
        {
            StaMessages.Pump();
            lock (items)
            {
                if (items.TryDequeue(out item)) return true;
                if (completed) return false;
            }
            StaMessages.WaitForSignalOrMessage(signal);
        }
    }
}

/// <summary>Waiting and message dispatch for an STA worker thread.</summary>
internal static class StaMessages
{
    public static void Pump()
    {
        while (PeekMessageW(out var message, 0, 0, 0, 1))
        { TranslateMessage(ref message); DispatchMessageW(ref message); }
    }

    public static void WaitForSignalOrMessage(AutoResetEvent signal)
    {
        nint handle = signal.SafeWaitHandle.DangerousGetHandle();
        if (MsgWaitForMultipleObjectsEx(1, in handle, Infinite, QS_ALLINPUT, MWMO_INPUTAVAILABLE) == WaitFailed)
            signal.WaitOne(20); // never spin if Windows refuses the wait
        GC.KeepAlive(signal);
    }

    private const uint Infinite = 0xFFFFFFFF, WaitFailed = 0xFFFFFFFF, QS_ALLINPUT = 0x04FF, MWMO_INPUTAVAILABLE = 0x0004;
    [StructLayout(LayoutKind.Sequential)] private struct Message
    { public nint Window; public uint Id; public nuint WParam; public nint LParam; public uint Time; public int X, Y; public uint Private; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint MsgWaitForMultipleObjectsEx(uint count, in nint handles, uint milliseconds, uint wakeMask, uint flags);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref Message message);
}
