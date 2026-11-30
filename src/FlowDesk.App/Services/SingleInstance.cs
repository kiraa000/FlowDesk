using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FlowDesk.App.Services;

/// <summary>One writer per workspace data folder, independent of the executable path.</summary>
internal sealed class SingleInstance : IDisposable
{
    private const string OwnerFile = "instance.lock";
    private const string RequestFile = "activate.request";
    private static readonly TimeSpan StartupRequestGrace = TimeSpan.FromSeconds(2);
    private readonly FileStream? owner;
    private readonly FileSystemWatcher? watcher;
    private readonly string requestPath;
    private readonly Action activate;
    private readonly object gate = new();
    private bool disposed, stopped;

    /// <summary>False when the lock file could not be created at all and FlowDesk runs without it.</summary>
    internal bool HoldsLock => owner is not null;

    /// <summary>Lock unavailable for a reason other than another copy holding it: run unlocked, never refuse to start.</summary>
    private SingleInstance(string folder, Action activate)
    {
        this.activate = activate;
        requestPath = Path.Combine(folder, RequestFile);
    }

    private SingleInstance(string folder, FileStream owner, Action activate, DateTime startedAtUtc)
    {
        this.owner = owner;
        this.activate = activate;
        requestPath = Path.Combine(folder, RequestFile);
        watcher = new FileSystemWatcher(folder, RequestFile)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
        };
        watcher.Created += (_, _) => ConsumeRequest();
        watcher.Changed += (_, _) => ConsumeRequest();
        watcher.Error += (_, _) => ConsumeRequest();
        watcher.EnableRaisingEvents = true;
        // A launcher can signal after we acquire the file but before the watcher is ready;
        // ignore stale leftovers from an earlier crash so --tray launches stay hidden.
        ConsumeStartupRequest(startedAtUtc);
    }

    /// <summary>
    /// Null only when another FlowDesk holds the lock (sharing violation). Any other failure to create or use
    /// the lock file (read-only or full disk, broken ACL, a folder named instance.lock) returns an unlocked
    /// instance so FlowDesk still starts instead of exiting with no window.
    /// </summary>
    internal static SingleInstance? TryOwn(string folder, Action activate)
    {
        DateTime startedAtUtc = DateTime.UtcNow;
        FileStream owner;
        try
        {
            Directory.CreateDirectory(folder);
            owner = new FileStream(Path.Combine(folder, OwnerFile), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.Read);
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new SingleInstance(folder, activate); }

        try
        {
            // The PID only helps a second launch hand over the foreground; failing to write it keeps the lock.
            owner.SetLength(0);
            owner.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString()));
            owner.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        try { return new SingleInstance(folder, owner, activate, startedAtUtc); }
        catch { owner.Dispose(); throw; }
    }

    /// <summary>
    /// Signals the owner and reports whether it took the request (it deletes the request file when it does).
    /// False means the owner no longer accepts activations, typically because it is shutting down.
    /// </summary>
    internal static bool ActivateOwner(string folder, TimeSpan? acceptTimeout = null)
    {
        string ownerPath = Path.Combine(folder, OwnerFile);
        try { if (TryReadOwnerPid(ownerPath, out uint pid)) AllowSetForegroundWindow(pid); }
        catch (IOException) { } // the foreground hand-over is best effort

        // OpenOrCreate + write ensures watcher.Changed fires even if a stale request file survived cleanup.
        string requestPath = Path.Combine(folder, RequestFile);
        using (var signal = new FileStream(requestPath, FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            signal.SetLength(0);
            signal.WriteByte(1);
            signal.Flush();
        }
        var deadline = DateTime.UtcNow + (acceptTimeout ?? TimeSpan.FromSeconds(2));
        while (DateTime.UtcNow < deadline)
        {
            if (!File.Exists(requestPath)) return true;
            Thread.Sleep(50);
        }
        return !File.Exists(requestPath);
    }

    /// <summary>
    /// After an owner refused a hand-over (it is closing), waits for it to release the lock and takes it, so the
    /// user's launch still opens FlowDesk. Null when the owner keeps the lock for the whole timeout.
    /// </summary>
    internal static SingleInstance? TryOwnAfterOwnerExits(string folder, Action activate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (TryOwn(folder, activate) is { } instance) return instance;
            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(200);
        }
    }

    /// <summary>
    /// The window is closing: stop taking activation requests (a launch now waits for this process to exit and
    /// starts fresh) but keep the lock until exit, so a new copy never writes the data files while this one saves.
    /// </summary>
    internal void StopAcceptingActivations()
    {
        lock (gate)
        {
            if (disposed || stopped) return;
            stopped = true;
        }
        watcher?.Dispose();
    }

    private static bool TryReadOwnerPid(string ownerPath, out uint pid)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using (var stream = new FileStream(ownerPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
            {
                if (uint.TryParse(reader.ReadToEnd(), out pid)) return true;
            }
            if (attempt == 0) Thread.Sleep(10);
        }
        pid = 0;
        return false;
    }

    private void ConsumeStartupRequest(DateTime startedAtUtc)
    {
        lock (gate)
        {
            if (disposed || !File.Exists(requestPath)) return;
            bool fresh = false;
            try { fresh = File.GetLastWriteTimeUtc(requestPath) >= startedAtUtc - StartupRequestGrace; }
            catch (IOException) { }
            try { File.Delete(requestPath); }
            catch (IOException) { }
            if (fresh) activate();
        }
    }

    private void ConsumeRequest()
    {
        lock (gate)
        {
            if (disposed || stopped || !File.Exists(requestPath)) return;
            try { File.Delete(requestPath); }
            catch (IOException) { } // Bring the window forward even if cleanup fails.
            activate();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        watcher?.Dispose();
        owner?.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
