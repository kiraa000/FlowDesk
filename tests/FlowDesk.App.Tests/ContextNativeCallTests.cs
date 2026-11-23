using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public class ContextNativeCallTests
{
    [Fact]
    public async Task Timed_out_call_throws_and_a_finished_worker_lifts_the_quarantine()
    {
        var calls = new ContextNativeCall(_ => { });
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var hung = calls.RunAsync(_ => { entered.Set(); release.Wait(TimeSpan.FromSeconds(30)); return 1; });
        Assert.True(entered.Wait(TimeSpan.FromSeconds(2)));
        await Assert.ThrowsAsync<TimeoutException>(() => hung);
        release.Set();
        int result = await RunUntilAsync(() => calls.RunAsync(_ => 7), TimeSpan.FromSeconds(10));
        Assert.Equal(7, result);
        Assert.Equal(8, await calls.RunAsync(_ => 8));
    }
    private static async Task<int> RunUntilAsync(Func<Task<int>> attempt, TimeSpan timeout)
    {
        long stop = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            try { return await attempt(); }
            catch (TimeoutException) when (Environment.TickCount64 < stop) { await Task.Delay(50); }
        }
    }
}
