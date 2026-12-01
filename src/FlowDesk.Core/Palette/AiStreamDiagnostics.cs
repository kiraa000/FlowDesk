namespace FlowDesk.Core.Palette;

/// <summary>Env-gated AI stream shape log used to diagnose provider tool events. The path is read once
/// per request; when the variable is unset or not absolute nothing is formatted or written. Only key
/// names, an event type, finish_reason and an annotation count are written: never content, reasoning,
/// URLs, titles, questions, headers or credentials.</summary>
internal static class AiStreamDiagnostics
{
    internal const string Variable = "FLOWDESK_AI_DIAGNOSTICS_LOG";
    private static readonly object Gate = new();

    public static string? TryOpen()
    {
        string? path = Environment.GetEnvironmentVariable(Variable);
        return string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ? null : path;
    }

    public static void WriteRequest(string path, AiProviderKind provider, bool tools) =>
        Write(path, $"ai request provider={provider} tools={(tools ? "yes" : "no")}");

    public static void WriteChunk(string path, string shape) => Write(path, "ai chunk " + shape);

    private static void Write(string path, string detail)
    {
        string line = $"{DateTimeOffset.UtcNow:O} {detail}{Environment.NewLine}";
        try { lock (Gate) File.AppendAllText(path, line); }
        catch (Exception) { /* optional diagnostics never disturb an answer */ }
    }
}
