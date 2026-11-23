using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

public class FocusAllowanceTests
{
    private readonly FakeWindowSystem _sys = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-10T10:00:00Z"));

    [Fact]
    public void Expired_allowance_treats_an_ignored_window_as_a_fresh_block()
    {
        var events = new List<AppBlockedEvent>();
        using var watcher = new FocusWatcher(_sys, _time);
        watcher.AppBlocked += (_, e) => events.Add(e);
        watcher.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = FocusStrictness.Normal,
            Blocked = [new FocusAppRule { Name = "Discord", ExeName = "discord" }],
        }, TimeSpan.FromHours(1)); // tests call Tick()

        var d = _sys.Add(@"C:\d\Discord.exe", "Discord"); // the fake keeps it open, like an app ignoring WM_CLOSE
        watcher.Tick();
        Assert.Single(events);
        Assert.True(watcher.AllowTemporarily(d));
        events.Clear();

        _time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        watcher.Tick();

        var raised = Assert.Single(events);
        Assert.Equal(BlockAction.Closed, raised.Action);
        Assert.True(raised.CanAllowTemporarily);
        Assert.Equal(2, _sys.Closed.Count(h => h == d.Handle));
    }
}
