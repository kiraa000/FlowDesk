using System.Collections.Concurrent;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Restore;

/// <summary>
/// Runtime-only memory of which live window belongs to which workspace item, plus
/// the "session" snapshot taken when the user leaves a workspace (so A -> B -> A
/// returns A exactly as it was left, not as its saved layout).
/// Window handles are never persisted: they are meaningless after a reboot.
/// </summary>
public sealed class SessionTracker
{
    /// <param name="Launch">How the owning item starts (<see cref="LaunchIdentity"/>); null = unknown.</param>
    private sealed record Bound(long Handle, string AppKey, int Pid, string? Launch = null);

    private readonly ConcurrentDictionary<(string Ws, string Item), Bound> _bound = new();
    private readonly ConcurrentDictionary<string, Dictionary<string, SavedWindow>> _sessions = new();

    public void Bind(string workspaceId, string itemId, WindowInfo w) =>
        _bound[(workspaceId, itemId)] = new Bound(w.Handle, w.AppKey, w.ProcessId);

    /// <summary>Binds and remembers how the item starts, so another workspace can tell a shared app item apart.</summary>
    public void Bind(string workspaceId, WorkspaceItem item, WindowInfo w) =>
        _bound[(workspaceId, item.Id)] = new Bound(w.Handle, w.AppKey, w.ProcessId, LaunchIdentity(item));

    /// <summary>
    /// What an item starts: kind, program and its arguments, or the file/folder path. Two workspaces "share" a
    /// window only when their items start the same thing (one Discord, one Spotify). LtWin "A" and LtWin "B", or
    /// VS Code on two folders, are different windows of one program.
    /// </summary>
    public static string LaunchIdentity(WorkspaceItem item) =>
        string.Join('\n', item.Kind, item.App?.Key, item.App?.Arguments?.Trim(), item.Path?.TrimEnd('\\', '/'));

    /// <summary>
    /// True when another workspace owns this live window through an item that starts something ELSE. Such a
    /// window is not this item's to take on open (it would be pulled out of the other workspace and the item's
    /// own window never started). Unknown launch identities never block (older bindings, manual adds).
    /// </summary>
    public bool IsBoundToOtherLaunch(string workspaceId, WindowInfo w, string launch) =>
        _bound.Any(kv => kv.Key.Ws != workspaceId && kv.Value.Handle == w.Handle
            && kv.Value.Pid == w.ProcessId && kv.Value.AppKey == w.AppKey
            && kv.Value.Launch is { } other && !string.Equals(other, launch, StringComparison.OrdinalIgnoreCase));

    public void Unbind(string workspaceId, string itemId) => _bound.TryRemove((workspaceId, itemId), out _);

    /// <summary>
    /// Drops every other workspace's item bound to this exact live window (same handle, pid and app), so a
    /// single-instance window reused by a restore has one owner instead of staying bound to both workspaces.
    /// </summary>
    public void UnbindFromOtherWorkspaces(string workspaceId, WindowInfo w)
    {
        foreach (var key in _bound.Keys.ToList())
            if (key.Ws != workspaceId && _bound.TryGetValue(key, out var b)
                && b.Handle == w.Handle && b.Pid == w.ProcessId && b.AppKey == w.AppKey)
                _bound.TryRemove(key, out _);
    }

    /// <summary>Forget runtime ownership and placement when a workspace is deleted.</summary>
    public void ForgetWorkspace(string workspaceId)
    {
        foreach (var key in _bound.Keys.Where(k => k.Ws == workspaceId)) _bound.TryRemove(key, out _);
        ClearSession(workspaceId);
    }

    /// <summary>The live window still bound to this item, or null if it closed (or the handle was reused).</summary>
    public WindowInfo? Live(IWindowSystem ws, string workspaceId, string itemId)
    {
        if (!_bound.TryGetValue((workspaceId, itemId), out var b)) return null;
        var w = ws.IsAlive(b.Handle) ? ws.Get(b.Handle) : null;
        if (w is null || w.ProcessId != b.Pid || w.AppKey != b.AppKey)
        {
            _bound.TryRemove((workspaceId, itemId), out _);
            return null;
        }
        return w;
    }

    /// <summary>All live windows bound to a workspace, keyed by item id.</summary>
    public Dictionary<string, WindowInfo> LiveWindows(IWindowSystem ws, Workspace workspace)
    {
        var result = new Dictionary<string, WindowInfo>();
        foreach (var item in workspace.Items)
            if (Live(ws, workspace.Id, item.Id) is { } w) result[item.Id] = w;
        return result;
    }

    public IEnumerable<long> HandlesOf(string workspaceId) =>
        _bound.Where(kv => kv.Key.Ws == workspaceId).Select(kv => kv.Value.Handle);

    /// <summary>Checks identity as well as the handle, so closed/recycled bindings cannot penalize a new window.</summary>
    public bool IsBoundToOtherWorkspace(string workspaceId, WindowInfo w) =>
        _bound.Any(kv => kv.Key.Ws != workspaceId && kv.Value.Handle == w.Handle
            && kv.Value.Pid == w.ProcessId && kv.Value.AppKey == w.AppKey);

    public void SetSession(string workspaceId, Dictionary<string, SavedWindow> placements) => _sessions[workspaceId] = placements;

    public Dictionary<string, SavedWindow>? GetSession(string workspaceId) =>
        _sessions.TryGetValue(workspaceId, out var s) ? s : null;

    public void ClearSession(string workspaceId) => _sessions.TryRemove(workspaceId, out _);
}
