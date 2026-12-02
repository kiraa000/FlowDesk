using FlowDesk.Core.Palette;
using FlowDesk.App.Views;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private ISelectionCapture? selectionCapture;
    private CancellationTokenSource? selectionRead;
    private nint capturedFocus;
    private ISelectionCapture Selection => selectionCapture ??= new GuardedSelectionCapture(new SelectionCapture(clipboard, window.Handle, notify));
    private SelectionTarget SelectionDestination() => new(capturedTarget, capturedProcess, window.PreviousAppName, capturedFocus);

    private async Task<SelectionResult> ReadSelectionAsync(SelectionTarget target, long previewVersion)
    {
        selectionRead?.Cancel();
        using var request = new CancellationTokenSource();
        selectionRead = request;
        new SelectionDiagnostics().Mark(SelectionStage.CaptureStart);
        try
        {
            var read = await SelectionPreviewTransaction.CaptureAsync(Selection, target,
                () => window.IsContentPreview(previewVersion) ? window.RestoreSelectionForegroundAsync(target.Window) : Task.FromResult(false), request.Token);
            if (!read.ForegroundRestored && window.IsContentPreview(previewVersion))
            {
                window.CloseContentPreview();
                window.HidePalette();
                showMain();
                notify("Selection preview cancelled: the palette could not regain keyboard focus. Open the palette and try again.");
            }
            return read.Selection;
        }
        finally { if (ReferenceEquals(selectionRead, request)) selectionRead = null; }
    }

    private async Task ShowSelectionPreviewAsync(AiSelectionOperation operation)
    {
        if (disposed || !window.IsOpen) return;
        var target = SelectionDestination();
        long version = window.ShowContentPreview(new("Selected text", "Reading selection…", "Nothing has been sent.",
            "Esc · Cancel", null, KeepVisibleOnDeactivation: true));
        SelectionResult result;
        try { result = await ReadSelectionAsync(target, version); }
        catch (Exception) { result = new(Error: "The selection could not be safely read or the clipboard restored. Use the clipboard action instead."); }
        // Never steal focus from a third window or resurrect a closed preview.
        if (!window.IsContentPreview(version)) return;
        if (result.Error is { } error)
        {
            window.UpdateContentPreview(version, new("Selected text", error,
                "Enter previews the clipboard version instead. Nothing has been sent." + (result.Notice.Length == 0 ? "" : "\n\n" + result.Notice), "Enter · Use clipboard   Esc · Cancel",
                () => PreviewClipboardSelectionActionAsync(operation, target)));
            return;
        }
        ShowSelectionSubmission(new(operation, result.Text), target, version, notice: result.Notice);
    }

    private Task PreviewClipboardSelectionActionAsync(AiSelectionOperation operation, SelectionTarget target)
    {
        var submission = new AiSelectionSubmission(operation, ClipboardTextReader.ReadExplicit());
        long version = window.ShowContentPreview(new(submission.Title + " · Clipboard", "Preparing preview…", "Nothing was sent.", "Esc · Cancel", null));
        if (submission.Error is { } error)
            window.UpdateContentPreview(version, new(submission.Title + " · Clipboard", error, "Copy text and try again.", "Esc · Close", null));
        else ShowSelectionSubmission(submission, target, version, allowReplace: false);
        return Task.CompletedTask;
    }

    private void ShowSelectionSubmission(AiSelectionSubmission submission, SelectionTarget target, long version, bool allowReplace = true, string notice = "")
    {
        var configuration = Volatile.Read(ref ai);
        string preview = new AiTextSubmission(AiTextOperation.Rewrite, submission.Text).Preview;
        Func<Task>? send = configuration.Configured ? () => SendSelectionAsync(submission, target, allowReplace) : null;
        window.UpdateContentPreview(version, new(submission.Title + (allowReplace ? "" : " · Clipboard"),
            configuration.Configured ? "Press Enter to send. Nothing has been sent yet." : "Add an AI key in Settings to send.",
            preview + (configuration.Configured ? "\nModel " + configuration.Options.Model : "") + (notice.Length == 0 ? "" : "\n\n" + notice),
            "Enter · Send   Esc · Cancel", send,
            Language: submission.Operation == AiSelectionOperation.Translate ? submission.Language : null,
            SubmitLanguage: submission.Operation == AiSelectionOperation.Translate && configuration.Configured ? language =>
            {
                var translated = submission with { Language = language.Trim() };
                if (translated.Error is { } error) { window.SetContentPreviewStatus(version, error); return Task.CompletedTask; }
                return SendSelectionAsync(translated, target, allowReplace);
            } : null));
    }

    private async Task SendSelectionAsync(AiSelectionSubmission submission, SelectionTarget target, bool allowReplace = true)
    {
        var configuration = Volatile.Read(ref ai);
        if (disposed || !configuration.Configured || submission.Error is not null) return;
        window.CloseContentPreview();
        await window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials, machineContext: MachineContext),
            submission.Prompt, AiQuestionDisplay.Label(submission.Title, submission.Text));
        if (allowReplace && submission.ReplacesSelection) ConfigureSelectionReplacement(target, submission.Text);
    }

    private void ConfigureSelectionReplacement(SelectionTarget target, string original)
    {
        window.ReplaceSelectionAnswer = async text =>
            {
                if (disposed || window.SelectionTransferInProgress) return;
                window.ReplaceSelectionAnswer = null;
                window.SelectionTransferInProgress = true;
                try { await ReplaceSelectionAsync(target, original, text); }
                finally { window.SelectionTransferInProgress = false; }
                window.HidePalette();
            };
    }

    /// <summary>
    /// A replacement only runs when the same text is still selected. Every exit, including an unreadable
    /// selection or a rejected paste, exposes a visible Copy fallback: a silent close loses the answer.
    /// </summary>
    private async Task<bool> ReplaceSelectionAsync(SelectionTarget target, string original, string text)
    {
        var trace = new SelectionDiagnostics(); trace.Mark(SelectionStage.ReplaceStart);
        bool pasted = false;
        try
        {
            var current = await Selection.CaptureAsync(target, CancellationToken.None);
            if (current.Error is not null) trace.Mark(SelectionStage.ReplaceReadFailed);
            else if (!SelectionTextRules.Same(current.Text, original)) trace.Mark(SelectionStage.ReplaceSelectionChanged);
            else
            {
                trace.Mark(SelectionStage.PasteStart);
                // The capture contract reports restore failures independently of the paste result.
                pasted = await Selection.PasteAsync(target, text, CancellationToken.None);
                if (!pasted) trace.Mark(SelectionStage.PasteRejected);
            }
        }
        catch (Exception) { trace.Mark(SelectionStage.ReplaceError); }
        if (pasted) return true;
        bool copied = false;
        try { clipboard.Copy(text); copied = true; } catch (Exception) { }
        trace.Mark(copied ? SelectionStage.CopyFallback : SelectionStage.CopyFallbackFailed);
        notify(copied
            ? "Selected text changed or the app is unavailable. The answer was copied instead."
            : "The answer could not be replaced or copied. Open it in the answer view and copy it.");
        return false;
    }
}
