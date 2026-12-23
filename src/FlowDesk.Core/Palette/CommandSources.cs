namespace FlowDesk.Core.Palette;

public sealed class WorkspaceCommandSource(Func<IReadOnlyList<CommandItem>> snapshot) : ICommandSource
{
    public string Name => "Workspaces";
    public IEnumerable<CommandMatch> Query(string query) => new SnapshotCommandSource(Name, snapshot).Query(query);
}
public sealed class ActionCommandSource(Func<IReadOnlyList<CommandItem>> applicable) : ICommandSource
{
    public string Name => "FlowDesk actions";
    public IEnumerable<CommandMatch> Query(string query) => new SnapshotCommandSource(Name, applicable).Query(query);
}
public sealed class AppCommandSource(CommandIndex index) : ICommandSource
{
    public string Name => "Apps";
    public IEnumerable<CommandMatch> Query(string query) => new SnapshotCommandSource(Name, () => index.Snapshot).Query(query);
}
public sealed class SettingsCommandSource(Func<string, Task> open) : ICommandSource
{
    public string Name => "Windows Settings";
    public IEnumerable<CommandMatch> Query(string query)
    {
        var source = new SnapshotCommandSource(Name, () => SettingsPageCatalog.All.Select(p =>
            new CommandItem("settings:" + p.Id, p.Title, "Settings page", CommandKind.Settings, "\uE713", () => open(p.Uri), Synonyms: p.Synonyms)).ToArray());
        var matches = source.Query(query);
        // "sound settings" means the Sound page: page titles do not repeat the word "settings".
        string topic = Topic(query);
        return topic.Length == 0 ? matches : matches.Concat(source.Query(topic)).GroupBy(m => m.Item.Id).Select(g => g.MaxBy(m => m.Score)!);
    }
    private static string Topic(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rest = words.Where(w => !w.Equals("settings", StringComparison.OrdinalIgnoreCase) && !w.Equals("setting", StringComparison.OrdinalIgnoreCase)).ToArray();
        return rest.Length == words.Length ? "" : string.Join(' ', rest);
    }
}
public sealed class RecentFileCommandSource(CommandIndex index) : ICommandSource
{
    public string Name => "Recent files";
    public IEnumerable<CommandMatch> Query(string query) => new SnapshotCommandSource(Name, () => index.Snapshot).Query(query);
    public static IReadOnlyList<CommandItem> Resolve(IEnumerable<string> links, Func<string, string?> resolve,
        Func<string, bool> exists, Func<string, Task> open, Func<string, Task> location, Action<Exception> log, Func<string, Task>? copy = null)
    {
        var items = new List<CommandItem>();
        foreach (string link in links)
        {
            try
            {
                string? target = resolve(link);
                if (string.IsNullOrWhiteSpace(target) || PaletteFile.IsRecycled(target) || !exists(target)) continue;
                items.Add(new("file:" + target.ToUpperInvariant(), Path.GetFileName(target.TrimEnd('\\')), "File · " + target,
                    CommandKind.File, target, () => open(target), () => location(target), Synonyms: target, NamedActions: copy is null ? null :
                    [new("Open", () => open(target), "\uE8E5", "Enter"), new("Show in Explorer", () => location(target), "\uE838", "Ctrl+Enter"),
                        new("Copy path", () => copy(target), "\uE8C8")]));
            }
            catch (Exception ex) { log(ex); }
        }
        return items.DistinctBy(i => i.Id).ToArray();
    }
}
