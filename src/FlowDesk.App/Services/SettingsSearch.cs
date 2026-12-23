namespace FlowDesk.App.Services;

/// <summary>One setting the search box can jump to.</summary>
public sealed record SettingsEntry(string Title, string Description, string Section, object Target)
{
    public override string ToString() => Section.Length == 0 ? Title : $"{Title}  \u00b7  {Section}";
}

/// <summary>Every typed word must appear somewhere; matches in the title come first.</summary>
public static class SettingsSearch
{
    public const int MaxResults = 8;
    public static IReadOnlyList<SettingsEntry> Find(IEnumerable<SettingsEntry> entries, string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return entries
            .Where(e => words.All(w => Has(e.Title, w) || Has(e.Description, w) || Has(e.Section, w)))
            .OrderBy(e => e.Title.StartsWith(words[0], StringComparison.CurrentCultureIgnoreCase) ? 0
                : words.All(w => Has(e.Title, w)) ? 1 : 2)
            .Take(MaxResults).ToArray();
    }
    private static bool Has(string text, string word) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
}
