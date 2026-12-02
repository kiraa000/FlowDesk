using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.Core.Apps;

/// <summary>Inert Shell data; COM objects never leave the catalog's STA.</summary>
public sealed record AppShortcut(string Name, string Target, string? Arguments = null,
    string? WorkingDirectory = null, string? Aumid = null, string? IconPath = null);

public interface IInstalledAppSource
{
    IReadOnlyList<AppShortcut> Read();
}

/// <param name="OpenOnDesktop">For an open window on ANOTHER virtual desktop: "Desktop 3" (null = current or unknown).</param>
public sealed record AppChoice(string Id, WorkspaceItem Item, string IconPath = "", string Detail = "", string? OpenOnDesktop = null)
{
    public string Name => Item.Name;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    public override string ToString() => string.IsNullOrEmpty(Detail) ? Name : Name + ", " + Detail;
    public WorkspaceItem CreateItem()
    {
        var item = Item.Clone(); item.Id = WorkspaceItem.NewId(); return item;
    }
}

public static class AppCatalog
{
    public static IReadOnlyList<AppChoice> Read(IInstalledAppSource source) => Build(source.Read());
    public static IReadOnlyList<AppChoice> Build(IEnumerable<AppShortcut> shortcuts)
    {
        var result = new List<AppChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Start-menu publishers often ship the same app twice (Discord\Discord.lnk and Discord Inc\Discord.lnk).
        // Keep one entry per display name and target, preferring the shortcut without extra arguments.
        var sameApp = new Dictionary<string, (int Index, bool HasArguments)>(StringComparer.OrdinalIgnoreCase);
        foreach (var shortcut in shortcuts.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(shortcut.Name) || IsSupport(shortcut.Name)) continue;
            bool packaged = !string.IsNullOrWhiteSpace(shortcut.Aumid);
            if (!packaged && (!Path.IsPathFullyQualified(shortcut.Target) ||
                !Path.GetExtension(shortcut.Target).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                IsSupport(Path.GetFileNameWithoutExtension(shortcut.Target)))) continue;
            var app = ShellLauncher.StableApp(new AppRef { ExePath = packaged ? "" : shortcut.Target,
                Aumid = shortcut.Aumid, Arguments = packaged ? null : shortcut.Arguments,
                WorkingDirectory = shortcut.WorkingDirectory });
            string id = app.Key + "|" + (app.Arguments ?? "").Trim();
            if (!seen.Add(id)) continue;
            string name = shortcut.Name.Trim();
            bool hasArguments = !string.IsNullOrWhiteSpace(shortcut.Arguments);
            string dedupeKey = name + "\n" + app.Key;
            var choice = new AppChoice(id, new WorkspaceItem { Kind = ItemKind.App, Name = name, App = app,
                ReopenLastTabs = false }, shortcut.IconPath ?? shortcut.Target);
            if (sameApp.TryGetValue(dedupeKey, out var kept))
            {
                if (kept.HasArguments && !hasArguments)
                {
                    result[kept.Index] = choice;
                    sameApp[dedupeKey] = (kept.Index, false);
                }
                continue;
            }
            sameApp[dedupeKey] = (result.Count, hasArguments);
            result.Add(choice);
        }
        return result;
    }
    private static bool IsSupport(string value) => System.Text.RegularExpressions.Regex.IsMatch(value,
        @"(?:^|[\s_\-])(uninstall(?:er)?|unins\d*|readme|help|documentation|website)(?:$|[\s_\-])",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}

/// <summary>Dispatcher-owned picker state, independent of WinUI and Shell.</summary>
public sealed class AppPickerState(bool multiple)
{
    private IReadOnlyList<AppChoice> choices = [];
    private readonly HashSet<string> selected = new(StringComparer.Ordinal);
    public string Query { get; private set; } = "";
    public IReadOnlyList<AppChoice> Visible => choices.Where(c => Query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => (c.Name + " " + c.Detail).Contains(word, StringComparison.CurrentCultureIgnoreCase))).ToArray();
    public IReadOnlyList<AppChoice> Selected => choices.Where(c => selected.Contains(c.Id)).ToArray();
    public void SetChoices(IReadOnlyList<AppChoice> value) { choices = value; selected.Clear(); }
    public void Search(string query) { Query = query; selected.IntersectWith(Visible.Select(c => c.Id)); }
    public void Select(IEnumerable<AppChoice> value)
    {
        selected.Clear();
        foreach (var choice in value.Where(c => Visible.Any(v => v.Id == c.Id)))
        { selected.Add(choice.Id); if (!multiple) break; }
    }
}
