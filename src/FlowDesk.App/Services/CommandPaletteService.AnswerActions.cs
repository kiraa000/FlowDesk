using FlowDesk.Core.Capture;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private async Task PasteAnswerAsync(string text)
    {
        if (disposed || !window.IsOpen || window.SelectionTransferInProgress) return;
        var target = SelectionDestination();
        var trace = new SelectionDiagnostics(); trace.Mark(SelectionStage.PasteStart);
        window.SelectionTransferInProgress = true;
        bool pasted = false;
        // Restoration failures are reported independently; they must not cause a second clipboard write.
        try { pasted = await Selection.PasteAsync(target, text, CancellationToken.None); }
        catch (Exception) { trace.Mark(SelectionStage.ReplaceError); }
        finally { window.SelectionTransferInProgress = false; }
        window.HidePalette();
        if (pasted) return;
        bool copied = false;
        try { clipboard.Copy(text); copied = true; } catch (Exception) { }
        trace.Mark(copied ? SelectionStage.CopyFallback : SelectionStage.CopyFallbackFailed);
        notify(copied
            ? "The app is unavailable or elevated. The answer was copied instead."
            : "The answer could not be pasted or copied. Open it in the answer view and copy it.");
    }
    /// <summary>"Microsoft Edge" instead of "msedge": the same exe display name the window list uses.</summary>
    private string TargetAppName(nint window, uint process)
    {
        try
        {
            var info = services.Windows.Get(window);
            if (info is not null && info.ProcessId == (int)process) return WorkspaceCapture.DisplayName(info);
        }
        catch (Exception) { }
        try { using var app = System.Diagnostics.Process.GetProcessById((int)process); return app.ProcessName; }
        catch (Exception) { return "previous app"; }
    }
}
