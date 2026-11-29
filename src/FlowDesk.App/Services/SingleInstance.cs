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
    private readonly FileStream owner;
    private readonly FileSystemWatcher watcher;
    private readonly string requestPath;
    private readonly Action activate;
    private readonly object gate = new();
    private bool disposed;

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

    internal static SingleInstance? TryOwn(string folder, Action activate)
    {
        Directory.CreateDirectory(folder);
        DateTime startedAtUtc = DateTime.UtcNow;
        FileStream owner;
        try
        {
            owner = new FileStream(Path.Combine(folder, OwnerFile), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.Read);
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return null; }

        try
        {
            owner.SetLength(0);
            owner.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString()));
            owner.Flush();
            return new SingleInstance(folder, owner, activate, startedAtUtc);
        }
        catch { owner.Dispose(); throw; }
    }

    internal static void ActivateOwner(string folder)
    {
        string ownerPath = Path.Combine(folder, OwnerFile);
        if (TryReadOwnerPid(ownerPath, out uint pid))
            AllowSetForegroundWindow(pid);

        // OpenOrCreate + write ensures watcher.Changed fires even if a stale request file survived cleanup.
        using var signal = new FileStream(Path.Combine(folder, RequestFile), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        signal.SetLength(0);
        signal.WriteByte(1);
        signal.Flush();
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
            if (disposed || !File.Exists(requestPath)) return;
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
        watcher.Dispose();
        owner.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
