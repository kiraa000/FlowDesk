using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class BackgroundWorkTests
{
    private static Thread Sta(ThreadStart body)
    {
        var thread = new Thread(body) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    [Fact]
    public async Task Queue_wakes_for_work_runs_it_in_order_and_ends_when_closed()
    {
        var queue = new StaWorkQueue<int>(8);
        var seen = new List<int>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = Sta(() => { while (queue.WaitTake(out int item)) { seen.Add(item); first.TrySetResult(); } });
        await Task.Delay(100); // the owner is asleep in the native wait now
        Assert.True(queue.TryAdd(1));
        await first.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(queue.TryAdd(2)); Assert.True(queue.TryAdd(3));
        queue.CompleteAdding();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal([1, 2, 3], seen);
        Assert.False(queue.TryAdd(4));
    }

    [Fact]
    public void Queue_refuses_work_over_its_capacity()
    {
        var queue = new StaWorkQueue<int>(2);
        Assert.True(queue.TryAdd(1)); Assert.True(queue.TryAdd(2)); Assert.False(queue.TryAdd(3));
        Assert.True(queue.TryTake(out int item)); Assert.Equal(1, item);
        Assert.True(queue.TryAdd(3));
    }

    [Fact]
    public async Task Burst_makes_one_refresh_and_a_change_during_it_makes_one_more()
    {
        int runs = 0;
        var settle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = new CoalescedRefresh(async () =>
        {
            if (Interlocked.Increment(ref runs) == 1) { started.SetResult(); await release.Task; }
            else second.SetResult();
        }, () => settle.Task);
        for (int i = 0; i < 5; i++) refresh.Request();
        settle.SetResult();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, runs);
        refresh.Request(); refresh.Request();
        release.SetResult();
        await second.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Failed_refresh_does_not_block_the_next_one()
    {
        int runs = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = new CoalescedRefresh(() =>
        {
            if (++runs == 1) throw new InvalidOperationException();
            done.TrySetResult();
            return Task.CompletedTask;
        }, () => Task.CompletedTask);
        refresh.Request(); refresh.Request();
        for (int i = 0; i < 50 && !done.Task.IsCompleted; i++) { refresh.Request(); await Task.Delay(10); }
        Assert.True(done.Task.IsCompleted);
    }

    [Fact]
    public void Link_target_is_read_without_late_binding()
    {
        string folder = Directory.CreateTempSubdirectory("flowdesk-link-").FullName;
        try
        {
            string target = Path.Combine(folder, "caf\u00e9 notes.txt"), link = Path.Combine(folder, "notes.lnk");
            File.WriteAllText(target, "x");
            string? read = null; Exception? error = null;
            Sta(() =>
            {
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
                    dynamic shortcut = shell.CreateShortcut(link);
                    shortcut.TargetPath = target; shortcut.Save();
                    read = ShellLinkTarget.Read(link);
                }
                catch (Exception ex) { error = ex; }
            }).Join();
            Assert.Null(error);
            Assert.Equal(target, read, ignoreCase: true);
        }
        finally { Directory.Delete(folder, true); }
    }
}
