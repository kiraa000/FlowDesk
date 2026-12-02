using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class AiTimerExecutionTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    [Fact]
    public async Task ReviewedActionsUseTheExistingServiceAndPersistTypedValues()
    {
        string folder = Path.Combine(TestPaths.Root, "ai-timer-" + Guid.NewGuid().ToString("N"));
        using var service = new PaletteTimerService(folder, new FixedTime());
        service.Initialize();
        var timer = new AiSafeAction(AiSafeActionKind.SetTimer, "", Timer: new(600, Text: "tea"));
        var reminder = new AiSafeAction(AiSafeActionKind.SetReminder, "", Timer: new(At: Now.AddHours(7), Text: "call mom"));
        Assert.True(AiTimerActions.Execute(timer, service.Start, service.Remind, Now));
        Assert.True(AiTimerActions.Execute(reminder, service.Start, service.Remind, Now));
        Assert.Collection(service.Snapshot(),
            item => { Assert.Equal(PaletteTimerKind.Timer, item.Kind); Assert.Equal("tea", item.Label); Assert.Equal(Now.AddMinutes(10), item.DueUtc); },
            item => { Assert.Equal(PaletteTimerKind.Reminder, item.Kind); Assert.Equal("call mom", item.Label); Assert.Equal(Now.AddHours(7), item.DueUtc); });
        await service.FlushAsync();
        Assert.Equal(2, new PaletteTimerStore(Path.Combine(folder, "palette-timers.json")).Load().Count);
    }
    [Fact]
    public async Task FullServiceReturnsPlainTimerAndReminderFailureReasons()
    {
        string folder = Path.Combine(TestPaths.Root, "ai-timer-full-" + Guid.NewGuid().ToString("N"));
        using var service = new PaletteTimerService(folder, new FixedTime());
        service.Initialize();
        for (int i = 0; i < PaletteTimers.MaxActive; i++) Assert.True(service.Start(TimeSpan.FromMinutes(1), "test"));
        var timer = new AiSafeAction(AiSafeActionKind.SetTimer, "", Timer: new(60));
        var reminder = new AiSafeAction(AiSafeActionKind.SetReminder, "", Timer: new(At: Now.AddHours(1), Text: "test"));
        Assert.Contains("list is full", Assert.Throws<AiTimerActionException>(() => AiTimerActions.Execute(timer, service.Start, service.Remind, Now)).Message);
        Assert.Contains("list is full", Assert.Throws<AiTimerActionException>(() => AiTimerActions.Execute(reminder, service.Start, service.Remind, Now)).Message);
        await service.FlushAsync();
    }
    private sealed class FixedTime : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
}
