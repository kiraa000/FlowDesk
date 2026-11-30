using System.Diagnostics;
using System.Text.Json;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Restore;

/// <summary>A window FlowDesk pinned, as written to disk: handle + process id + process start time.</summary>
public sealed record PinnedWindowRecord(long Handle, int ProcessId, long StartedAt);

/// <summary>
/// Remembers the windows FlowDesk itself pinned so a crash cannot leave them pinned on a desktop.
/// On the next start only entries whose live handle, process id and process start time still match are
/// unpinned; a reused handle or a restarted app is left alone. Writes are best effort.
/// </summary>
public sealed class PinnedWindowRegistry(string? path, Func<int, long?>? processStarted = null)
{
    private static readonly object writeGate = new();
    private readonly Func<int, long?> started = processStarted ?? StartedAt;

    public string? Path { get; } = path;

    public void Record(WindowInfo window)
    {
        if (Path is null || started(window.ProcessId) is not { } start) return;
        var all = Load();
        all.RemoveAll(p => p.Handle == window.Handle);
        all.Add(new PinnedWindowRecord(window.Handle, window.ProcessId, start));
        Save(all);
    }

    public void Forget(long handle)
    {
        if (Path is null) return;
        var all = Load();
        if (all.RemoveAll(p => p.Handle == handle) > 0) Save(all);
    }

    /// <summary>
    /// Unpins windows pinned by a previous run that did not stop cleanly. Returns how many were unpinned.
    /// The file is kept when the desktop backend is unavailable so a later start can try again.
    /// </summary>
    public int UnpinOrphans(IWindowSystem windows, IVirtualDesktops desktops)
    {
        if (Path is null || !File.Exists(Path)) return 0;
        if (!desktops.IsAvailable || !desktops.SupportsWindowPinning) return 0;
        var remaining = new List<PinnedWindowRecord>();
        int unpinned = 0;
        foreach (var record in Load())
        {
            var live = windows.Get(record.Handle);
            if (live is not null && live.ProcessId == record.ProcessId && started(live.ProcessId) == record.StartedAt)
            {
                if (!desktops.UnpinWindow(record.Handle)) { remaining.Add(record); continue; }
                unpinned++;
            }
            // Gone, reused or already unpinned: the record is no longer useful.
        }
        Save(remaining);
        return unpinned;
    }

    private static long? StartedAt(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.StartTime.ToUniversalTime().ToFileTimeUtc();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException
            or System.ComponentModel.Win32Exception)
        { return null; }
    }

    private List<PinnedWindowRecord> Load()
    {
        if (Path is null || !File.Exists(Path)) return [];
        try { return JsonSerializer.Deserialize<List<PinnedWindowRecord>>(File.ReadAllText(Path)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private void Save(List<PinnedWindowRecord> all)
    {
        if (Path is null) return;
        lock (writeGate)
        {
            try
            {
                if (all.Count == 0) { if (File.Exists(Path)) File.Delete(Path); return; }
                string? folder = System.IO.Path.GetDirectoryName(Path);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(Path + ".tmp", JsonSerializer.Serialize(all));
                File.Move(Path + ".tmp", Path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Crash cleanup is best effort. */ }
        }
    }
}
