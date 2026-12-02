using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>Discovery only. Querying never calls a provider or reads files.</summary>
internal sealed class AiFileFindCommandSource(Func<string, Task> preview) : IModeCommandSource
{
    public string Name => "AI file finder";
    public PaletteMode Mode => PaletteMode.Ai;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);
    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        string text = query.Trim(), words = AiFileFinder.PrefixRequest(text) ?? text;
        bool explicitPrefix = AiFileFinder.PrefixRequest(text) is not null;
        if (mode != PaletteMode.Ai && !explicitPrefix && !AiFileFinder.LooksLikeFileRequest(text)) yield break;
        if (words.Length == 0)
        {
            yield return new(new("ai-find:help", "Find files", "Type a file request; only your words and today's date go to AI",
                CommandKind.Ai, "\uE721", () => Task.CompletedTask, NamedActions: [], RecordUsage: false), .4, []);
            yield break;
        }
        var run = new Func<Task>(() => preview(words));
        var action = new PaletteAction("Preview file request", run, "\uE721", "Enter", KeepsPaletteOpen: true, RequiresEnter: true);
        yield return new(new("ai-find:request", mode == PaletteMode.Ai ? "Find files: " + words : "Find files with AI: " + words,
            "Preview what will be sent · File results stay on this PC", CommandKind.Ai, "\uE721", run,
            KeepsPaletteOpen: true, RecordUsage: false, NamedActions: [action], LeadsResults: explicitPrefix), explicitPrefix ? 1200 : .4, []);
    }
}
