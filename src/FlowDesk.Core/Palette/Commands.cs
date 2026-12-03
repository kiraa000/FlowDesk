namespace FlowDesk.Core.Palette;

public enum CommandKind { Workspace, Action, App, Settings, File, Clipboard, Window, Calculator, Web, System, Help, Run, Bookmark, Ai, Registry }
public sealed record PaletteAction(string Title, Func<Task> Run, string Glyph = "\uE76C",
    string? Shortcut = null, bool KeepsPaletteOpen = false, bool NeedsConfirm = false,
    string? ConfirmationPrompt = null, bool RequiresEnter = false);
public sealed record MatchRange(int Start, int Length);
public sealed record CommandItem(string Id, string Title, string Subtitle, CommandKind Kind,
    string Icon, Func<Task> Primary, Func<Task>? Secondary = null, string Synonyms = "", string ActionHint = "Open",
    bool KeepsPaletteOpen = false, bool RecordUsage = true, IReadOnlyList<PaletteAction>? NamedActions = null, bool IsFileSearch = false,
    FlowDesk.Core.Model.FocusAppRule? FocusApp = null, bool LeadsResults = false)
{
    public IReadOnlyList<PaletteAction> Actions => NamedActions ?? (Secondary is null
        ? [new(ActionHint, Primary, Shortcut: "Enter", KeepsPaletteOpen: KeepsPaletteOpen, RequiresEnter: Kind == CommandKind.Ai)]
        : [new(Kind == CommandKind.Workspace ? "Open" : ActionHint, Primary, Shortcut: "Enter", KeepsPaletteOpen: KeepsPaletteOpen),
           new(Kind switch { CommandKind.Workspace => "Edit in FlowDesk", CommandKind.App => "Run as administrator",
               CommandKind.File => "Show in Explorer", CommandKind.Clipboard => "Copy", _ => "More" },
               Secondary, Shortcut: "Ctrl+Enter", KeepsPaletteOpen: KeepsPaletteOpen)]);
    public string KeyboardHint => Actions.Count switch
    {
        0 => "No actions available",
        1 => "Enter · " + Actions[0].Title,
        _ => "Enter · " + Actions[0].Title + "   Ctrl+Enter · " + Actions[1].Title
    };
    public string SecondaryHint => Actions.FirstOrDefault(a => a.Shortcut == "Ctrl+Enter") is { } action
        ? "Ctrl+Enter · " + action.Title : "";
}
public sealed record CommandMatch(CommandItem Item, double Score, IReadOnlyList<MatchRange> Highlights);

/// <summary>Providers query immutable snapshots; no source may touch dispatcher-owned state here.</summary>
public interface ICommandSource
{
    string Name { get; }
    PaletteMode Mode => PaletteMode.Commands;
    IEnumerable<CommandMatch> Query(string query);
}

