using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal interface IAiContentSource : ICommandSource { }

/// <summary>
/// One palette source for the content work: AI text actions, the explicit AI safe-action entry and
/// saved snippets. Query only reads immutable snapshots; clipboard, placeholders and network work
/// start from an explicit action.
/// </summary>
internal sealed class PaletteContentSource(
    IReadOnlyList<ICommandSource> sources,
    Func<ColorFormats, Task>? previewColor = null) : IModeCommandSource
{
    public string Name => "Content and tools";
    // Commands still searches every sub-source; AI mode only reaches the safe-action planner.
    public PaletteMode Mode => PaletteMode.Ai;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);
    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        foreach (var source in sources)
        {
            if (mode == PaletteMode.Ai && source is not (AiSafeActionCommandSource or AiFileFindCommandSource or AiTextCommandSource or IAiContentSource)) continue;
            IReadOnlyList<CommandMatch> batch;
            try
            {
                batch = (source is IModeCommandSource contextual ? contextual.Query(query, mode) : source.Query(query)).ToArray();
            }
            catch (Exception) { continue; } // One content source must not hide the others.
            foreach (var match in batch) yield return WithColorPreview(match);
        }
    }

    private CommandMatch WithColorPreview(CommandMatch match)
    {
        if (previewColor is null || !match.Item.Id.StartsWith("color:", StringComparison.Ordinal)) return match;
        if (!ColorConverter.TryConvert(match.Item.Title, out var formats, out _) || formats is null) return match;
        var actions = match.Item.Actions.ToList();
        // Enter must keep copying the row's own format; preview is appended after every copy action.
        actions.Add(new PaletteAction("Preview colour", () => previewColor(formats), "\uE790", KeepsPaletteOpen: true));
        return match with { Item = match.Item with { NamedActions = actions } };
    }
}

/// <summary>Global clipboard text rows. Nothing is read until the row's action runs.</summary>
internal sealed class AiTextCommandSource(Func<AiTextSubmission, Task> preview, Func<string>? readClipboard = null) : ICommandSource
{
    private static readonly (AiTextOperation Operation, string Title, string Synonyms)[] Rows =
    [
        (AiTextOperation.Summarise, "Summarise clipboard", "summarize summary clipboard ai text"),
        (AiTextOperation.Rewrite, "Rewrite clipboard", "rephrase improve clipboard ai text"),
        (AiTextOperation.Explain, "Explain clipboard", "explain clipboard ai text"),
        (AiTextOperation.Translate, "Translate clipboard to", "translate clipboard ai text language")
    ];

    public string Name => "AI text actions";

    public IEnumerable<CommandMatch> Query(string query)
    {
        string trimmed = query.Trim();
        string language = TranslateLanguage(trimmed);
        foreach (var (operation, baseTitle, synonyms) in Rows)
        {
            string title = operation == AiTextOperation.Translate ? baseTitle + " " + language : baseTitle;
            var match = CommandMatcher.Match(title, trimmed);
            double alias = CommandMatcher.Match(synonyms, trimmed).Score;
            if (trimmed.Length > 0 && match.Score == 0 && alias == 0) continue;
            string languageValue = operation == AiTextOperation.Translate ? language : "";
            var item = new CommandItem("ai-text:" + operation, title,
                "Clipboard text · Preview first; Enter again to send", CommandKind.Ai, "\uE945",
                () => preview(new AiTextSubmission(operation, (readClipboard ?? ClipboardTextReader.ReadExplicit)(), languageValue)),
                ActionHint: "Preview", KeepsPaletteOpen: true, RecordUsage: false);
            yield return new(item, trimmed.Length == 0 ? 0 : Math.Max(match.Score, alias * .85), match.Highlights);
        }
    }

