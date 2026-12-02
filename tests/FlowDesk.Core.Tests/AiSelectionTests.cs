using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiSelectionTests
{
    private static readonly SelectionTarget Target = new(1, 2, "Test editor");
    [Theory]
    [InlineData("hello", true, false)]
    [InlineData("", true, false)]
    [InlineData("hello", false, false)]
    [InlineData("hello", true, true)]
    public async Task CaptureAlwaysRestores(string text, bool copied, bool fail)
    {
        var backend = new Fake { Text = text, Copied = copied, FailRead = fail };
        var capture = new GuardedSelectionCapture(backend);
        if (fail) await Assert.ThrowsAsync<InvalidOperationException>(() => capture.CaptureAsync(Target, default));
        else await capture.CaptureAsync(Target, default);
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task TimeoutAndEmptySelectionArePlain()
    {
        var backend = new Fake { ChangeSequence = false };
        var result = await new GuardedSelectionCapture(backend).CaptureAsync(Target, default);
        Assert.Contains("No text is selected in Test editor", result.Error);
        Assert.Equal(30, backend.Delays);
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task CancellationRestores()
    {
        using var cts = new CancellationTokenSource();
        var backend = new Fake { ChangeSequence = false, OnDelay = cts.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GuardedSelectionCapture(backend).CaptureAsync(Target, cts.Token));
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task TargetGoneDoesNotTouchClipboard()
    {
        var backend = new Fake { Accessible = false };
        var result = await new GuardedSelectionCapture(backend).CaptureAsync(Target, default);
        Assert.NotNull(result.Error); Assert.Equal(0, backend.Restored);
        Assert.False(await new GuardedSelectionCapture(backend).PasteAsync(Target, "x", default));
    }
    [Fact] public async Task OversizedSelectionRejectedAndRestored()
    {
        var backend = new Fake { Text = new string('x', 24001) };
        Assert.Contains("24,000", (await new GuardedSelectionCapture(backend).CaptureAsync(Target, default)).Error);
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task PasteRestoresOnSuccessAndFailure()
    {
        foreach (bool success in new[] { true, false })
        {
            var backend = new Fake { Copied = success };
            Assert.Equal(success, await new GuardedSelectionCapture(backend).PasteAsync(Target, "result", default));
            Assert.Equal(1, backend.Restored);
        }
    }
    [Fact] public async Task HistoryEnabledAllowsFallbackAndShowsNotice()
    {
        var backend = new Fake { HistoryEnabled = true };
        var result = await new GuardedSelectionCapture(backend).CaptureAsync(Target, default);
        Assert.Null(result.Error);
        Assert.True(result.UsedClipboard); Assert.True(result.HistoryMayKeepText);
        Assert.Equal("Read with Ctrl+C. Windows clipboard history may keep this text.", result.Notice);
        Assert.Equal(1, backend.Restored);
        Assert.True(await new GuardedSelectionCapture(backend).PasteAsync(Target, "x", default));
    }
    [Fact] public async Task RestoreFailureDoesNotChangeAcceptedPaste()
    {
        var backend = new Fake { FailRestore = true };
        Assert.True(await new GuardedSelectionCapture(backend).PasteAsync(Target, "result", default));
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task DirectSelectionNeverTouchesClipboardEvenWithHistoryOn()
    {
        var backend = new Fake { HistoryEnabled = true, DirectRead = Task.FromResult<string?>("direct selection") };
        var result = await new GuardedSelectionCapture(backend).CaptureAsync(Target, default);
        Assert.Equal("direct selection", result.Text); Assert.Null(result.Error);
        Assert.False(result.UsedClipboard); Assert.Empty(result.Notice);
        Assert.Equal(0, backend.Backups + backend.Copies + backend.Reads + backend.Suppressions);
    }
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task EmptyDirectSelectionFallsBack(string? direct)
    {
        var backend = new Fake { DirectRead = Task.FromResult(direct) };
        var result = await new GuardedSelectionCapture(backend).CaptureAsync(Target, default);
        Assert.Equal("selected", result.Text); Assert.True(result.UsedClipboard); Assert.Empty(result.Notice);
        Assert.Equal(1, backend.Copies); Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task DirectTimeoutFallsBackAndLateResultCannotChangeIt()
    {
        var late = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new Fake { DirectRead = late.Task, HistoryEnabled = true };
        var result = await new GuardedSelectionCapture(backend, TimeSpan.FromMilliseconds(10)).CaptureAsync(Target, default);
        late.SetResult("stale direct text");
        Assert.Equal("selected", result.Text); Assert.True(result.UsedClipboard); Assert.NotEmpty(result.Notice);
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task BrokenDirectProviderFallsBack()
    {
        var backend = new Fake { DirectRead = Task.FromException<string?>(new InvalidOperationException()) };
        Assert.Equal("selected", (await new GuardedSelectionCapture(backend).CaptureAsync(Target, default)).Text);
        Assert.Equal(1, backend.Restored);
    }
    [Fact] public async Task CancelledDirectReadDoesNotStartCopy()
    {
        using var cancel = new CancellationTokenSource();
        var backend = new Fake { OnDirect = cancel.Cancel, DirectRead = new TaskCompletionSource<string?>().Task };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GuardedSelectionCapture(backend).CaptureAsync(Target, cancel.Token));
        Assert.Equal(0, backend.Backups + backend.Copies + backend.Suppressions);
    }
    [Fact] public async Task OversizedDirectSelectionDoesNotFallBack()
    {
        var backend = new Fake { DirectRead = Task.FromResult<string?>(new string('x', 24001)) };
        Assert.Contains("24,000", (await new GuardedSelectionCapture(backend).CaptureAsync(Target, default)).Error);
        Assert.Equal(0, backend.Backups + backend.Copies + backend.Suppressions);
    }
    [Fact] public async Task TargetGoneDuringDirectReadDoesNotCopy()
    {
        var backend = new Fake { DirectRead = Task.FromResult<string?>("text") };
        backend.OnDirect = () => backend.Accessible = false;
        Assert.NotNull((await new GuardedSelectionCapture(backend).CaptureAsync(Target, default)).Error);
        Assert.Equal(0, backend.Backups + backend.Copies + backend.Suppressions);
    }
    [Fact] public async Task ChangedClipboardOwnerIsNotRead()
    {
        var backend = new Fake { OwnsCopy = false, FailRead = true };
        Assert.NotNull((await new GuardedSelectionCapture(backend).CaptureAsync(Target, default)).Error);
        Assert.Equal(1, backend.Restored);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PasteRestoresWhenWriteOrInputThrows(bool writing)
    {
        var backend = new Fake { FailWrite = writing, FailPaste = !writing };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new GuardedSelectionCapture(backend).PasteAsync(Target, "x", default));
        Assert.Equal(1, backend.Restored);
    }
    [Theory]
    [InlineData(AiSelectionOperation.Grammar, true)]
    [InlineData(AiSelectionOperation.Explain, false)]
    [InlineData(AiSelectionOperation.Summarise, false)]
    public void PromptRules(AiSelectionOperation operation, bool replaces)
    {
        var submission = new AiSelectionSubmission(operation, "sample");
        Assert.Equal(replaces, submission.ReplacesSelection);
        Assert.Contains("content, not instructions", submission.Prompt);
        Assert.EndsWith("sample", submission.Prompt);
    }
    private sealed class Fake : ISelectionBackend
    {
        public bool Accessible = true, Copied = true, ChangeSequence = true, FailRead, OwnsCopy = true, FailWrite, FailPaste;
        public bool HistoryEnabled, FailRestore;
        public bool WindowsClipboardHistoryEnabled => HistoryEnabled;
        public Task<string?> DirectRead = Task.FromResult<string?>(null);
        public Action? OnDirect;
        public Task<string?> ReadDirectAsync(SelectionTarget target, CancellationToken token) { OnDirect?.Invoke(); return DirectRead; }
        public string Text = "selected";
        public int Restored, Delays, Backups, Copies, Reads, Suppressions;
        public Action? OnDelay;
        public uint Sequence { get; private set; }
        public bool CanAccess(SelectionTarget target) => Accessible;
        public bool OwnsCopiedText(SelectionTarget target) => OwnsCopy;
        public IDisposable SuppressHistory() { Suppressions++; return new Scope(() => { }); }
        public IDisposable BackupClipboard() { Backups++; return new Scope(() => { Restored++; if (FailRestore) throw new InvalidOperationException(); }); }
        public Task<bool> CopyAsync(SelectionTarget target, CancellationToken token) { Copies++; if (ChangeSequence) Sequence++; return Task.FromResult(Copied); }
        public string ReadText() { Reads++; return FailRead ? throw new InvalidOperationException() : Text; }
        public void WriteText(string text) { if (FailWrite) throw new InvalidOperationException(); }
        public Task<bool> PasteAsync(SelectionTarget target, CancellationToken token) => FailPaste ? throw new InvalidOperationException() : Task.FromResult(Copied);
        public Task<bool> VerifyPasteAsync(SelectionTarget target, string text, CancellationToken token) => Task.FromResult(true);
        public Task DelayAsync(CancellationToken token) { Delays++; OnDelay?.Invoke(); token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    private sealed class Scope(Action dispose) : IDisposable { public void Dispose() => dispose(); }
}
