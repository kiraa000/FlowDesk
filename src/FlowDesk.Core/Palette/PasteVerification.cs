namespace FlowDesk.Core.Palette;

public enum PasteReadState { Unavailable, Read, NoTextPattern }
public sealed record PasteReadResult(PasteReadState State, string? Text = null);
public static class PasteVerification
{
    public static async Task<bool> VerifyAsync(Func<Task<PasteReadResult>> read, string expected, CancellationToken token, TimeSpan? timeout = null)
    {
        try { return Accepts(await read().WaitAsync(timeout ?? TimeSpan.FromMilliseconds(700), token), expected); }
        catch (Exception) { return false; }
    }
    public static bool Accepts(PasteReadResult result, string expected) =>
        result.State == PasteReadState.NoTextPattern || result.State == PasteReadState.Read &&
        result.Text?.Replace("\r\n", "\n", StringComparison.Ordinal) == expected.Replace("\r\n", "\n", StringComparison.Ordinal);
}

public interface ISelectionClipboardBackup : IDisposable
{
    void RecordSequence(uint sequence);
    Task RestoreAsync();
}
