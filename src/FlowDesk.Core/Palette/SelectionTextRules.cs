namespace FlowDesk.Core.Palette;

/// <summary>UIA and the clipboard disagree about CRLF; comparisons never treat a line ending as a change.</summary>
public static class SelectionTextRules
{
    public static bool Same(string left, string right) =>
        string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
    public static string Normalize(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
}
