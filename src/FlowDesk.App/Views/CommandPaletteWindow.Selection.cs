using FlowDesk.App.Services;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    public bool SelectionTransferInProgress { get; set; }
    public Func<string, Task>? ReplaceSelectionAnswer { get; set; }
    public bool CopyCompletedAnswer { get; set; }

    /// <summary>
    /// A selection read may have focused the target app (Ctrl+C fallback) or a third window may have taken
    /// the foreground. A preview is only ready when the palette itself owns the foreground again, so the
    /// next Enter can never land in the target app and delete or send the selected text. Uses the same
    /// bounded input-attachment path as opening; a failed restore is reported, never silently accepted.
    /// </summary>
    public async Task<bool> RestoreSelectionForegroundAsync(nint previous)
    {
        if (!IsOpen) return false;
        var trace = new SelectionDiagnostics();
        long epoch = openEpoch;
        activationPending = true;
        try
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                if (!IsOpen || openEpoch != epoch) return false;
                nint foreground = GetForegroundWindow();
                if (foreground != hwnd && foreground != previous && foreground != 0) return false;
                Activate();
                RequestForegroundWithInputAttachment();
                await Task.Delay(25);
                if (GetForegroundWindow() != hwnd) continue;
                bool focused = contentPreviewLanguageBox is { } language ? language.Focus(Microsoft.UI.Xaml.FocusState.Programmatic) :
                    contentPreview is not null ? AnswerBody.Focus(Microsoft.UI.Xaml.FocusState.Programmatic) : SearchBox.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
                if (focused && GetForegroundWindow() == hwnd)
                {
                    foregroundAcquired = true;
                    trace.Mark(SelectionStage.ForegroundRestored);
                    return true;
                }
            }
            trace.Mark(SelectionStage.ForegroundFailed);
            return false;
        }
        finally { if (openEpoch == epoch) activationPending = false; }
    }
}
