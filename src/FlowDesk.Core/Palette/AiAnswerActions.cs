namespace FlowDesk.Core.Palette;

public sealed record AiCodeBlock(string Language, string Text);
public enum AiAnswerActionKind { Paste, CopyCode, SaveSnippet }
public sealed record AiAnswerAction(AiAnswerActionKind Kind, string Title, string Text);

public static class AiAnswerActions
{
    public static IReadOnlyList<AiCodeBlock> ExtractCode(string answer)
    {
        var blocks = new List<AiCodeBlock>();
        var body = new List<string>();
        char fence = '\0'; int length = 0; string language = "";
        foreach (string raw in answer.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            int indent = raw.TakeWhile(c => c == ' ').Count();
            string line = indent <= 3 ? raw[indent..] : raw;
            int count = line.Length == 0 ? 0 : line.TakeWhile(c => c == line[0]).Count();
            if (fence != '\0')
            {
                if (indent <= 3 && line.Length > 0 && line[0] == fence && count >= length && string.IsNullOrWhiteSpace(line[count..]))
                {
                    blocks.Add(new(language, string.Join("\n", body))); body.Clear(); fence = '\0';
                }
                else body.Add(raw);
            }
            else if (indent <= 3 && line.Length > 0 && line[0] is '`' or '~' && count >= 3)
            {
                string info = line[count..].Trim();
                if (line[0] == '`' && info.Contains('`')) continue;
                fence = line[0]; length = count;
                string tag = info.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                language = tag.Length <= 32 && tag.All(c => char.IsLetterOrDigit(c) || c is '#' or '+' or '-' or '_' or '.') ? tag : "";
            }
        }
        // An unfinished streamed fence is never a copyable code block.
        return blocks;
    }
    public static IReadOnlyList<AiAnswerAction> Create(string answer, string app, bool streaming = false)
    {
        if (streaming || string.IsNullOrWhiteSpace(answer)) return [];
        var actions = new List<AiAnswerAction> { new(AiAnswerActionKind.Paste, "Paste into " + app, answer) };
        var blocks = ExtractCode(answer);
        for (int i = 0; i < blocks.Count; i++)
            actions.Add(new(AiAnswerActionKind.CopyCode, blocks.Count == 1 ? "Copy code" :
                "Copy code block " + (i + 1) + (blocks[i].Language.Length == 0 ? "" : " (" + blocks[i].Language + ")"), blocks[i].Text));
        actions.Add(new(AiAnswerActionKind.SaveSnippet, "Save as snippet", answer));
        return actions;
    }
    public static string SnippetName(string question)
    {
        string name = string.Join(" ", question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 ? "AI answer" : name[..Math.Min(name.Length, SnippetRules.MaxNameLength)];
    }
}
