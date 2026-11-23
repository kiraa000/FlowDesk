namespace FlowDesk.Core.Palette;

/// <summary>Read-only access: returns only immediate child key names, already bounded by the caller's limit.</summary>
public interface IRegistryCatalog
{
    IReadOnlyList<string> FindChildKeys(RegistryKeyPath parent, string partial, int limit);
}

/// <summary>
/// Async counterpart for the cold path. The App backend wraps the blocking Windows enumeration in
/// <see cref="Task.Run(Func{Task})"/>; the token only has to stop publication, not the native call.
/// </summary>
public interface IRegistryCatalogAsync
{
    Task<IReadOnlyList<string>> FindChildKeysAsync(RegistryKeyPath parent, string partial, int limit, CancellationToken token);
}

/// <summary>The only write the registry feature performs: remembering the key for an explicit Open in Regedit.</summary>
public interface IRegistryLauncher
{
    Task OpenInRegeditAsync(string canonicalPath);
}

/// <summary>
/// Commands-mode source for <c>reg HKCU\Software\Mic</c>. It never walks recursively, never writes and
/// never launches a process while typing; the only write/launch happens when the user invokes Open.
/// Cached queries are cheap, but a cold <c>GetSubKeyNames</c> on a huge key is a single blocking Win32
/// call whose duration cannot be bounded, so the dispatcher should register this source through
/// <see cref="IAsyncCommandSource"/> instead of the initial synchronous pass.
/// </summary>
public sealed class RegistryCommandSource : IModeCommandSource, IAsyncCommandSource
{
    public const string Prefix = "reg ";
    public const int MaxResults = 20;
    private const int MaxCacheEntries = 64;
    private static readonly TimeSpan CacheAge = TimeSpan.FromSeconds(30);
    private readonly IRegistryCatalog catalog;
    private readonly IRegistryCatalogAsync? asyncCatalog;
    private readonly IRegistryLauncher? launcher;
    private readonly Func<string, Task> copy;
    private readonly Func<DateTimeOffset> clock;
    private readonly object gate = new();
    private readonly Dictionary<string, (DateTimeOffset At, IReadOnlyList<string> Names)> cache = new(StringComparer.OrdinalIgnoreCase);

    public RegistryCommandSource(IRegistryCatalog catalog, IRegistryLauncher? launcher, Func<string, Task> copy,
        Func<DateTimeOffset>? clock = null, IRegistryCatalogAsync? asyncCatalog = null)
    {
        this.catalog = catalog; this.launcher = launcher; this.copy = copy; this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        this.asyncCatalog = asyncCatalog ?? catalog as IRegistryCatalogAsync;
    }

