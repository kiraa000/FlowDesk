using System.Runtime.CompilerServices;

namespace FlowDesk.Core.Palette;

public interface IAsyncCommandSource
{
    string Name { get; }
    bool Supports(PaletteMode mode);
    Task<IReadOnlyList<CommandMatch>> QueryAsync(string query, PaletteMode mode, CancellationToken token);
}

/// <summary>Each enumeration is one query lease. Fast sources publish first; slow sources cannot
/// publish after cancellation even if their native backend ignores it. The UI also guards its open epoch.</summary>
public sealed class PaletteStreamingSearch(CommandSearch synchronous, IEnumerable<IAsyncCommandSource> asynchronous,
    Action<string, Exception> log, Func<CancellationToken, Task>? debounce = null,
    Func<string, PaletteMode, string?>? remembered = null)
{
    public async IAsyncEnumerable<IReadOnlyList<CommandMatch>> QueryAsync(string query, PaletteMode mode,
        [EnumeratorCancellation] CancellationToken token = default)
    {
        using var lease = CancellationTokenSource.CreateLinkedTokenSource(token);
        token = lease.Token;
        try
        {
        string? pick = null;
        try { pick = remembered?.Invoke(query, mode); } catch (Exception ex) { log("Search memory", ex); }
        var initial = await Task.Run(() => synchronous.Query(query, token, mode), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        yield return KeepQueryResults(PaletteResultMerge.Merge(initial, mode, pick));
        var batches = new List<IReadOnlyList<CommandMatch>> { initial };
        var pending = asynchronous.Where(s => s.Supports(mode)).Select(ReadAsync).ToList();
        while (pending.Count > 0)
        {
            var completed = await Task.WhenAny(pending).WaitAsync(token).ConfigureAwait(false);
            pending.Remove(completed);
            var batch = await completed.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            batches.Add(batch);
            yield return KeepQueryResults(PaletteResultMerge.Merge(batches.SelectMany(b => b), mode, pick));
        }

        IReadOnlyList<CommandMatch> KeepQueryResults(IReadOnlyList<CommandMatch> rows) =>
            OfflineContentSource.TryEmojiQuery(query, out _)
                ? rows.Where(match => match.Item.Id.StartsWith("emoji:", StringComparison.Ordinal)).ToArray()
                : rows;

        async Task<IReadOnlyList<CommandMatch>> ReadAsync(IAsyncCommandSource source)
        {
            try
            {
                await (debounce?.Invoke(token) ?? Task.Delay(80, token)).ConfigureAwait(false);
                var result = await source.QueryAsync(query, mode, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return []; }
            catch (Exception ex) { log(source.Name, ex); return []; }
        }
        }
        finally { lease.Cancel(); }
    }
}

public static class PaletteResultMerge
{
    public static int Group(CommandMatch match, PaletteMode mode) => mode != PaletteMode.Commands ? 0 :
        match.Item.Id == "ai:ask" && match.Score == AiCommandSource.SafeActionScore || match.Item.LeadsResults ? -1 :
        match.Item.Kind == CommandKind.Ai ? 4 : match.Score == WebSearch.FallbackScore ? 5 :
        match.Item.IsFileSearch ? 2 : match.Item.Kind == CommandKind.Bookmark ? 1 : 0;
    /// <summary>Above every result except an alias: the result picked last time for exactly this text.</summary>
    public const double RememberedScore = 800_000;
    public static IReadOnlyList<CommandMatch> Merge(IEnumerable<CommandMatch> matches, PaletteMode mode, string? remembered = null)
    {
        var distinct = matches.DistinctBy(m => m.Item.Id).ToList();
        // An alias the user typed (score 1,000,000) stays first; otherwise the remembered row leads every group.
        if (remembered is not null && !distinct.Any(m => m.Score >= 1_000_000))
            for (int i = 0; i < distinct.Count; i++)
                if (distinct[i].Item.Id == remembered)
                    distinct[i] = distinct[i] with { Item = distinct[i].Item with { LeadsResults = true }, Score = RememberedScore };
        var ranked = distinct
            .OrderBy(m => Group(m, mode))
            .ThenByDescending(m => m.Score)
            .ThenBy(m => m.Item.Kind switch { CommandKind.Workspace or CommandKind.Action => 0, CommandKind.App => 1, CommandKind.Settings => 2, _ => 3 })
            .ThenBy(m => m.Item.Title, StringComparer.OrdinalIgnoreCase);
        int files = 0;
        var all = ranked.Where(m => mode != PaletteMode.Commands || !m.Item.IsFileSearch || ++files <= 5).ToArray();
        return Cap(all);
    }
    /// <summary>The web fallback is always last; a long list keeps it and the AI fallback above it.</summary>
    public static IReadOnlyList<CommandMatch> Cap(IReadOnlyList<CommandMatch> ranked)
    {
        if (ranked.Count <= 80) return ranked;
        var tail = new List<CommandMatch>();
        if (ranked[^1].Score == WebSearch.FallbackScore)
        {
            tail.Insert(0, ranked[^1]);
            if (ranked[^2].Item.Kind == CommandKind.Ai) tail.Insert(0, ranked[^2]);
        }
        else if (ranked[^1].Item.Kind == CommandKind.Ai) tail.Add(ranked[^1]);
        return [.. ranked.Take(80 - tail.Count), .. tail];
    }
    /// <summary>
    /// Keeps the selected row while slower sources arrive. A web or AI fallback that is only selected because
    /// nothing better was there yet gives way to the first real result, unless <paramref name="keepFallback"/>.
    /// </summary>
    public static int Selection(IReadOnlyList<CommandMatch> results, string? selectedId, bool keepFallback = true)
    {
        if (results.Count == 0) return -1;
        for (int i = 0; i < results.Count; i++)
            if (results[i].Item.Id == selectedId)
                return keepFallback || Group(results[i], PaletteMode.Commands) < 4 ? i : 0;
        return 0;
    }
}
