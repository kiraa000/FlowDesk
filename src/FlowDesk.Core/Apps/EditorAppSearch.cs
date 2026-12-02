namespace FlowDesk.Core.Apps;

/// <summary>
/// One row in the editor's app panel. Open windows carry "Open now", or "Open on Desktop 3" when the window
/// is on another virtual desktop (a plain "Open now" there looked like an app that was not open at all).
/// </summary>
public sealed record AppSearchEntry(AppChoice Choice, bool IsOpen)
{
    public string Name => Choice.Name;
    public string Detail => !IsOpen ? Choice.Detail
        : Choice.OpenOnDesktop is { Length: > 0 } desktop ? "Open on " + desktop : "Open now";
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>
/// Search state for the app panel: installed apps and open windows in one ranked list. Opening an app
/// that is already open keeps one row (the open one) so the same app is never offered twice.
/// </summary>
public sealed class EditorAppSearch
{
    private IReadOnlyList<AppSearchEntry> entries = [];

    public IReadOnlyList<AppSearchEntry> Entries => entries;
    public bool IsEmpty => entries.Count == 0;

    public void SetSources(AppSourceLists lists) => entries = Combine(lists);
    public IReadOnlyList<AppSearchEntry> Search(string query) => Rank(entries, query);

    public AppChoice? Find(string id) => entries.FirstOrDefault(e => e.Choice.Id == id)?.Choice;

    public static IReadOnlyList<AppSearchEntry> Combine(AppSourceLists lists)
    {
        var byApp = new Dictionary<string, AppSearchEntry>(StringComparer.Ordinal);
        foreach (var choice in lists.Installed)
            byApp.TryAdd(Identity(choice), new(choice, false));
        // An open window wins over its installed shortcut: one row per app, marked "Open now".
        // Several windows of one app: the one on the current desktop is the row to offer.
        foreach (var choice in lists.Open)
            if (!byApp.TryGetValue(Identity(choice), out var existing) || !existing.IsOpen
                || (existing.Choice.OpenOnDesktop is not null && choice.OpenOnDesktop is null))
                byApp[Identity(choice)] = new(choice, true);
        return byApp.Values
            .OrderBy(e => e.IsOpen ? 0 : 1)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<AppSearchEntry> Rank(IReadOnlyList<AppSearchEntry> source, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return source.OrderBy(e => e.IsOpen ? 0 : 1)
                .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return source
            .Where(e => words.All(word => (e.Name + " " + e.Detail)
                .Contains(word, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(e => MatchRank(e.Name, words[0]))
            .ThenBy(e => e.IsOpen ? 0 : 1)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    /// <summary>0 = the name starts with the first word, 1 = a later word starts with it, 2 = contains only.</summary>
    private static int MatchRank(string name, string firstWord)
    {
        if (name.StartsWith(firstWord, StringComparison.CurrentCultureIgnoreCase)) return 0;
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(part => part.StartsWith(firstWord, StringComparison.CurrentCultureIgnoreCase)) ? 1 : 2;
    }

    private static string Identity(AppChoice choice)
    {
        string key = choice.Item.App?.Key is { Length: > 0 } value ? value : choice.Id;
        return key + "\n" + choice.Item.Name.Trim();
    }
}