    public string Name => "Registry";
    public PaletteMode Mode => PaletteMode.Commands;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);
    public bool Supports(PaletteMode mode) => mode == PaletteMode.Commands;

    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        if (mode != PaletteMode.Commands) yield break;
        if (!TryReadRest(query, out string rest, out CommandMatch? early)) { if (early is not null) yield return early; yield break; }
        if (!RegistryKeyPath.TryParse(rest, out var path, out string? error))
        {
            yield return Hint(error ?? "The registry path is invalid.", "Hives: HKCU, HKLM, HKCR, HKU, HKCC");
            yield break;
        }
        if (IsExact(path!)) yield return ExactRow(path!, launcher, copy);
        var (parent, partial) = RegistryKeyPath.Split(path!);
        IReadOnlyList<string>? names = null;
        try { names = Read(parent, partial); }
        catch (Exception ex) when (ex is not OperationCanceledException) { names = null; }
        if (names is null)
        {
            yield return Hint("That registry key could not be read.", "Check the hive and key path.");
            yield break;
        }
        if (names.Count == 0)
        {
            yield return Hint("No matching registry keys", "Only keys directly under " + parent.Display + " are searched.");
            yield break;
        }
        foreach (string name in names.Take(MaxResults)) yield return ChildRow(parent, name, partial, launcher, copy);
    }

    /// <summary>
    /// Async registration path for the dispatcher: the cold Windows enumeration runs off the UI thread
    /// through <see cref="IRegistryCatalogAsync"/> (or Task.Run for a sync-only catalog). If the token is
    /// cancelled after a backend ignores it, the result is discarded instead of published late.
    /// </summary>
    public async Task<IReadOnlyList<CommandMatch>> QueryAsync(string query, PaletteMode mode, CancellationToken token)
    {
        var rows = new List<CommandMatch>();
        if (mode != PaletteMode.Commands || token.IsCancellationRequested) return rows;
        if (!TryReadRest(query, out string rest, out CommandMatch? early)) { if (early is not null) rows.Add(early); return rows; }
        if (!RegistryKeyPath.TryParse(rest, out var path, out string? error))
        {
            rows.Add(Hint(error ?? "The registry path is invalid.", "Hives: HKCU, HKLM, HKCR, HKU, HKCC"));
            return rows;
        }
        if (IsExact(path!)) rows.Add(ExactRow(path!, launcher, copy));
        if (token.IsCancellationRequested) return [];
        var (parent, partial) = RegistryKeyPath.Split(path!);
        IReadOnlyList<string>? names;
        try { names = await ReadAsync(parent, partial, token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return []; }
        catch (Exception) { names = null; }
        // Any await may have raced cancellation, and a native backend can finish after it. Never publish late.
        if (token.IsCancellationRequested) return [];
        if (names is null)
        {
            rows.Add(Hint("That registry key could not be read.", "Check the hive and key path."));
            return rows;
        }
        if (names.Count == 0)
        {
            rows.Add(Hint("No matching registry keys", "Only keys directly under " + parent.Display + " are searched."));
            return rows;
        }
        foreach (string name in names.Take(MaxResults)) rows.Add(ChildRow(parent, name, partial, launcher, copy));
        return token.IsCancellationRequested ? [] : rows;
    }

    private static bool TryReadRest(string query, out string rest, out CommandMatch? early)
    {
        rest = ""; early = null;
        string text = (query ?? "").TrimStart();
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        rest = text[Prefix.Length..].Trim();
        if (rest.Length == 0) early = Hint("Type a hive and key", "For example: reg HKCU\\Software\\Microsoft");
        return rest.Length > 0;
    }

    /// <summary>Hive-only or a trailing separator names the current key itself; without it the last part is a prefix.</summary>
    private static bool IsExact(RegistryKeyPath path) => path.TrailingSeparator || path.SubKey.Length == 0;

    private static CommandMatch ExactRow(RegistryKeyPath path, IRegistryLauncher? launcher, Func<string, Task> copy)
    {
        string title = path.SubKey.Length == 0 ? path.HiveName : path.SubKey[(path.SubKey.LastIndexOf('\\') + 1)..];
        return Row(path, title, 2000, [], launcher, copy);
    }

    private static CommandMatch ChildRow(RegistryKeyPath parent, string name, string partial,
        IRegistryLauncher? launcher, Func<string, Task> copy)
    {
        var full = parent.WithChild(name);
        double score = partial.Length == 0 ? 100 :
            name.Equals(partial, StringComparison.OrdinalIgnoreCase) ? 1000 :
            name.StartsWith(partial, StringComparison.OrdinalIgnoreCase) ? 500 : 200;
        var highlights = partial.Length == 0 ? [] : CommandMatcher.Match(name, partial, allowFuzzy: false).Highlights;
        return Row(full, name, score, highlights, launcher, copy);
    }

    private static CommandMatch Row(RegistryKeyPath full, string title, double score, IReadOnlyList<MatchRange> highlights,
        IRegistryLauncher? launcher, Func<string, Task> copy)
    {
        Func<Task> open = launcher is null ? () => Task.CompletedTask : () => launcher.OpenInRegeditAsync(full.Canonical);
        var actions = new List<PaletteAction>
        {
            new("Open in Regedit", open, "\uE8E5", "Enter"),
            new("Copy path", () => copy(full.Canonical), "\uE8C8", "Ctrl+Enter")
        };
        return new(new CommandItem("registry:" + full.Canonical.ToUpperInvariant(), title,
            "Registry key · " + full.Canonical, CommandKind.Registry, "\uE8B7", open, RecordUsage: false,
            NamedActions: actions.AsReadOnly()), score, highlights);
    }

    private IReadOnlyList<string> Read(RegistryKeyPath parent, string partial)
    {
        string key = parent.Canonical + "\0" + partial;
        DateTimeOffset now = clock();
        lock (gate)
            if (cache.TryGetValue(key, out var hit) && now - hit.At >= TimeSpan.Zero && now - hit.At < CacheAge) return hit.Names;
        IReadOnlyList<string> names = catalog.FindChildKeys(parent, partial, MaxResults) ?? [];
        return OrderAndCache(key, names, partial, clock());
    }

    private async Task<IReadOnlyList<string>?> ReadAsync(RegistryKeyPath parent, string partial, CancellationToken token)
    {
        string key = parent.Canonical + "\0" + partial;
        DateTimeOffset now = clock();
        lock (gate)
            if (cache.TryGetValue(key, out var hit) && now - hit.At >= TimeSpan.Zero && now - hit.At < CacheAge) return hit.Names;
        IReadOnlyList<string>? names = asyncCatalog is not null
            ? await asyncCatalog.FindChildKeysAsync(parent, partial, MaxResults, token).ConfigureAwait(false)
            : await Task.Run(() => catalog.FindChildKeys(parent, partial, MaxResults), token).ConfigureAwait(false);
        return OrderAndCache(key, names ?? [], partial, clock());
    }

    private IReadOnlyList<string> OrderAndCache(string key, IReadOnlyList<string> names, string partial, DateTimeOffset now)
    {
        var ordered = names.Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(n => partial.Length > 0 && n.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults).ToArray();
        lock (gate)
        {
            if (cache.Count >= MaxCacheEntries) cache.Clear();
            cache[key] = (now, ordered);
        }
        return ordered;
    }

    private static CommandMatch Hint(string title, string subtitle) => new(new("registry:hint", title, subtitle,
        CommandKind.Help, "\uE897", () => Task.CompletedTask, RecordUsage: false, NamedActions: []), 1, []);
}
