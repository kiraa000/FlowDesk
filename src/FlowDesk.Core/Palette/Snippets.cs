using System.Globalization;
using System.Text;

namespace FlowDesk.Core.Palette;

/// <summary>A saved piece of text the palette can paste. Keyword and text are optional placeholders.</summary>
public sealed record SnippetDefinition(string Id, string Name, string Keyword, string Text);

/// <summary>Values captured when a snippet action runs, so expansion is deterministic and testable.</summary>
public sealed record SnippetContext(DateTimeOffset Now, string? ClipboardText = null);

public static class SnippetRules
{
    public const int MaxSnippets = 200, MaxNameLength = 80, MaxKeywordLength = 32, MaxTextLength = 8000;

    /// <summary>Returns null when the snippet can be stored, otherwise a sentence the user can act on.</summary>
    public static string? Validate(SnippetDefinition? snippet, IReadOnlyList<SnippetDefinition>? others = null)
    {
        if (snippet is null) return "This snippet is empty. Add it again.";
        if (string.IsNullOrWhiteSpace(snippet.Id)) return "This snippet has no identity. Add it again.";
        string name = (snippet.Name ?? "").Trim();
        if (name.Length == 0) return "Enter a snippet name.";
        if (name.Length > MaxNameLength) return $"Keep the name to {MaxNameLength} characters or fewer.";
        string keyword = (snippet.Keyword ?? "").Trim();
        if (keyword.Length == 0) return "Enter a keyword.";
        if (keyword.Length > MaxKeywordLength) return $"Keep the keyword to {MaxKeywordLength} characters or fewer.";
        if (!keyword.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
            return "Use letters, numbers, hyphens or underscores in the keyword.";
        string text = snippet.Text ?? "";
        if (string.IsNullOrWhiteSpace(text)) return "Enter the text to paste.";
        if (text.Length > MaxTextLength) return $"Keep the text to {MaxTextLength} characters or fewer.";
        if (others is not null)
        {
            bool editing = others.Any(o => o is not null && string.Equals(o.Id, snippet.Id, StringComparison.Ordinal));
            if (!editing && others.Count(o => o is not null) >= MaxSnippets)
                return $"Keep at most {MaxSnippets} snippets. Remove one before adding another.";
            foreach (var other in others)
            {
                if (other is null || string.Equals(other.Id, snippet.Id, StringComparison.Ordinal)) continue;
                if (string.Equals((other.Keyword ?? "").Trim(), keyword, StringComparison.OrdinalIgnoreCase))
                    return "That keyword is already used by another snippet.";
            }
        }
        return null;
    }

    public static bool IsUsable(SnippetDefinition? snippet) => Validate(snippet, []) is null;

    /// <summary>One-line preview for list rows and palette subtitles.</summary>
    public static string Preview(string? text, int max = 100)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string flat = System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\s+", " ");
        max = Math.Max(1, max);
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}

/// <summary>
/// Single-pass placeholder expansion. Replacement text is never scanned again, and the result is bounded
/// before anything is appended so an oversized clipboard cannot force a huge allocation.
/// </summary>
public static class SnippetExpander
{
    /// <summary>Largest expanded text the palette and injector accept. Over it, expansion fails instead of truncating.</summary>
    public const int MaxExpandedLength = 32000;

    private const string DateToken = "{date}", TimeToken = "{time}", ClipboardToken = "{clipboard}";

    public static string Expand(string? text, DateTimeOffset now, string? clipboard)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder(Math.Min(text.Length, MaxExpandedLength));
        for (int i = 0; i < text.Length;)
        {
            if (Matches(text, i, DateToken))
            {
                Append(result, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); i += DateToken.Length; continue;
            }
            if (Matches(text, i, TimeToken))
            {
                Append(result, now.ToString("HH:mm", CultureInfo.InvariantCulture)); i += TimeToken.Length; continue;
            }
            if (Matches(text, i, ClipboardToken))
            {
                Append(result, clipboard ?? ""); i += ClipboardToken.Length; continue;
            }
            Append(result, text[i++]);
        }
        return result.ToString();
    }

    public static string Expand(SnippetDefinition snippet, DateTimeOffset now, string? clipboard) =>
        Expand(snippet?.Text, now, clipboard);

    // Length is checked before copying so an enormous clipboard string is rejected without being appended.
    private static void Append(StringBuilder result, string addition)
    {
        if (addition.Length > MaxExpandedLength - result.Length) throw TooLong();
        result.Append(addition);
    }

    private static void Append(StringBuilder result, char addition)
    {
        if (result.Length >= MaxExpandedLength) throw TooLong();
        result.Append(addition);
    }

    private static InvalidOperationException TooLong() => new(
        $"The expanded snippet would be longer than {MaxExpandedLength} characters. Shorten the snippet or the clipboard text.");

    private static bool Matches(string text, int index, string token) =>
        index + token.Length <= text.Length && text.AsSpan(index, token.Length).SequenceEqual(token);
}

/// <summary>
/// Builds inert snippet rows. Query never pastes or copies; only the returned actions do, with text
/// expanded once from the caller's context snapshot.
/// </summary>
public sealed class SnippetCommandSource(
    Func<IReadOnlyList<SnippetDefinition>> snapshot,
    Func<string, Task> paste,
    Func<string, Task>? copy = null,
    Func<SnippetContext>? context = null) : ICommandSource
{
    public string Name => "Snippets";

    public IEnumerable<CommandMatch> Query(string query)
    {
        string trimmed = query.Trim();
        foreach (var snippet in snapshot())
        {
            if (!SnippetRules.IsUsable(snippet)) continue;
            var name = CommandMatcher.Match(snippet.Name ?? "", trimmed);
            double keyword = CommandMatcher.Match(snippet.Keyword ?? "", trimmed).Score;
            if (trimmed.Length > 0 && name.Score == 0 && keyword == 0) continue;
            // Expand only when an action runs, so the paste uses the clipboard and clock at that moment.
            string ExpandedText()
            {
                var moment = context?.Invoke() ?? new SnippetContext(DateTimeOffset.Now);
                return SnippetExpander.Expand(snippet.Text, moment.Now, moment.ClipboardText);
            }
            var actions = new List<PaletteAction>
            {
                new("Paste", () => paste(ExpandedText()), "\uE77F", "Enter")
            };
            if (copy is not null) actions.Add(new("Copy", () => copy(ExpandedText()), "\uE8C8", "Ctrl+Enter"));
            yield return new(new($"snippet:{snippet.Id}", snippet.Name ?? "", SnippetRules.Preview((snippet.Keyword ?? "") + " · " + (snippet.Text ?? "")),
                CommandKind.Action, "\uE70F", () => paste(ExpandedText()), Synonyms: snippet.Keyword ?? "", ActionHint: "Paste",
                RecordUsage: false, NamedActions: actions),
                trimmed.Length == 0 ? 0 : Math.Max(name.Score, keyword), name.Highlights);
        }
    }
}
