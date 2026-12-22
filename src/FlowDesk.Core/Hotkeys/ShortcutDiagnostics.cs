using System.Text;
using System.Threading.Channels;
using FlowDesk.Core.Restore;

namespace FlowDesk.Core.Hotkeys;

public enum ShortcutOutcome
{
    None, NoForeground, ShellWindow, OwnWindow, WindowGone, GameMode, SessionLocked, Paused,
    Disabled, RepeatSuppressed, Cancelled, Dispatched, MoveAccepted, MoveFailed, Failed, NoUsableWindow,
    ElevatedForeground, HookInstalled, HookUnavailable, HookLossSuspected, HookReinstalled, HookStopped,
    DesktopUnavailable, DesktopUnchanged, DesktopEnsureFailed, DesktopSwitchFailed, DesktopSwitched,
    DesktopMoveFailed, DesktopMoved,
}

public static class ShortcutSkip
{
    // Shift-only ordinary typing is not diagnostic input; an explicit binding is different.
    public static bool RecordKey(uint key, uint modifiers, bool hasBinding) =>
        !KeyChord.IsModifier(key) && (hasBinding || (modifiers & 11) != 0);

    public static ShortcutOutcome Foreground(long handle, bool shell, bool own, bool main) =>
        handle == 0 ? ShortcutOutcome.NoForeground : shell ? ShortcutOutcome.ShellWindow :
        own && !main ? ShortcutOutcome.OwnWindow : ShortcutOutcome.None;

    public static ShortcutOutcome Host(bool locked, bool game, bool enabled, bool paused = false) =>
        locked ? ShortcutOutcome.SessionLocked : game ? ShortcutOutcome.GameMode :
        !enabled ? ShortcutOutcome.Disabled : paused ? ShortcutOutcome.Paused : ShortcutOutcome.None;
}

/// <summary>
/// Opt-in, bounded, single-consumer log. The hook only tries to queue a fixed-schema record; it never
/// touches disk. No free-form message/title/clipboard/text field exists. Disable invalidates queued records.
/// </summary>
public sealed class ShortcutDiagnosticLog : IDisposable
{
    private sealed record Entry(int Generation, string Line, TaskCompletionSource? Barrier = null);
    private readonly Channel<Entry> queue = Channel.CreateBounded<Entry>(new BoundedChannelOptions(256)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly Task worker;
    private readonly string file;
    private readonly int cap;
    private bool enabled;
    private int generation;
    public bool Enabled => Volatile.Read(ref enabled);
    public string Folder { get; }

    public ShortcutDiagnosticLog(string folder, int maximumBytes = 1_048_576)
    {
        Folder = folder; file = Path.Combine(folder, "shortcuts.log"); cap = Math.Max(512, maximumBytes);
        worker = Task.Run(DrainAsync);
    }

    public void SetEnabled(bool value)
    {
        if (value == Enabled) return;
        Interlocked.Increment(ref generation);
        Volatile.Write(ref enabled, value);
    }

    public void Record(ShortcutOutcome outcome, uint key = 0, uint modifiers = 0, string? binding = null,
        string? executable = null, string? windowClass = null)
    {
        if (!Enabled) return;
        string line = $"{DateTimeOffset.UtcNow:O} result={outcome} key=0x{key:X2} mods={modifiers} binding={Token(binding, false)} exe={Token(executable, true)} class={Token(windowClass, false)}\n";
        queue.Writer.TryWrite(new(Volatile.Read(ref generation), line)); // drop on overload, never stall input
    }

    public void RecordRoaming(RoamingDiagnostic record)
    {
        // Idle is one line per window per 250 ms tick; it would bury every real decision.
        if (!Enabled || record.Decision == RoamingDecision.Idle) return;
        string line = $"{DateTimeOffset.UtcNow:O} roaming={record.Decision} desktop={record.Desktop?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} before={record.Before?.ToString() ?? "none"} requested={record.Requested?.ToString() ?? "none"}\n";
        queue.Writer.TryWrite(new(Volatile.Read(ref generation), line));
    }

    // Basename only; reject rather than echo unexpected input (paths, whitespace, control characters).
    private static string Token(string? value, bool basename)
    {
        if (string.IsNullOrEmpty(value)) return "none";
        if (basename) value = value.Replace('\\', '/').Split('/')[^1];
        return value.Length <= 96 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':') ? value : "redacted";
    }

    public async Task FlushAsync()
    {
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await queue.Writer.WriteAsync(new(0, "", barrier));
        await barrier.Task;
    }

    private async Task DrainAsync()
    {
        await foreach (var entry in queue.Reader.ReadAllAsync())
        {
            if (entry.Barrier is { } barrier) { barrier.TrySetResult(); continue; }
            if (!Enabled || entry.Generation != Volatile.Read(ref generation)) continue;
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(file) && new FileInfo(file).Length + Encoding.UTF8.GetByteCount(entry.Line) > cap)
                    File.Move(file, file + ".1", overwrite: true);
                File.AppendAllText(file, entry.Line, new UTF8Encoding(false));
            }
            catch (Exception) { /* diagnostics cannot stop input, even on a full/read-only disk */ }
        }
    }

    public void Dispose() { queue.Writer.TryComplete(); worker.GetAwaiter().GetResult(); }
}
