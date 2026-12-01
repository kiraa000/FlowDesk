namespace FlowDesk.Core.Docking;

public enum DockingDecision
{
    Startup,
    Debouncing,
    NoChange,
    NoWorkspace,
    AlreadyActive,
    GameMode,
    StrictFocus,
    Open,
}

/// <summary>Everything the trigger decision needs, kept free of timers and native calls so it can be tested.</summary>
public sealed record DockingSituation(
    bool Startup,
    bool Stable,
    string? PreviousKey,
    string? CurrentKey,
    string? WorkspaceId,
    string? ActiveWorkspaceId,
    bool StrictFocus,
    bool GameMode = false);

public static class DockingDecisionRules
{
    /// <summary>
    /// Starts after FlowDesk is already running, ignores the unchanged set, never reopens the active workspace,
    /// never interrupts Game Mode or Strict Focus and only opens a workspace that claims the new set.
    /// </summary>
    public static DockingDecision Decide(DockingSituation situation)
    {
        if (situation.Startup) return DockingDecision.Startup;
        if (!situation.Stable) return DockingDecision.Debouncing;
        if (string.IsNullOrEmpty(situation.CurrentKey) ||
            string.Equals(situation.PreviousKey, situation.CurrentKey, StringComparison.OrdinalIgnoreCase))
            return DockingDecision.NoChange;
        if (string.IsNullOrEmpty(situation.WorkspaceId)) return DockingDecision.NoWorkspace;
        if (!string.IsNullOrEmpty(situation.ActiveWorkspaceId) &&
            string.Equals(situation.ActiveWorkspaceId, situation.WorkspaceId, StringComparison.Ordinal))
            return DockingDecision.AlreadyActive;
        if (situation.GameMode) return DockingDecision.GameMode;
        if (situation.StrictFocus) return DockingDecision.StrictFocus;
        return DockingDecision.Open;
    }
}
