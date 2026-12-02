using System.Diagnostics;
using System.Globalization;

namespace FlowDesk.App.Services;

internal enum SelectionStage
{
    UiaStart, UiaBusy, TargetUnavailable, GuiFocusUnavailable, SavedFocusUsed, NativeFocusResolved,
    NativeFocusUnresolved, FocusedChildResolved, PasswordUnknown, PasswordProtected, PatternUnavailable,
    SelectionRanges, CollapsedRange, TextRead, UiaSuccess, UiaError, FocusChanged, CaptureStart,
    ForegroundRestored, ForegroundFailed, ReplaceStart, ReplaceReadFailed, ReplaceSelectionChanged,
    PasteStart, PasteAccepted, PasteRejected, PasteUnconfirmed, ReplaceError, CopyFallback, CopyFallbackFailed
}

/// <summary>Opt-in only. Enum stage + elapsed ms; no text, titles, process ids, paths or exceptions.</summary>
internal sealed class SelectionDiagnostics
{
    private static readonly object gate = new();
    private readonly long started = Stopwatch.GetTimestamp();
    internal static string Format(SelectionStage stage, double milliseconds) =>
        stage + " " + Math.Max(0, milliseconds).ToString("F0", CultureInfo.InvariantCulture) + "ms";
    public void Mark(SelectionStage stage)
    {
        string? path = Environment.GetEnvironmentVariable("FLOWDESK_SELECTION_DIAGNOSTICS_LOG");
        if (string.IsNullOrWhiteSpace(path)) return;
        try { lock (gate) File.AppendAllText(path, Format(stage, Stopwatch.GetElapsedTime(started).TotalMilliseconds) + Environment.NewLine); }
        catch (Exception) { } // Diagnostics never affect focus, clipboard restoration or fallback.
    }
}
