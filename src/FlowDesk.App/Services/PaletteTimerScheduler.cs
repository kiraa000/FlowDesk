using Microsoft.UI.Dispatching;

namespace FlowDesk.App.Services;

/// <summary>One DispatcherQueue timer re-armed for the nearest due item; ticks run on the UI thread.</summary>
public sealed class DispatcherQueuePaletteTimerScheduler : IPaletteTimerScheduler
{
    private readonly DispatcherQueueTimer timer;
    private Action? tick;

    public DispatcherQueuePaletteTimerScheduler(DispatcherQueue queue)
    {
        timer = queue.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { var action = tick; tick = null; action?.Invoke(); };
    }

    public void Schedule(TimeSpan delay, Action action)
    {
        tick = action;
        timer.Stop();
        timer.Interval = delay < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : delay;
        timer.Start();
    }

    public void Stop() { tick = null; timer.Stop(); }

    public void Dispose() => Stop();
}
