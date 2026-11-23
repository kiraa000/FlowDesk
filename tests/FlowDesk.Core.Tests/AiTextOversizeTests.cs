using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

/// <summary>
/// Oversized text is rejected as too long before any empty/whitespace check, so a huge blank paste
/// keeps the honest size in the preview and can never build a prompt until the error is cleared.
/// </summary>
public sealed class AiTextOversizeTests
{
    private const string TooLong = "Text is too long. Copy up to 24,000 characters.";
    private const string CopyFirst = "Copy some text first.";

    [Theory]
    [InlineData(' ')]
    [InlineData('\t')]
    [InlineData('\n')]
    [InlineData('\r')]
    public void OversizedWhitespaceIsReportedAsTooLongNotAsMissingText(char filler)
    {
        string text = new string(filler, AiTextSubmission.MaxCharacters + 1);
        var submission = new AiTextSubmission(AiTextOperation.Summarise, text);

        Assert.Equal(TooLong, submission.Error);
        Assert.NotEqual(CopyFirst, submission.Error);
    }

    [Theory]
    [InlineData(' ')]
    [InlineData('\t')]
    public void OversizedWhitespacePreviewStillShowsTheOriginalCharacterCount(char filler)
    {
        string text = new string(filler, AiTextSubmission.MaxCharacters + 1);
        var submission = new AiTextSubmission(AiTextOperation.Summarise, text);

        Assert.Contains(text.Length.ToString("N0") + " characters · Sent only on Enter", submission.Preview);
    }

    [Fact]
    public void NoPromptCanBeBuiltUntilTheErrorIsNull()
    {
        string oversize = new string(' ', AiTextSubmission.MaxCharacters + 1);
        var rejected = new AiTextSubmission(AiTextOperation.Rewrite, oversize);

        Assert.Equal(TooLong, rejected.Error);
        var thrown = Assert.Throws<InvalidOperationException>(() => rejected.Prompt);
        Assert.Equal(rejected.Error, thrown.Message);

        var accepted = new AiTextSubmission(AiTextOperation.Rewrite, new string('a', AiTextSubmission.MaxCharacters));
        Assert.Null(accepted.Error);
        Assert.Contains("Rewrite the following text.", accepted.Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void WhitespaceAtTheLimitIsMissingTextButOversizeIsTooLong()
    {
        var atLimit = new AiTextSubmission(AiTextOperation.Summarise, new string(' ', AiTextSubmission.MaxCharacters));
        var overLimit = new AiTextSubmission(AiTextOperation.Summarise, new string(' ', AiTextSubmission.MaxCharacters + 1));

        Assert.Equal(CopyFirst, atLimit.Error);
        Assert.Equal(TooLong, overLimit.Error);
    }

    [Fact]
    public void OversizedWhitespaceIsTooLongEvenForTranslate()
    {
        string text = new string(' ', AiTextSubmission.MaxCharacters + 1);
        var submission = new AiTextSubmission(AiTextOperation.Translate, text, "French");

        Assert.Equal(TooLong, submission.Error);
        Assert.NotEqual(CopyFirst, submission.Error);
        Assert.Throws<InvalidOperationException>(() => submission.Prompt);
    }
}
