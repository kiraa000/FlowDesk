using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class SelectionPreviewTransactionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadyRequiresVerifiedForeground(bool restored)
    {
        int restores = 0;
        var result = await SelectionPreviewTransaction.CaptureAsync(new Fake(), new(1, 2, "Editor"), () => { restores++; return Task.FromResult(restored); }, default);
        Assert.Equal(restored, result.Ready); Assert.Equal(restored, result.ForegroundRestored); Assert.Equal(1, restores);
    }
    [Fact] public async Task FailedReadStillRestoresFocus()
    {
        int restores = 0;
        var result = await SelectionPreviewTransaction.CaptureAsync(new Fake { Fail = true }, new(1, 2, "Editor"), () => { restores++; return Task.FromResult(true); }, default);
        Assert.False(result.Ready); Assert.NotNull(result.Selection.Error); Assert.Equal(1, restores);
    }
    [Fact] public async Task CancelledReadRestoresBeforeCancellationEscapes()
    {
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        bool restored = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SelectionPreviewTransaction.CaptureAsync(new Fake(), new(1, 2, "Editor"), () => { restored = true; return Task.FromResult(true); }, cancel.Token));
        Assert.True(restored);
    }
    private sealed class Fake : ISelectionCapture
    {
        public bool Fail;
        public Task<SelectionResult> CaptureAsync(SelectionTarget target, CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Fail ? throw new InvalidOperationException() : Task.FromResult(new SelectionResult("text")); }
        public Task<bool> PasteAsync(SelectionTarget target, string text, CancellationToken token) => Task.FromResult(false);
    }
}
