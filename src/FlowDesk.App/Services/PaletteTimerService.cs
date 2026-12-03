using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>One timer slot owned by the UI thread; a fake implements this in tests.</summary>
public interface IPaletteTimerScheduler : IDisposable
{
    void Schedule(TimeSpan delay, Action tick);
    void Stop();
}

/// <summary>
/// Active palette timers and reminders. The store is the only owner of the JSON file; the UI queue owns
/// this object, so the single scheduler slot always refers to the nearest due item.
/// </summary>
public sealed class PaletteTimerService : IDisposable
{
    private static readonly TimeSpan Snooze = TimeSpan.FromMinutes(5);
    private readonly PaletteTimerStore store;
    private readonly TimeProvider time;
    private readonly object gate = new();
    private readonly List<PaletteTimerItem> items = [];
    private IPaletteTimerScheduler? scheduler;
    private Func<string, string, Action?, bool>? notifier;
    private Task write = Task.CompletedTask;
    private bool initialized, disposed;

    public event Action? Changed;
    public event Action<string>? Failed;
    public string? LastError { get; private set; }
    private readonly HashSet<string> missed = [];

    public PaletteTimerService(string folder, TimeProvider? time = null)
        : this(new PaletteTimerStore(Path.Combine(folder, "palette-timers.json")), time)
    { }

