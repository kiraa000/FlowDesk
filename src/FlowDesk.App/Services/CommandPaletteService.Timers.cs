using System.Globalization;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    /// <summary>New rows live in a separate source so the shared palette service stays a small edit.</summary>
    private ICommandSource CreateTimerSource()
    {
        services.PaletteTimers.Changed += RefreshWindowResults;
        return new PaletteTimerCommandSource(new(
            () => services.PaletteTimers.Snapshot(),
            () => DateTimeOffset.Now,
            StartTimerAsync,
            RemindAsync,
            CancelTimerAsync,
            RestartTimerAsync,
            CancelAllTimersAsync,
            () => CultureInfo.CurrentCulture));
    }

    private Task StartTimerAsync(TimeSpan duration, string? label)
    {
        bool started = services.PaletteTimers.Start(duration, label);
        if (!started)
        {
            notify("That timer could not start. Keep 50 or fewer active items and a length between 1 second and 24 hours.");
            return Task.CompletedTask;
        }
        string message = "Timer started · " + PaletteTimers.DurationText(duration);
        if (!string.IsNullOrWhiteSpace(label)) message += " · " + label.Trim();
        notifyNotice(new PaletteNotice(message, Kind: NoticeKind.Success));
        return Task.CompletedTask;
    }

    private Task RemindAsync(DateTimeOffset due, string text)
    {
        if (!services.PaletteTimers.Remind(due, text))
        {
            notify("That reminder could not be added. Keep 50 or fewer active items and a time within the next 30 days.");
            return Task.CompletedTask;
        }
        notifyNotice(new PaletteNotice("Reminder set for " + PaletteTimers.CompactDueText(due, DateTimeOffset.Now) + ".",
            Kind: NoticeKind.Success));
        return Task.CompletedTask;
    }

    private Task CancelTimerAsync(string id)
    {
        if (!services.PaletteTimers.Cancel(id)) notify("That timer is no longer listed.");
        return Task.CompletedTask;
    }

    private Task RestartTimerAsync(string id)
    {
        if (!services.PaletteTimers.Restart(id)) notify("That timer is no longer listed.");
        return Task.CompletedTask;
    }

    private Task CancelAllTimersAsync()
    {
        if (services.PaletteTimers.CancelAllTimers() == 0) notify("There are no timers to cancel.");
        return Task.CompletedTask;
    }

    private void DisposeTimers() => services.PaletteTimers.Changed -= RefreshWindowResults;
}
