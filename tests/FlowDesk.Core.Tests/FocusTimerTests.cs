using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

public class FocusTimerTests
{
    private readonly FakeWindowSystem _sys = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-10T10:00:00Z"));

    [Fact]
    public void Timer_interop_failure_does_not_crash_and_the_next_tick_still_enforces()
    {
        var errors = new List<Exception>();
        using var watcher = new FocusWatcher(_sys, _time, errors.Add);
        var d = _sys.Add(@"C:\d\Discord.exe", "Discord");
        _sys.GetAppWindowsFailure = new InvalidOperationException("interop"); // set before the first due tick
        watcher.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = FocusStrictness.Normal,
            Blocked = [new FocusAppRule { Name = "Discord", ExeName = "discord" }],
        }, TimeSpan.FromMilliseconds(750));

        Assert.Null(Record.Exception(() => _time.Advance(TimeSpan.FromMilliseconds(750))));
        Assert.Single(errors);
        Assert.NotNull(watcher.State);
        Assert.Empty(_sys.Closed);
        Assert.Null(Record.Exception(() => _time.Advance(TimeSpan.FromMilliseconds(750))));
        Assert.Single(errors); // still one report while it keeps failing

        _sys.GetAppWindowsFailure = null;
        _time.Advance(TimeSpan.FromMilliseconds(750));
        Assert.Contains(d.Handle, _sys.Closed);
        Assert.Single(errors);
    }
}