    public PaletteTimerService(PaletteTimerStore store, TimeProvider? time = null)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.time = time ?? TimeProvider.System;
    }

    public IReadOnlyList<PaletteTimerItem> Snapshot() { lock (gate) return items.ToArray(); }

    /// <summary>Wires the UI timer and the toast sender; the app calls this before <see cref="Initialize"/>.</summary>
    public void Attach(IPaletteTimerScheduler scheduler, Func<string, string, Action?, bool> notifier)
    {
        lock (gate)
        {
            this.scheduler?.Dispose();
            this.scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
            this.notifier = notifier;
        }
        Reschedule();
    }

    /// <summary>Loads the saved list and reports missed items; failed notices remain pending.</summary>
    public void Initialize()
    {
        if (initialized || disposed) return;
        var loaded = store.Load();
        DateTimeOffset now = time.GetUtcNow();
        var missed = new List<PaletteTimerItem>();
        var kept = new List<PaletteTimerItem>(Math.Min(loaded.Count, PaletteTimers.MaxActive));
        bool changed = false;
        foreach (var item in loaded)
        {
            if (item.DueUtc <= now)
            {
                changed = true;
                missed.Add(item);
                continue; // a past timer is not restarted silently
            }
            kept.Add(item);
        }
        lock (gate)
        {
            items.Clear();
            items.AddRange(kept);
            initialized = true;
        }
        foreach (var reminder in missed)
            if (!FireMissed(reminder)) { lock (gate) { items.Add(reminder); this.missed.Add(reminder.Id); } }
        if (changed) { Persist(); RaiseChanged(); }
        Reschedule();
    }

    /// <summary>Starts a countdown. Returns false for a length outside 1 second – 24 hours or a full list.</summary>
    public bool Start(TimeSpan duration, string? label)
    {
        if (disposed || duration < PaletteTimers.MinDuration || duration > PaletteTimers.MaxTimerDuration) return false;
        DateTimeOffset now = time.GetUtcNow();
        string text = Clean(label);
        if (text.Length > PaletteTimers.MaxLabelLength) return false;
        return Add(new PaletteTimerItem(NewId(), PaletteTimerKind.Timer, text, now.Add(duration), now, duration.Ticks));
    }

    /// <summary>Adds a reminder at an absolute instant. The text is required and limited to 200 characters.</summary>
    public bool Remind(DateTimeOffset due, string text)
    {
        if (disposed) return false;
        DateTimeOffset now = time.GetUtcNow();
        string body = Clean(text);
        if (body.Length == 0 || body.Length > PaletteTimers.MaxLabelLength) return false;
        if (due <= now || due - now > PaletteTimers.MaxReminderLead) return false;
        return Add(new PaletteTimerItem(NewId(), PaletteTimerKind.Reminder, body, due.ToUniversalTime(), now));
    }

    public bool Cancel(string id)
    {
        if (disposed || string.IsNullOrEmpty(id)) return false;
        bool removed;
        lock (gate) { removed = items.RemoveAll(item => string.Equals(item.Id, id, StringComparison.Ordinal)) > 0; missed.Remove(id); }
        if (!removed) return false;
        Persist(); RaiseChanged(); Reschedule();
        return true;
    }

    public int CancelAllTimers()
    {
        if (disposed) return 0;
        int removed;
        lock (gate) removed = items.RemoveAll(item => item.Kind == PaletteTimerKind.Timer);
        if (removed == 0) return 0;
        Persist(); RaiseChanged(); Reschedule();
        return removed;
    }

    /// <summary>Restarts a timer for its original length; reminders have no restart action.</summary>
    public bool Restart(string id)
    {
        if (disposed || string.IsNullOrEmpty(id)) return false;
        DateTimeOffset now = time.GetUtcNow();
        bool restarted = false;
        lock (gate)
        {
            int index = items.FindIndex(item => string.Equals(item.Id, id, StringComparison.Ordinal));
            if (index < 0 || items[index].Kind != PaletteTimerKind.Timer) return false;
            var timer = items[index];
            TimeSpan duration = timer.DurationTicks > 0 ? TimeSpan.FromTicks(timer.DurationTicks)
                : timer.DueUtc - timer.CreatedUtc;
            if (duration < PaletteTimers.MinDuration) duration = PaletteTimers.MinDuration;
            if (duration > PaletteTimers.MaxTimerDuration) duration = PaletteTimers.MaxTimerDuration;
            items[index] = timer with { DueUtc = now.Add(duration), CreatedUtc = now };
            missed.Remove(id);
            restarted = true;
        }
        if (!restarted) return false;
        Persist(); RaiseChanged(); Reschedule();
        return true;
    }

    /// <summary>Waits for every queued save; tests use this before opening a second service.</summary>
    public Task FlushAsync()
    {
        lock (gate) return write;
    }

    private bool Add(PaletteTimerItem item)
    {
        lock (gate)
        {
            if (items.Count >= PaletteTimers.MaxActive) return false;
            items.Add(item);
        }
        Persist(); RaiseChanged(); Reschedule();
        return true;
    }

    private void OnTick()
    {
        if (disposed) return;
        DateTimeOffset now = time.GetUtcNow();
        var due = new List<PaletteTimerItem>();
        lock (gate)
        {
            for (int index = items.Count - 1; index >= 0; index--)
            {
                if (items[index].DueUtc > now) continue;
                due.Add(items[index]);
            }
        }
        if (due.Count == 0) { Reschedule(); return; }
        foreach (var item in due.OrderBy(item => item.DueUtc))
        {
            bool retry;
            lock (gate) retry = missed.Contains(item.Id);
            // A retry of an already reported missed item stays quiet: no warning every minute.
            bool shown = retry ? FireMissed(item, quiet: true) : FireDue(item);
            lock (gate)
            {
                if (shown) { items.RemoveAll(i => i.Id == item.Id); missed.Remove(item.Id); }
                else missed.Add(item.Id);
            }
        }
        Persist(); RaiseChanged(); Reschedule();
    }

    private bool FireDue(PaletteTimerItem item)
    {
        string title = item.Kind == PaletteTimerKind.Timer ? "Timer done" : "Reminder";
        string body = item.Kind == PaletteTimerKind.Timer
            ? (string.IsNullOrWhiteSpace(item.Label) ? "Timer finished" : item.Label)
            : item.Label;
        return Notify(title, body, () => SnoozeItem(item));
    }

    private bool FireMissed(PaletteTimerItem reminder, bool quiet = false)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(reminder.DueUtc, time.LocalTimeZone);
        string label = reminder.Kind == PaletteTimerKind.Timer && string.IsNullOrWhiteSpace(reminder.Label) ? "Timer finished" : reminder.Label;
        string body = label + " (missed at " + PaletteTimers.ClockText(local) + ")";
        return Notify(reminder.Kind == PaletteTimerKind.Timer ? "Timer done" : "Reminder", body, () => SnoozeItem(reminder), quiet);
    }
    private bool Notify(string title, string body, Action? snooze, bool quiet = false)
    {
        try { if (notifier?.Invoke(title, Clean(body), snooze) == true) return true; }
        catch (Exception ex) { if (!quiet) ReportError("Timer notification failed: " + ex.Message); }
        if (!quiet) ReportError("Timer notification could not be shown. The item is kept as missed.");
        return false;
    }

    private void SnoozeItem(PaletteTimerItem item)
    {
        if (disposed) return;
        DateTimeOffset now = time.GetUtcNow();
        if (!Add(item with { DueUtc = now.Add(Snooze) }))
        {
            ReportError("Snooze could not be added: the timer list is full.");
            Notify("Snooze unavailable", "The timer list is full. Cancel an item and add a new timer.", null);
        }
    }

    private void Reschedule()
    {
        IPaletteTimerScheduler? target;
        TimeSpan? delay = null;
        lock (gate)
        {
            target = scheduler;
            DateTimeOffset now = time.GetUtcNow();
            if (items.Count > 0) delay = items.Min(item => item.DueUtc <= now ? TimeSpan.FromMinutes(1) : item.DueUtc - now);
        }
        if (target is null) return;
        if (delay is not { } wait) { target.Stop(); return; }
        if (wait <= TimeSpan.Zero) wait = TimeSpan.FromMinutes(1); // missed notifications retry without a hot loop
        target.Schedule(wait, OnTick);
    }

    private void Persist()
    {
        Task previous;
        PaletteTimerItem[] snapshot;
        lock (gate)
        {
            previous = write;
            snapshot = items.ToArray();
            write = SaveAfterAsync(previous, snapshot);
        }
    }

    private async Task SaveAfterAsync(Task previous, IReadOnlyList<PaletteTimerItem> snapshot)
    {
        try { await previous.ConfigureAwait(false); } catch (Exception) { /* the next save still runs */ }
        try { await store.SaveAsync(snapshot).ConfigureAwait(false); }
        catch (Exception ex) { ReportError("Timers could not be saved: " + ex.Message); throw; }
    }
    private void ReportError(string message) { LastError = message; System.Diagnostics.Trace.TraceError(message); Failed?.Invoke(message); }

    private void RaiseChanged() => Changed?.Invoke();

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static string Clean(string? text) =>
        string.Join(' ', new string((text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public void Dispose()
    {
        IPaletteTimerScheduler? target;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            target = scheduler;
            scheduler = null;
            notifier = null;
            items.Clear();
        }
        target?.Dispose();
        try { if (!FlushAsync().Wait(TimeSpan.FromSeconds(2))) ReportError("Timer save did not finish before shutdown."); }
        catch (Exception ex) { ReportError("Timer save failed during shutdown: " + ex.GetBaseException().Message); }
    }
}
