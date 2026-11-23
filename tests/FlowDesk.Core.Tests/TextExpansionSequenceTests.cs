using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class TextExpansionSequenceTests
{
    private const int Space = 0x20, Backspace = 0x08, Control = 0x11, Left = 0x25, Hyphen = 0xBD;

    [Fact]
    public void OnlySpaceKeyUpDeliversAWordAndEveryOtherKeyUpIsInert()
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "abc");
        foreach (int key in new[] { 0x41, 0x42, 0x43, 0x31, Hyphen, Backspace, Control, Left })
            Assert.Null(sequence.Observe(Key(key, down: false)));

        Assert.Null(sequence.Observe(Key(Space, down: true)));
        foreach (int key in new[] { 0x41, 0x31, Hyphen, Backspace, Control, Left })
            Assert.Null(sequence.Observe(Key(key, down: false)));
        Assert.Equal("abc", sequence.Observe(Key(Space, down: false)));

        Assert.Null(sequence.Observe(Key(Space, down: false)));
    }

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("ABC", "ABC")]
    [InlineData("aBc", "aBc")]
    [InlineData("123", "123")]
    [InlineData("a-b_c", "a-b_c")]
    [InlineData("A1-b_2", "A1-b_2")]
    public void LettersDigitsHyphenAndUnderscoreBuildTheToken(string typed, string expected) =>
        Assert.Equal(expected, TypeAndPressSpace(new TextExpansionSequence(), typed));

    [Fact]
    public void RepeatedSpaceDownCancelsThePendingWord()
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "word");
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(Space, down: false)));

        Assert.Equal("next", TypeAndPressSpace(sequence, "next"));
    }

    [Fact]
    public void AnInterveningKeyDownCancelsThePendingWord()
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "word");
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(0x58, down: true))); // an X keydown starts a new word
        Assert.Null(sequence.Observe(Key(Space, down: false)));
    }

    [Fact]
    public void ResetClearsBothThePartialWordAndThePendingWord()
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "word");
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        sequence.Reset();
        Assert.Null(sequence.Observe(Key(Space, down: false)));

        TypeCharacters(sequence, "partial");
        sequence.Reset();
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(Space, down: false)));

        Assert.Equal("ok", TypeAndPressSpace(sequence, "ok"));
    }

    [Fact]
    public void AWordLongerThanTheSupportedKeywordLimitNeverMatchesItsSuffix()
    {
        Assert.Null(TypeAndPressSpace(new TextExpansionSequence(), new string('a', SnippetRules.MaxKeywordLength + 1)));

        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, new string('b', 40));
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(Space, down: false)));

        Assert.Equal("ok", TypeAndPressSpace(sequence, "ok"));
    }

    [Fact]
    public void AWordAtExactlyTheSupportedKeywordLimitMatches()
    {
        const string atLimit = "abcdefghijklmnopqrstuvwxyz012345";
        Assert.Equal(SnippetRules.MaxKeywordLength, atLimit.Length);
        Assert.Equal(atLimit, TypeAndPressSpace(new TextExpansionSequence(), atLimit));
    }

    [Fact]
    public void ABlockedKeyResetsThePartialWordThePendingWordAndTheOverlongState()
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "word");
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        Assert.Null(sequence.Observe(Key(0x41, down: true, blocked: true)));
        Assert.Null(sequence.Observe(Key(Space, down: false)));
        Assert.Equal("fresh", TypeAndPressSpace(sequence, "fresh"));

        TypeCharacters(sequence, new string('c', SnippetRules.MaxKeywordLength + 1));
        Assert.Null(sequence.Observe(Key(0x41, down: true, blocked: true)));
        Assert.Equal(new string('d', SnippetRules.MaxKeywordLength),
            TypeAndPressSpace(sequence, new string('d', SnippetRules.MaxKeywordLength)));
    }

    [Theory]
    [InlineData(Backspace)]
    [InlineData(Control)]
    [InlineData(Left)]
    public void NavigationBackspaceAndControlKeysResetTheCandidate(int resetKey)
    {
        var sequence = new TextExpansionSequence();
        TypeCharacters(sequence, "ab");
        Assert.Null(sequence.Observe(Key(resetKey, down: true)));
        Assert.Equal("cd", TypeAndPressSpace(sequence, "cd"));

        var pending = new TextExpansionSequence();
        TypeCharacters(pending, "ab");
        Assert.Null(pending.Observe(Key(Space, down: true)));
        Assert.Null(pending.Observe(Key(resetKey, down: true)));
        Assert.Null(pending.Observe(Key(Space, down: false)));
    }

    private static ExpansionKey Key(int key, bool down, bool shift = false, bool blocked = false) =>
        new(key, down, shift, blocked, 0, 0);

    private static ExpansionKey CharacterDown(char c) => c switch
    {
        >= 'a' and <= 'z' => Key(0x41 + (c - 'a'), down: true),
        >= 'A' and <= 'Z' => Key(0x41 + (c - 'A'), down: true, shift: true),
        >= '0' and <= '9' => Key(c, down: true),
        '-' => Key(Hyphen, down: true),
        '_' => Key(Hyphen, down: true, shift: true),
        _ => throw new ArgumentOutOfRangeException(nameof(c))
    };

    private static void TypeCharacters(TextExpansionSequence sequence, string text)
    {
        foreach (char c in text) Assert.Null(sequence.Observe(CharacterDown(c)));
    }

    private static string? TypeAndPressSpace(TextExpansionSequence sequence, string text)
    {
        TypeCharacters(sequence, text);
        Assert.Null(sequence.Observe(Key(Space, down: true)));
        return sequence.Observe(Key(Space, down: false));
    }
}

public sealed class TextExpansionSequenceSafetyTests
{
    [Fact]
    public void AllowsOnlyAKnownNonPasswordFocusedEditableTargetWithACaretAndSupportedLayout() =>
        Assert.True(Allows());

    [Fact]
    public void UnknownElevationPasswordOrFocusIsDenied()
    {
        Assert.False(Allows(elevatedOrUnknown: true));
        Assert.False(Allows(nativePassword: true));
        Assert.False(Allows(automationPassword: null));
        Assert.False(Allows(automationPassword: true));
        Assert.False(Allows(automationFocused: null));
        Assert.False(Allows(automationFocused: false));
    }

    [Fact]
    public void NonEditableMissingCaretOrUnsupportedLayoutIsDenied()
    {
        Assert.False(Allows(editable: false));
        Assert.False(Allows(nativeCaret: false));
        Assert.False(Allows(supportedLayout: false));
    }

    private static bool Allows(bool elevatedOrUnknown = false, bool nativePassword = false,
        bool? automationPassword = false, bool? automationFocused = true, bool editable = true,
        bool nativeCaret = true, bool supportedLayout = true) =>
        TextExpansionSafety.AllowsTarget(elevatedOrUnknown, nativePassword, automationPassword,
            automationFocused, editable, nativeCaret, supportedLayout);
}
