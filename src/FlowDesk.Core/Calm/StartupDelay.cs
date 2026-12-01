namespace FlowDesk.Core.Calm;

/// <summary>"Start 1 minute later" for a user startup app. FlowDesk turns the Windows entry off (journaled,
/// so Undo works) and remembers it; a sign-in launch of FlowDesk (--tray) then opens it after
/// <see cref="Delay"/>. Windows stays the source of truth: an entry the user turned back on elsewhere,
/// or one that no longer exists, is dropped instead of launched twice.</summary>
public static class StartupDelay
{
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(1);
    public const string Caption = "Starts 1 minute after sign-in · opened by FlowDesk";

    /// <summary>Entries to open now: remembered, still present, and still off in Windows.</summary>
    public static IReadOnlyList<StartupEntry> Due(IReadOnlyCollection<string> delayedIds, IReadOnlyList<StartupEntry> current) =>
        current.Where(e => delayedIds.Contains(e.Id) && CanDelay(e) && e.Enabled == false && !string.IsNullOrWhiteSpace(e.Command)).ToArray();

    /// <summary>Remembered ids that no longer apply (entry gone, or turned on again in Windows).</summary>
    public static IReadOnlyList<string> Stale(IReadOnlyCollection<string> delayedIds, IReadOnlyList<StartupEntry> current) =>
        delayedIds.Where(id => current.FirstOrDefault(e => e.Id == id) is not { Enabled: false }).ToArray();

    /// <summary>FlowDesk's own entry can never be delayed: FlowDesk is what opens the delayed apps.</summary>
    public static bool CanDelay(StartupEntry entry) => entry.Enabled is not null && entry.Id != "startup-run:FlowDesk";

    /// <summary>Startup-folder files open through the shell (shortcuts, scripts); Run values are command lines.</summary>
    public static bool IsShellFile(StartupEntry entry) => entry.Id.StartsWith("startup-folder:", StringComparison.Ordinal);
}
