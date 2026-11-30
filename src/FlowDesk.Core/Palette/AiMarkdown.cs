namespace FlowDesk.Core.Palette;

public sealed record AiTextSpan(string Text, bool Code = false, bool Bold = false, bool Italic = false, string? Link = null);
public enum AiBlockKind { Paragraph, Heading, ListItem, Quote, Table, Rule }
public sealed record AiTextBlock(IReadOnlyList<AiTextSpan> Spans, bool Code = false,
    AiBlockKind Kind = AiBlockKind.Paragraph, int Level = 0, string? Marker = null,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<AiTextSpan>>>? Rows = null);
public static class AiMarkdown
{
    public static IReadOnlyList<AiTextBlock> Parse(string text)
    {
        var result = new List<AiTextBlock>(); var paragraph = new List<string>(); bool code = false;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            // Bound native layout work too: pathological tiny blocks must not create thousands
            // of controls per streaming frame. The remainder stays readable as literal text.
            if (result.Count >= 256)
            { Flush(); result.Add(new([new(string.Join('\n', lines[index..]))])); break; }
            string line = lines[index];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { Flush(); code = !code; continue; }
            if (code) { paragraph.Add(line); continue; }
            if (string.IsNullOrWhiteSpace(line)) { Flush(); continue; }
            string trimmed = line.Trim();
            if (index + 1 < lines.Length && line.Contains('|') && TableDivider(lines[index + 1]))
            {
                Flush();
                var rows = new List<IReadOnlyList<IReadOnlyList<AiTextSpan>>> { Cells(line).Select(Inline).ToArray() };
                index++;
                while (rows.Count < 128 && index + 1 < lines.Length && lines[index + 1].Contains('|') && !string.IsNullOrWhiteSpace(lines[index + 1]))
                    rows.Add(Cells(lines[++index]).Select(Inline).ToArray());
                result.Add(new([], Kind: AiBlockKind.Table, Rows: rows));
            }
            else if (trimmed.Length >= 3 && trimmed.Where(c => !char.IsWhiteSpace(c)).ToArray() is var rule &&
                rule.Length >= 3 && rule.All(c => c == rule[0]) && rule[0] is '-' or '*' or '_')
            { Flush(); result.Add(new([], Kind: AiBlockKind.Rule)); }
            else if (Heading(line) is { } heading)
            { Flush(); result.Add(new(Inline(heading), Kind: AiBlockKind.Heading, Level: trimmed.TakeWhile(c => c == '#').Count())); }
            else if (ListItem(line) is { } listItem)
            { Flush(); result.Add(new(Inline(listItem.Content), Kind: AiBlockKind.ListItem, Level: Math.Min(2, (line.Length - line.TrimStart().Length) / 2), Marker: listItem.Marker)); }
            else if (trimmed.StartsWith('>'))
            { Flush(); result.Add(new(Inline(trimmed[1..].TrimStart()), Kind: AiBlockKind.Quote)); }
            else paragraph.Add(line);
        }
        Flush(); return result;
        void Flush()
        {
            if (paragraph.Count == 0) return;
            string content = string.Join('\n', paragraph); paragraph.Clear();
            result.Add(new(code ? [new(content, true)] : Inline(content), code));
        }
    }
    private static string[] Cells(string line) => line.Trim().Trim('|').Split('|').Select(c => c.Trim()).Take(16).ToArray();
    private static bool TableDivider(string line) => line.Contains('|') && Cells(line) is var cells && cells.Length > 0 &&
        cells.All(c => c.Trim(':') is var dash && dash.Length >= 3 && dash.All(ch => ch == '-'));
    public static bool SafeLink(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host);
    private static string? Heading(string line)
    {
        string text = line.TrimStart(); int hashes = 0;
        while (hashes < text.Length && text[hashes] == '#') hashes++;
        return hashes is >= 1 and <= 3 && hashes < text.Length && char.IsWhiteSpace(text[hashes]) ? text[hashes..].Trim() : null;
    }
    private static (string Marker, string Content)? ListItem(string line)
    {
        string text = line.TrimStart();
        if (text.StartsWith("- ") || text.StartsWith("* ") || text.StartsWith("+ ")) return ("•", text[2..]);
        int digits = 0;
        while (digits < Math.Min(9, text.Length) && char.IsAsciiDigit(text[digits])) digits++;
        return digits > 0 && digits + 1 < text.Length && text[digits] is '.' or ')' && char.IsWhiteSpace(text[digits + 1])
            ? (text[..digits] + ".", text[(digits + 1)..].TrimStart()) : null;
    }
    private static IReadOnlyList<AiTextSpan> Inline(string text) => new InlineParser(text).Parse(0, text.Length);
    // Deliberately small subset: no HTML or arbitrary XAML. A shared scan budget
    // and depth/run limits keep incomplete/adversarial streamed delimiters from quadratic work.
    private sealed class InlineParser(string text)
    {
        private int budget = text.Length * 4;
        public IReadOnlyList<AiTextSpan> Parse(int start, int end, bool bold = false, bool italic = false, int depth = 0)
        {
            var spans = new List<AiTextSpan>(); var plain = new System.Text.StringBuilder();
            for (int at = start; at < end;)
            {
                if (budget <= 0 || spans.Count >= 2048) { plain.Append(text[at..end]); break; }
                char current = text[at];
                if (current == '[' && depth < 4)
                {
                    int labelEnd = text.IndexOf("](", at + 1, end - at - 1, StringComparison.Ordinal);
                    budget -= labelEnd < 0 ? end - at : labelEnd - at;
                    int urlEnd = labelEnd >= 0 ? text.IndexOf(')', labelEnd + 2, end - labelEnd - 2) : -1;
                    if (labelEnd >= 0) budget -= urlEnd < 0 ? end - labelEnd : urlEnd - labelEnd;
                    if (urlEnd >= 0 && budget > 0)
                    {
                        Flush(); string url = text[(labelEnd + 2)..urlEnd];
                        spans.AddRange(Parse(at + 1, labelEnd, bold, italic, depth + 1).Select(s => s with { Link = SafeLink(url) ? url : null }));
                        at = urlEnd + 1; continue;
                    }
                }
                if (current == '\\' && at + 1 < end && text[at + 1] is '*' or '_' or '`' or '\\' or '[' or ']' or '(' or ')')
                { plain.Append(text[at + 1]); at += 2; continue; }
                string marker = current == '`' ? "`" : current is '*' or '_' ? new string(current, at + 1 < end && text[at + 1] == current ? 2 : 1) : "";
                bool underscoreInWord = current == '_' && at > start && Word(text[at - 1]);
                bool singleInWord = marker.Length == 1 && current != '`' && at > start && Word(text[at - 1]) && at + 1 < end && Word(text[at + 1]);
                if (marker.Length > 0 && at + marker.Length < end && !char.IsWhiteSpace(text[at + marker.Length]) &&
                    !underscoreInWord && !singleInWord && depth < 4 && Closing(marker, at + marker.Length, end) is int close && close >= 0)
                {
                    Flush();
                    if (current == '`') spans.Add(new(text[(at + 1)..close], true, bold, italic));
                    else spans.AddRange(Parse(at + marker.Length, close, bold || marker.Length == 2, italic || marker.Length == 1, depth + 1));
                    at = close + marker.Length;
                }
                else { plain.Append(current); at++; }
            }
            Flush(); return spans;
            void Flush() { if (plain.Length > 0) { spans.Add(new(plain.ToString(), Bold: bold, Italic: italic)); plain.Clear(); } }
        }
        private int Closing(string marker, int start, int end)
        {
            int cursor = start;
            while (cursor < end && budget > 0)
            {
                int close = text.IndexOf(marker, cursor, end - cursor, StringComparison.Ordinal);
                budget -= close < 0 ? end - cursor : close - cursor + marker.Length;
                if (close < 0 || budget < 0) return -1;
                if (marker.Length == 2)
                    while (close + 2 < end && text[close + 2] == marker[0]) close++;
                bool escaped = close > 0 && text[close - 1] == '\\';
                bool touchesWord = marker[0] == '_' && close + marker.Length < end && Word(text[close + marker.Length]);
                bool partOfDouble = marker.Length == 1 && marker[0] != '`' &&
                    ((close > start && text[close - 1] == marker[0]) || (close + 1 < end && text[close + 1] == marker[0]));
                if (!escaped && !touchesWord && !partOfDouble && close > start && !char.IsWhiteSpace(text[close - 1])) return close;
                cursor = close + marker.Length;
            }
            return -1;
        }
        private static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
}
