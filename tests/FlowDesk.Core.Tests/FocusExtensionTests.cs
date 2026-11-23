using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

public class FocusExtensionTests
{
    [Fact]
    public void Extension_at_the_exact_end_returns_false_and_keeps_the_state_until_the_tick()
    {
        var sys = new FakeWindowSystem();
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-10T10:00:00Z"));
        using var watcher = new FocusWatcher(sys, time);
        watcher.Start(new FocusSettings { DurationMinutes = 25, Strictness = FocusStrictness.Normal }, TimeSpan.FromHours(1));

        time.Advance(TimeSpan.FromMinutes(25)); // timestamp at EndsAt, no stop tick yet

        Assert.NotNull(watcher.State);
        Assert.False(watcher.AddFiveMinutes());
        Assert.NotNull(watcher.State);
        Assert.Equal(TimeSpan.Zero, watcher.Remaining);
    }
}