public sealed class SnapshotCommandSource(string name, Func<IReadOnlyList<CommandItem>> snapshot, PaletteMode mode = PaletteMode.Commands) : ICommandSource
{
    public string Name => name;
    public PaletteMode Mode => mode;
    public IEnumerable<CommandMatch> Query(string query)
    {
        string trimmed = query.Trim();
        foreach (var item in snapshot())
        {
            if (trimmed.Length == 0) { yield return new(item, 0, []); continue; }
            bool allowFuzzy = item.Kind != CommandKind.File;
            var match = CommandMatcher.Match(item.Title, trimmed, allowFuzzy);
            // File names skip initials and scattered letters, but a word one typo away still counts.
            if (!allowFuzzy && match.Score == 0) match = CommandMatcher.TypoMatch(item.Title, trimmed);
            double alias = item.Synonyms.Length == 0 ? 0 : CommandMatcher.Match(item.Synonyms, trimmed, allowFuzzy).Score;
            if (match.Score > 0 || alias > 0)
                yield return new(item, item.Kind == CommandKind.Window &&
                    (item.Title.Equals(trimmed, StringComparison.OrdinalIgnoreCase) || item.Synonyms.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                    ? 10_000 : Math.Max(match.Score, alias * .85), match.Highlights);
        }
    }
}

public sealed class CommandSearch(IEnumerable<ICommandSource> sources, PaletteUsageStore usage, Action<string, Exception> log,
    PalettePersonalization? personalization = null)
{
    public IReadOnlyList<CommandMatch> Query(string query, CancellationToken token = default, PaletteMode mode = PaletteMode.Commands)
    {
        var matches = new List<CommandMatch>();
        foreach (var source in sources)
        {
            if (mode != PaletteMode.Commands && mode != source.Mode) continue;
            // Materialize inside the boundary: deferred iterators can throw after Query returns.
            try
            {
                token.ThrowIfCancellationRequested();
                var complete = new List<CommandMatch>();
                foreach (var match in source is IModeCommandSource contextual ? contextual.Query(query, mode) : source.Query(query))
                { token.ThrowIfCancellationRequested(); complete.Add(match); }
                matches.AddRange(complete);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { log(source.Name, ex); }
        }
        string trimmed = query.Trim();
        IReadOnlyList<CommandItem> pinned = mode == PaletteMode.Commands && personalization is not null && trimmed.Length == 0
            ? personalization.PinnedItems() : [];
        CommandItem? alias = mode == PaletteMode.Commands && personalization is not null && trimmed.Length > 0
            ? personalization.ResolveAliasItem(trimmed) : null;
        var pinRanks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < pinned.Count; i++) pinRanks.TryAdd(pinned[i].Id, i);
        var byId = new Dictionary<string, CommandMatch>(StringComparer.Ordinal);
        foreach (var match in matches) byId.TryAdd(match.Item.Id, match);
        if (alias is not null) byId[alias.Id] = new(alias, 1_000_000, []);
        foreach (var item in pinned) byId.TryAdd(item.Id, new(item, 0, []));
        bool recent = mode == PaletteMode.Commands && string.IsNullOrWhiteSpace(query);
        var rows = new List<(CommandMatch Match, int Bucket, int Rank)>();
        foreach (var match in byId.Values)
        {
            bool isAlias = alias is not null && match.Item.Id == alias.Id;
            bool isPin = pinRanks.TryGetValue(match.Item.Id, out int rank);
            if (recent && !isPin && !(match.Item.RecordUsage && usage.Get(match.Item.Id).Count > 0)) continue;
            double score = isAlias ? 1_000_000 : isPin ? 900_000 - rank :
                recent ? usage.Get(match.Item.Id).LastUsed.UtcTicks : match.Score + (match.Item.RecordUsage ? usage.Boost(match.Item.Id) : 0);
            rows.Add((match with { Score = score }, isAlias ? 0 : isPin ? 1 : 2, isPin ? rank : int.MaxValue));
        }
        var ranked = rows.OrderBy(r => PaletteResultMerge.Group(r.Match, mode) == -1 ? 0 : 1)
            .ThenBy(r => r.Bucket).ThenBy(r => r.Rank)
            .ThenBy(r => PaletteResultMerge.Group(r.Match, mode)).ThenByDescending(r => r.Match.Score)
            .ThenBy(r => Priority(r.Match.Item.Kind)).ThenBy(r => r.Match.Item.Title, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Match).ToArray();
        if (OfflineContentSource.TryEmojiQuery(trimmed, out _))
            ranked = ranked.Where(match => match.Item.Id.StartsWith("emoji:", StringComparison.Ordinal)).ToArray();
        return PaletteResultMerge.Cap(ranked);
    }
    private static int Priority(CommandKind kind) => kind switch { CommandKind.Workspace or CommandKind.Action => 0, CommandKind.App => 1, CommandKind.Settings => 2, _ => 3 };
}

public interface IModeCommandSource : ICommandSource
{
    IEnumerable<CommandMatch> Query(string query, PaletteMode mode);
}

/// <summary>Atomic snapshot publication; failed refreshes keep the last usable index.</summary>
public sealed class CommandIndex
{
    public event Action? Changed;
    private CommandItem[] items = [];
    private int refreshing;
    public IReadOnlyList<CommandItem> Snapshot => Volatile.Read(ref items);
    public async Task RefreshAsync(Func<Task<IReadOnlyList<CommandItem>>> load)
    {
        if (Interlocked.Exchange(ref refreshing, 1) != 0) return;
        try
        {
            var next = await load().ConfigureAwait(false);
            Volatile.Write(ref items, next.DistinctBy(i => i.Id).ToArray());
            Changed?.Invoke();
        }
        finally { Volatile.Write(ref refreshing, 0); }
    }
}
