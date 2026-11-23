using System.Security.Principal;

namespace FlowDesk.Core.Platform;

/// <summary>How a starting process should treat an already running FlowDesk.</summary>
public enum LaunchDecision
{
    /// <summary>No other copy is running; continue starting.</summary>
    Start,
    /// <summary>The same executable is already running; hand the activation to it.</summary>
    Redirect,
    /// <summary>A copy from another folder is running; show a message and exit.</summary>
    Duplicate,
}

/// <summary>
/// One FlowDesk per user session across every folder. The AppInstance key is scoped to the exe identity, so a
/// copy started from another folder becomes its own primary; this session-local mutex closes that gap. The name
/// uses <c>Local\</c> (this logon session) and the user SID so two Windows users never share one lock.
/// </summary>
public static class SingleInstanceGuard
{
    public static string MutexName(string userSid) => $@"Local\FlowDesk-{userSid}-single";

    public static LaunchDecision Decide(bool appInstancePrimary, bool folderLockHeld) =>
        !appInstancePrimary ? LaunchDecision.Redirect :
        folderLockHeld ? LaunchDecision.Start : LaunchDecision.Duplicate;

    /// <summary>Takes the session lock, or returns null when another process already holds it.</summary>
    public static SingleInstanceLock? TryEnter(string? mutexName = null)
    {
        var acquired = new SingleInstanceLock(mutexName ?? MutexName(CurrentUserSid()));
        // A lock that cannot be created must not block startup: only a held lock means another copy runs.
        if (acquired.IsHeld || acquired.CreationFailed) return acquired;
        acquired.Dispose();
        return null;
    }

    public static string CurrentUserSid()
    {
        try { return WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName; }
        catch (Exception) { return Environment.UserName; }
    }
}

/// <summary>Holds a session mutex for the lifetime of the process. Disposing from another thread is safe.</summary>
public sealed class SingleInstanceLock : IDisposable
{
    private Mutex? mutex;
    private bool held;

    public SingleInstanceLock(string name)
    {
        try
        {
            mutex = new Mutex(initiallyOwned: false, name);
            held = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException) { held = true; }
        catch (Exception) { held = false; CreationFailed = true; }
    }

    public bool IsHeld => held;
    /// <summary>The named mutex could not be created; treat it as no other copy rather than blocking startup.</summary>
    public bool CreationFailed { get; private set; }

    public void Dispose()
    {
        if (held && mutex is not null)
        {
            try { mutex.ReleaseMutex(); }
            catch (ApplicationException) { /* Released from a different thread: never fail shutdown for it. */ }
            held = false;
        }
        mutex?.Dispose();
        mutex = null;
    }
}