    private static string TranslateLanguage(string query)
    {
        int at = query.LastIndexOf(" to ", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return "English";
        string language = query[(at + 4)..].Trim().Trim('"', '\'');
        return language.Length is > 0 and <= 80 && !language.Any(char.IsControl) ? language : "English";
    }
}

/// <summary>
/// The safe-action planner: an explicit Commands entry ("ai safe actions …") and, in AI mode, one
/// "Plan safe actions" row for any typed request. Building a plan never runs it.
/// </summary>
internal sealed class AiSafeActionCommandSource(Func<string, Task> plan) : IModeCommandSource
{
    private const string CommandsPrefix = "ai safe actions";
    private const string AiPrefix = "safe actions";
    // Ask AI scores 1 in AI mode, so answers stay the default selection and planning is explicit.
    private const double AiPlanScore = 0.5;

    public string Name => "AI safe actions";
    public PaletteMode Mode => PaletteMode.Ai;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);

    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        string trimmed = (query ?? "").Trim();
        if (mode == PaletteMode.Ai)
        {
            string request = StripPrefix(trimmed, AiPrefix) ?? trimmed;
            yield return request.Length == 0 ? HowToRow() : PlanRow(request, AiPlanScore);
            yield break;
        }
        if (StripPrefix(trimmed, CommandsPrefix) is not { Length: > 0 } explicitRequest) yield break;
        yield return PlanRow(explicitRequest, 1_000);
    }

    /// <summary>Null when the prefix is absent; empty when the user typed only the prefix.</summary>
    private static string? StripPrefix(string text, string prefix)
    {
        if (text.Equals(prefix, StringComparison.OrdinalIgnoreCase)) return "";
        return text.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase) ? text[(prefix.Length + 1)..].Trim() : null;
    }

    private CommandMatch PlanRow(string request, double score)
    {
        var item = new CommandItem("ai-safe-actions", "Plan safe actions: " + request,
            "Plan first · Nothing runs until you confirm", CommandKind.Ai, "\uE945",
            () => plan(request), ActionHint: "Plan", KeepsPaletteOpen: true, RecordUsage: false, LeadsResults: true);
        return new(item, score, []);
    }

    private static CommandMatch HowToRow()
    {
        var item = new CommandItem("ai-safe-actions:help", "Plan safe actions",
            "Type a request, e.g. \"turn on dark theme\". Nothing runs until you review the plan.",
            CommandKind.Ai, "\uE945", () => Task.CompletedTask, ActionHint: "Type a request",
            RecordUsage: false, NamedActions: []);
        return new(item, AiPlanScore, []);
    }
}

/// <summary>
/// Saved snippets. Placeholders are expanded when the row's Paste/Copy action runs, never while typing,
/// and the clipboard is read only for a snippet that contains {clipboard}.
/// </summary>
internal sealed class PaletteSnippetSource(
    Func<IReadOnlyList<SnippetDefinition>> snapshot,
    Func<string, Task> paste,
    Func<string, Task> copy,
    Action<string>? notify = null) : ICommandSource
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
            string raw = snippet.Text ?? "";
            Func<Task> Run(bool pasteMode) => () =>
            {
                string? clipboard = raw.Contains("{clipboard}", StringComparison.Ordinal) ? ClipboardTextReader.ReadForSnippet() : null;
                string text;
                // Over the expansion bound: say so (same text as keyboard expansion), not "app or file missing".
                try { text = SnippetExpander.Expand(snippet, DateTimeOffset.Now, clipboard); }
                catch (InvalidOperationException ex) { notify?.Invoke(ex.Message); return Task.CompletedTask; }
                return pasteMode ? paste(text) : copy(text);
            };
            var actions = new List<PaletteAction>
            {
                new("Paste", Run(true), "\uE77F", "Enter"),
                new("Copy", Run(false), "\uE8C8", "Ctrl+Enter")
            };
            yield return new(new($"snippet:{snippet.Id}", snippet.Name ?? "",
                SnippetRules.Preview((snippet.Keyword ?? "") + " · " + raw), CommandKind.Action, "\uE70F",
                Run(true), Synonyms: snippet.Keyword ?? "", ActionHint: "Paste", RecordUsage: false,
                NamedActions: actions), trimmed.Length == 0 ? 0 : Math.Max(name.Score, keyword), name.Highlights);
        }
    }
}
