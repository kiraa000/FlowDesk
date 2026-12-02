using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public class PaletteTimerServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Start_persists_a_timer_and_a_second_service_restores_it()
    {
        string folder = NewFolder();
        var time = new FixedTime(Now);
        var notifier = new Notifier();
        using var service = new PaletteTimerService(folder, time);
        service.Attach(new FakeScheduler(), notifier.Show);
        service.Initialize();

        Assert.True(service.Start(TimeSpan.FromMinutes(10), "tea"));
        var started = Assert.Single(service.Snapshot());
        Assert.Equal(PaletteTimerKind.Timer, started.Kind);
        Assert.Equal("tea", started.Label);
        Assert.Equal(Now.AddMinutes(10), started.DueUtc);
        await service.FlushAsync();

        using var restored = new PaletteTimerService(folder, time);
        restored.Attach(new FakeScheduler(), notifier.Show);
        restored.Initialize();
        var item = Assert.Single(restored.Snapshot());
        Assert.Equal("tea", item.Label);
        Assert.Equal(started.Id, item.Id);
        Assert.Equal(Now.AddMinutes(10), item.DueUtc);
    }

    [Fact]
    public async Task A_due_tick_fires_one_notification_and_removes_the_timer()
    {
        string folder = NewFolder();
        var time = new FixedTime(Now);
        var scheduler = new FakeScheduler();
        var notifier = new Notifier();
        using var service = new PaletteTimerService(folder, time);
        service.Attach(scheduler, notifier.Show);
        service.Initialize();
        Assert.True(service.Start(TimeSpan.FromMinutes(10), "tea"));
        Assert.NotNull(scheduler.Delay);
        Assert.Equal(TimeSpan.FromMinutes(10), scheduler.Delay);

        time.Utc = Now.AddMinutes(10);
        scheduler.Fire();

        var notice = Assert.Single(notifier.Items);
        Assert.Equal("Timer done", notice.Title);
        Assert.Equal("tea", notice.Body);
        Assert.Empty(service.Snapshot());
        await service.FlushAsync();
        Assert.Empty(new PaletteTimerStore(Path.Combine(folder, "palette-timers.json")).Load());
    }

    [Fact]
    public async Task Missed_items_are_removed_only_after_notification_success()
    {
        string folder = NewFolder();
        var store = new PaletteTimerStore(Path.Combine(folder, "palette-timers.json"));
        await store.SaveAsync([
            new("old-timer", PaletteTimerKind.Timer, "old timer", Now.AddMinutes(-10), Now.AddMinutes(-20), TimeSpan.FromMinutes(10).Ticks),
            new("missed", PaletteTimerKind.Reminder, "call mom", Now.AddMinutes(-5), Now.AddHours(-1))]);
        var notifier = new Notifier();
        var time = new FixedTime(Now);
        using var service = new PaletteTimerService(folder, time);
        service.Attach(new FakeScheduler(), notifier.Show);
        service.Initialize();

        Assert.Equal(2, notifier.Items.Count);
        var notice = notifier.Items.Single(i => i.Title == "Reminder");
        Assert.Equal("Reminder", notice.Title);
        Assert.Equal("call mom (missed at 09:55)", notice.Body);
        Assert.Empty(service.Snapshot());
        await service.FlushAsync();
        Assert.Empty(store.Load());
    }

    [Fact]
    public void Snooze_adds_the_item_back_for_five_minutes()
    {
        string folder = NewFolder();
        var time = new FixedTime(Now);
        var scheduler = new FakeScheduler();
        var notifier = new Notifier();
        using var service = new PaletteTimerService(folder, time);
        service.Attach(scheduler, notifier.Show);
        service.Initialize();
        Assert.True(service.Start(TimeSpan.FromMinutes(10), "tea"));
        time.Utc = Now.AddMinutes(10);
        scheduler.Fire();

        var notice = Assert.Single(notifier.Items);
        Assert.NotNull(notice.Snooze);
        notice.Snooze!();

        var item = Assert.Single(service.Snapshot());
        Assert.Equal(Now.AddMinutes(15), item.DueUtc);
        Assert.Equal(TimeSpan.FromMinutes(5), scheduler.Delay);
    }

    [Fact]
    public void Restart_resets_the_original_length_and_cancel_removes_the_timer()
    {
        string folder = NewFolder();
        var time = new FixedTime(Now);
        var scheduler = new FakeScheduler();
        using var service = new PaletteTimerService(folder, time);
        service.Attach(scheduler, new Notifier().Show);
        service.Initialize();
        Assert.True(service.Start(TimeSpan.FromMinutes(10), "tea"));
        string id = service.Snapshot()[0].Id;

        time.Utc = Now.AddMinutes(2);
        Assert.True(service.Restart(id));
        Assert.Equal(Now.AddMinutes(12), service.Snapshot()[0].DueUtc);
        Assert.Equal(TimeSpan.FromMinutes(10), scheduler.Delay);

        Assert.True(service.Cancel(id));
        Assert.Empty(service.Snapshot());
    }

    [Fact]
    public async Task Limits_and_corrupt_files_are_handled_safely()
    {
        string folder = NewFolder();
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "palette-timers.json"), "{ broken");
        var time = new FixedTime(Now);
        var notifier = new Notifier();
        using var service = new PaletteTimerService(folder, time);
        service.Attach(new FakeScheduler(), notifier.Show);
        service.Initialize();
        Assert.Empty(service.Snapshot());
        Assert.Empty(notifier.Items);

        Assert.False(service.Start(TimeSpan.Zero, null));
        Assert.False(service.Start(TimeSpan.FromHours(25), null));
        Assert.False(service.Remind(Now.AddMinutes(-1), "late"));
        Assert.False(service.Remind(Now.AddDays(31), "too far"));
        Assert.False(service.Remind(Now.AddMinutes(5), ""));
        Assert.False(service.Remind(Now.AddMinutes(5), new string('x', 201)));

        for (int index = 0; index < PaletteTimers.MaxActive; index++)
            Assert.True(service.Start(TimeSpan.FromMinutes(1), "timer " + index));
        Assert.False(service.Start(TimeSpan.FromMinutes(1), "one too many"));
        Assert.Equal(PaletteTimers.MaxActive, service.Snapshot().Count);
        await service.FlushAsync();
    }

    private static string NewFolder() => Path.Combine(TestPaths.Root, "palette-timers-service", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedNotifierKeepsDueItemAcrossRestart(bool throwing)
    {
        string folder = NewFolder(); var time = new FixedTime(Now); var scheduler = new FakeScheduler();
        using (var service = new PaletteTimerService(folder, time))
        {
            service.Attach(scheduler, (_, _, _) => throwing ? throw new InvalidOperationException("bad XML") : false);
            service.Initialize(); Assert.True(service.Start(TimeSpan.FromSeconds(1), "tea\u0001"));
            time.Utc = Now.AddSeconds(1); scheduler.Fire();
            Assert.Equal("tea", Assert.Single(service.Snapshot()).Label);
            Assert.NotNull(service.LastError); Assert.Equal(TimeSpan.FromMinutes(1), scheduler.Delay);
            await service.FlushAsync();
        }
        using var restored = new PaletteTimerService(folder, time);
        restored.Attach(new FakeScheduler(), (_, _, _) => false); restored.Initialize();
        Assert.Single(restored.Snapshot());
    }
    [Fact] public void DisposeFlushesPendingSave()
    {
        string folder = NewFolder(); var service = new PaletteTimerService(folder, new FixedTime(Now));
        service.Initialize(); service.Start(TimeSpan.FromMinutes(1), "saved"); service.Dispose();
        Assert.Equal("saved", Assert.Single(new PaletteTimerStore(Path.Combine(folder, "palette-timers.json")).Load()).Label);
        Assert.Null(service.LastError);
    }
    [Fact] public async Task SaveFailureIsObservableAndDisposeReportsIt()
    {
        string folder = NewFolder(); Directory.CreateDirectory(folder);
        string blocker = Path.Combine(folder, "file"); await File.WriteAllTextAsync(blocker, "block");
        var service = new PaletteTimerService(new PaletteTimerStore(Path.Combine(blocker, "timers.json")), new FixedTime(Now));
        service.Initialize(); service.Start(TimeSpan.FromMinutes(1), "unsaved");
        await Assert.ThrowsAnyAsync<IOException>(() => service.FlushAsync());
        Assert.Contains("could not be saved", service.LastError);
        service.Dispose(); Assert.Contains("shutdown", service.LastError);
    }

    private sealed class FixedTime(DateTimeOffset utc) : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => Utc;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class FakeScheduler : IPaletteTimerScheduler
    {
        private Action? tick;
        public TimeSpan? Delay { get; private set; }
        public int Stops { get; private set; }
        public void Schedule(TimeSpan delay, Action action) { Delay = delay; tick = action; }
        public void Stop() { Delay = null; tick = null; Stops++; }
        public void Fire() { var action = tick; tick = null; action?.Invoke(); }
        public void Dispose() => Stop();
    }

    private sealed class Notifier
    {
        public List<(string Title, string Body, Action? Snooze)> Items { get; } = [];
        public bool Show(string title, string body, Action? snooze)
        {
            Items.Add((title, body, snooze));
            return true;
        }
    }
}
