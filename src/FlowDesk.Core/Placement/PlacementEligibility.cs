using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Placement;

/// <summary>Facts the OS layer supplies about one shown window. Everything here is plain data so it is testable.</summary>
public sealed record PlacementWindowFacts(
    long Handle,
    int ProcessId,
    string AppKey,
    string Title,
    string ClassName,
    bool IsVisible,
    bool IsChild,
    bool HasOwner,
    bool IsToolWindow,
    bool IsMinimized,
    bool IsDialog,
    bool ManagedByWorkspace,
    bool FocusBlocked,
    bool AlreadyPlaced);

public enum PlacementSkip
{
    None,
    RuleOff,
    AppMismatch,
    OwnProcess,
    AlreadyPlaced,
    WorkspaceManaged,
    FocusBlocked,
    NotVisible,
    Minimized,
    ChildWindow,
    ToolWindow,
    OwnedWindow,
    Dialog,
    NoTitle,
    NoMonitor,
}

/// <summary>A new top-level app window is placed only when no skip rule applies; the first matching rule wins.</summary>
public static class PlacementEligibility
{
    /// <param name="force">An explicit Apply now: the user asked for this window, so workspace ownership is not a skip.</param>
    public static PlacementSkip Check(PlacementRule? rule, PlacementWindowFacts facts, MonitorInfo? monitor, bool force = false)
    {
        if (rule is null) return PlacementSkip.AppMismatch;
        if (!rule.Enabled) return PlacementSkip.RuleOff;
        if (string.IsNullOrEmpty(rule.AppKey) ||
            !string.Equals(rule.AppKey, facts.AppKey, StringComparison.OrdinalIgnoreCase)) return PlacementSkip.AppMismatch;
        if (facts.ProcessId <= 0 || facts.ProcessId == Environment.ProcessId) return PlacementSkip.OwnProcess;
        if (facts.AlreadyPlaced) return PlacementSkip.AlreadyPlaced;
        // The automatic path never steals a window a workspace owns; Apply now is an explicit override.
        if (facts.ManagedByWorkspace && !force) return PlacementSkip.WorkspaceManaged;
        if (facts.FocusBlocked) return PlacementSkip.FocusBlocked;
        if (!facts.IsVisible) return PlacementSkip.NotVisible;
        if (facts.IsMinimized) return PlacementSkip.Minimized;
        if (facts.IsChild) return PlacementSkip.ChildWindow;
        if (facts.IsToolWindow) return PlacementSkip.ToolWindow;
        if (facts.HasOwner) return PlacementSkip.OwnedWindow;
        if (facts.IsDialog || string.Equals(facts.ClassName, "#32770", StringComparison.OrdinalIgnoreCase))
            return PlacementSkip.Dialog;
        if (string.IsNullOrWhiteSpace(facts.Title)) return PlacementSkip.NoTitle;
        if (monitor is null) return PlacementSkip.NoMonitor;
        return PlacementSkip.None;
    }
}

/// <summary>
/// One placement per window handle, even if several SHOW notifications arrive for it. Handles are forgotten on
/// destroy and pruned when dead, because Windows reuses HWND values; the set is capped so a long run stays bounded.
/// </summary>
public sealed class PlacementLedger
{
    public const int MaxEntries = 512;
    private readonly Dictionary<long, long> placed = [];
    private long sequence;

    public bool Contains(long handle) { lock (placed) return placed.ContainsKey(handle); }

    /// <summary>Marks a handle as handled. False when another notification already claimed it.</summary>
    public bool TryMark(long handle)
    {
        lock (placed)
        {
            if (placed.ContainsKey(handle)) return false;
            placed[handle] = ++sequence;
            if (placed.Count > MaxEntries)
                foreach (long oldest in placed.OrderBy(p => p.Value).Take(placed.Count - MaxEntries).Select(p => p.Key).ToArray())
                    placed.Remove(oldest);
            return true;
        }
    }

    public void Forget(long handle) { lock (placed) placed.Remove(handle); }

    /// <summary>Drops handles whose window is gone; call before each decision so recycled HWNDs are eligible again.</summary>
    public void Prune(Func<long, bool> isAlive)
    {
        lock (placed)
            foreach (long handle in placed.Keys.Where(handle => !isAlive(handle)).ToArray()) placed.Remove(handle);
    }

    public void Clear() { lock (placed) placed.Clear(); }
}
