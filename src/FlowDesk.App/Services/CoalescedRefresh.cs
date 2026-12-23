namespace FlowDesk.App.Services;

/// <summary>
/// Runs one refresh at a time, a short delay after it was asked for, so a burst of file events makes one
/// refresh. A request that arrives during a refresh runs it once more, so the last change is never missed.
/// </summary>
internal sealed class CoalescedRefresh(Func<Task> refresh, Func<Task> delay)
{
    private readonly object gate = new();
    private bool running, again;

    public void Request()
    {
        lock (gate)
        {
            if (running) { again = true; return; }
            running = true;
        }
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        while (true)
        {
            try
            {
                await delay().ConfigureAwait(false);
                lock (gate) again = false; // everything asked for until now is covered by this run
                await refresh().ConfigureAwait(false);
            }
            catch (Exception) { /* the refresh logs its own failure; a later request tries again */ }
            lock (gate)
            {
                if (again) continue;
                running = false;
                return;
            }
        }
    }
}
