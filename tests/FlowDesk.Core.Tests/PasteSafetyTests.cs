using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PasteSafetyTests
{
    [Fact] public async Task TimeoutAndProviderErrorsDoNotAcceptPaste()
    {
        Assert.False(await PasteVerification.VerifyAsync(() => new TaskCompletionSource<PasteReadResult>().Task,
            "expected", default, TimeSpan.FromMilliseconds(10)));
        Assert.False(await PasteVerification.VerifyAsync(() => Task.FromException<PasteReadResult>(new InvalidOperationException()), "expected", default));
    }
    [Theory]
    [InlineData(PasteReadState.Unavailable, null, false)] // busy, timed out, provider error
    [InlineData(PasteReadState.Read, "other", false)]
    [InlineData(PasteReadState.Read, "", false)]
    [InlineData(PasteReadState.Read, "expected", true)]
    [InlineData(PasteReadState.NoTextPattern, null, true)]
    public void VerificationFailsClosedExceptExplicitlyUnsupported(PasteReadState state, string? text, bool accepted) =>
        Assert.Equal(accepted, PasteVerification.Accepts(new(state, text), "expected"));

    [Fact] public async Task NewerCopyIsNeverEmptied()
    {
        bool emptied = false, released = false;
        Assert.True(await ClipboardRestoreTransaction.RestoreAsync(1, () => 2, () => true, () => { },
            () => emptied = true, [], () => released = true, _ => { }, () => Task.CompletedTask));
        Assert.False(emptied); Assert.True(released);
    }
    [Fact] public async Task OpenRetriesAndPartialFailureDoesNotSkipOtherFormats()
    {
        int opens = 0, empties = 0, delayed = 0, failing = 0, other = 0;
        uint sequence = 1;
        var formats = new List<Func<bool>> { () => { other++; sequence++; return true; }, () => ++failing > 1 };
        Assert.True(await ClipboardRestoreTransaction.RestoreAsync(1, () => sequence, () => ++opens > 2, () => { },
            () => { empties++; sequence++; return true; }, formats, () => { }, _ => { },
            () => { delayed++; return Task.CompletedTask; }));
        Assert.Equal(1, empties); Assert.Equal(1, other); Assert.Equal(2, failing); Assert.Equal(3, delayed);
    }
    [Fact] public async Task ExhaustedOpenRetainsBackupAndReportsFailure()
    {
        bool released = false; var errors = new List<string>();
        Assert.False(await ClipboardRestoreTransaction.RestoreAsync(1, () => 1, () => false, () => { }, () => true,
            [], () => released = true, errors.Add, () => Task.CompletedTask, 2));
        Assert.False(released); Assert.Contains(errors, e => e.Contains("retained"));
    }
}
