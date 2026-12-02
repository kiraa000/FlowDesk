using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Restore;

/// <summary>What happens to the old workspace's windows when switching away.</summary>
public enum LeaveAction { Minimize, Leave }

/// <summary>
/// A -> B -> A: leaving A remembers exactly how its windows were (session snapshot) and tucks them
/// away; opening A again restores that snapshot instead of A's saved layout. Windows shared by A and B
/// (same app item in both) are simply moved, never minimized.
/// </summary>
public sealed class WorkspaceSwitcher(IWindowSystem windows, SessionTracker tracker, WorkspaceCapture capture, WorkspaceRestorer restorer)
{
    public string? ActiveWorkspaceId { get; private set; }

    public async Task<RestoreReport> SwitchToAsync(Workspace target, Workspace? current, LeaveAction leave = LeaveAction.Minimize,
        IProgress<ItemResult>? progress = null, CancellationToken ct = default, RestoreOptions? options = null)
    {
        // options: caller's settings (e.g. LaunchTimeout from app settings); Overrides is always the session snapshot.
        WindowInfo[] outgoing = [];
        if (current is not null && current.Id != target.Id)
        {
            var currentLive = capture.LiveWindowsFor(current, bindNewMatches: false);
            tracker.SetSession(current.Id, capture.SnapshotSession(current, currentLive));
            // Include unbound matches for a startup-resumed workspace, but never minimize a window bound to a third workspace.
            // A hidden tray window is already out of the way; minimizing it would SHOW it (SW_SHOWMINNOACTIVE).
            outgoing = currentLive.Values.Where(w => !w.IsHidden && !tracker.IsBoundToOtherWorkspace(current.Id, w)).ToArray();
            // A startup-resumed workspace has no bindings yet. Claim its matched windows now, so the target's restore
            // sees them as owned and never pulls a differently-started window of the same program out of it.
            var itemsById = current.Items.ToDictionary(i => i.Id);
            foreach (var (id, w) in currentLive)
                if (!tracker.IsBoundToOtherWorkspace(current.Id, w) && itemsById.TryGetValue(id, out var item))
                    tracker.Bind(current.Id, item, w);
        }

        // Opening the workspace that is already active means "put my windows back": use the saved layout
        // (zones and saved positions), not a snapshot of where windows drifted to. A -> B -> A still returns
        // to A exactly as it was left, because leaving A wrote that session above.
        if (current?.Id == target.Id) tracker.ClearSession(target.Id);
        var session = tracker.GetSession(target.Id);
        var o = options ?? new RestoreOptions();
        var effective = new RestoreOptions
        {
            ReuseOpenWindows = o.ReuseOpenWindows, LaunchTimeout = o.LaunchTimeout, PollInterval = o.PollInterval,
            SettleDelay = o.SettleDelay, Activate = o.Activate, Overrides = session,
        };
        var report = await restorer.RestoreAsync(target, effective, progress, ct).ConfigureAwait(false);

        if (leave == LeaveAction.Minimize && outgoing.Length > 0)
        {
            var targetHandles = tracker.HandlesOf(target.Id).ToHashSet();
            foreach (var old in outgoing.Where(w => !targetHandles.Contains(w.Handle)))
            {
                // Restore may await launches for seconds; a recycled HWND is not our outgoing app.
                if (windows.IsAlive(old.Handle) && windows.Get(old.Handle) is { IsHidden: false } live &&
                    live.ProcessId == old.ProcessId && live.AppKey == old.AppKey)
                    windows.Minimize(old.Handle);
            }
        }

        target.LastUsed = DateTimeOffset.Now;
        ActiveWorkspaceId = target.Id;
        return report;
    }

    /// <summary>
    /// Marks an existing workspace as active on startup without switching to it: no restore, launch or window
    /// movement. The list shows "Active", and a later switch treats it as the previous workspace.
    /// </summary>
    public void MarkActive(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A workspace id is required.", nameof(id));
        ActiveWorkspaceId = id;
    }

    /// <summary>Forgets the active workspace (deleted or no longer stored). Leaves sessions and windows untouched.</summary>
    public void ClearActive() { restorer.StopRoaming(); ActiveWorkspaceId = null; }

    /// <summary>Forget the session snapshot so the next open uses the saved layout ("Reset to saved layout").</summary>
    public void ResetSession(string workspaceId) => tracker.ClearSession(workspaceId);

    /// <summary>
    /// "Save current positions" changed the saved layout of a workspace that was left earlier in this session:
    /// the just-saved positions must win over that session snapshot at the next open.
    /// </summary>
    public void RefreshSessionFromLayout(Workspace workspace) =>
        tracker.SetSession(workspace.Id, workspace.Items
            .Where(i => i.Window is not null)
            .ToDictionary(i => i.Id, i => i.Window!));
}
