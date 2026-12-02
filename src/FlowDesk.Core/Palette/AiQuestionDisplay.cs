namespace FlowDesk.Core.Palette;

/// <summary>
/// The visible label for an AI action: the action name plus a short quote of its input. The full
/// prompt still goes to the provider; only the conversation header and saved chat title use this.
/// </summary>
public static class AiQuestionDisplay
{
    public const int QuoteLength = 60;
    public static string Label(string action, string? text)
    {
        string quote = Quote(text);
        return quote.Length == 0 ? action : action + " · “" + quote + "”";
    }
    public static string Quote(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string first = text.Replace("\r\n", "\n").Split('\n')[0].Trim();
        first = string.Join(" ", first.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return first.Length <= QuoteLength ? first : first[..(QuoteLength - 1)] + "…";
    }
}
