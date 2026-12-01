namespace FlowDesk.Core.Docking;

/// <summary>
/// One workspace per monitor set. The dictionary is workspace id -> match key; claiming a key moves it from any
/// other workspace without asking, which is what the settings caption explains.
/// </summary>
public static class DockingSignatureOwnership
{
    public static string? OwnerOf(IReadOnlyDictionary<string, string> ownership, string matchKey,
        string? exceptWorkspaceId = null)
    {
        if (string.IsNullOrEmpty(matchKey)) return null;
        foreach (var pair in ownership)
        {
            if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value)) continue;
            if (exceptWorkspaceId is not null && string.Equals(pair.Key, exceptWorkspaceId, StringComparison.Ordinal)) continue;
            if (string.Equals(pair.Value, matchKey, StringComparison.OrdinalIgnoreCase)) return pair.Key;
        }
        return null;
    }

    /// <summary>Stores the key for one workspace and returns the workspace ids that were moved off it.</summary>
    public static IReadOnlyList<string> Claim(IDictionary<string, string> ownership, string workspaceId, string matchKey)
    {
        if (string.IsNullOrEmpty(workspaceId) || string.IsNullOrEmpty(matchKey)) return [];
        var moved = ownership.Where(p => !string.Equals(p.Key, workspaceId, StringComparison.Ordinal) &&
                string.Equals(p.Value, matchKey, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Key).ToList();
        foreach (string id in moved) ownership.Remove(id);
        ownership[workspaceId] = matchKey;
        return moved;
    }

    public static bool Release(IDictionary<string, string> ownership, string workspaceId) =>
        !string.IsNullOrEmpty(workspaceId) && ownership.Remove(workspaceId);

    /// <summary>Drops entries for workspaces that no longer exist, so a deleted workspace cannot keep a set.</summary>
    public static void Prune(IDictionary<string, string> ownership, IEnumerable<string> workspaceIds)
    {
        var live = workspaceIds.ToHashSet(StringComparer.Ordinal);
        foreach (string id in ownership.Keys.Where(id => !live.Contains(id)).ToList()) ownership.Remove(id);
    }
}
