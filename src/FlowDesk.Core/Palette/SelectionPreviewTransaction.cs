namespace FlowDesk.Core.Palette;

public sealed record SelectionPreviewResult(SelectionResult Selection, bool ForegroundRestored)
{
    public bool Ready => ForegroundRestored && Selection.Error is null;
}

/// <summary>A read is not a ready preview until the palette has verified its foreground and keyboard focus.</summary>
public static class SelectionPreviewTransaction
{
    public static async Task<SelectionPreviewResult> CaptureAsync(ISelectionCapture capture, SelectionTarget target,
        Func<Task<bool>> restoreForeground, CancellationToken token)
    {
        SelectionResult result;
        try { result = await capture.CaptureAsync(target, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { result = new(Error: "Selection capture cancelled."); }
        catch (Exception) { result = new(Error: "The selection could not be safely read or the clipboard restored. Use the clipboard action instead."); }
        bool restored;
        try { restored = await restoreForeground(); }
        catch (Exception) { restored = false; }
        token.ThrowIfCancellationRequested();
        return new(result, restored);
    }
}
