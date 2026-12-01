namespace FlowDesk.App.Services;

/// <summary>
/// Opt-in website-blocking diagnostics: FLOWDESK_FOCUS_DIAGNOSTICS_LOG=&lt;file&gt;. No-op when unset.
/// Callers pass stage names and durations only; URLs, hosts, domains and titles must never be written.
/// </summary>
internal static class FocusSiteDiagnostics
{
    private static readonly object Gate = new();
    private static readonly string? Path =
        Environment.GetEnvironmentVariable("FLOWDESK_FOCUS_DIAGNOSTICS_LOG") is { Length: > 0 } value ? value : null;

    internal static bool Enabled => Path is not null;

    internal static void Write(string message)
    {
        if (Path is null) return;
        try
        {
            lock (Gate)
                File.AppendAllText(Path, DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
        }
        catch (Exception) { /* diagnostics never disturb Focus */ }
    }
}
