using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed class AiSelectionCommandSource(Func<AiSelectionOperation, Task> preview) : IAiContentSource
{
    public string Name => "AI selection actions";
    public IEnumerable<CommandMatch> Query(string query)
    {
        foreach (var operation in Enum.GetValues<AiSelectionOperation>())
        {
            string title = new AiSelectionSubmission(operation, "").Title;
            var match = CommandMatcher.Match(title, query.Trim());
            if (query.Trim().Length > 0 && match.Score == 0) continue;
            var item = new CommandItem("ai-selection:" + operation, title, "Selected text · Preview first; Enter again to send",
                CommandKind.Ai, "\uE945", () => preview(operation), KeepsPaletteOpen: true, RecordUsage: false);
            yield return new(item, match.Score, match.Highlights);
        }
    }
}

internal sealed class AiTemplateCommandSource(Func<IReadOnlyList<AiCommandDefinition>> snapshot,
    Func<AiCommandDefinition, string, Task> preview) : IAiContentSource, IModeCommandSource
{
    public string Name => "AI commands";
    public PaletteMode Mode => PaletteMode.Ai;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);
    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        string search = query.Trim();
        foreach (var command in snapshot())
        {
            string typed = AiCommandRules.QueryAfterName(command, search);
            var match = CommandMatcher.Match(command.Name, search);
            double keyword = command.Keyword.Length == 0 ? 0 : CommandMatcher.Match(command.Keyword, search).Score;
            bool exact = search.Equals(command.Name, StringComparison.OrdinalIgnoreCase) ||
                command.Keyword.Length > 0 && search.Equals(command.Keyword, StringComparison.OrdinalIgnoreCase);
            bool prefixed = typed.Length > 0 || exact;
            if (search.Length > 0 && !prefixed && match.Score == 0 && keyword == 0) continue;
            // In AI mode any free text stays an ordinary question: only an exact name/keyword may lead
            // over Ask AI. A {query} tail is still offered, just below Ask AI, so "ai reply …" asks AI.
            double score = mode == PaletteMode.Ai ? exact ? 2 : 0.5 :
                exact || typed.Length > 0 && command.Prompt.Contains("{query}", StringComparison.Ordinal) ? 2
                : Math.Max(match.Score, keyword);
            var item = new CommandItem("ai-command:" + command.Id, "AI · " + command.Name,
                (command.Input switch { AiCommandInput.SelectedText => "Selected text", AiCommandInput.Clipboard => "Clipboard", _ => "Typed text only" }) + " · Preview first",
                CommandKind.Ai, "\uE945", () => preview(command, typed), KeepsPaletteOpen: true);
            yield return new(item, score, []);
        }
    }
}
