using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class SnippetTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 14, 5, 0, TimeSpan.FromHours(2));
    private static SnippetDefinition Signature => new("sig", "Signature", "sig", "Best regards,\nFlowDesk");
    private static SnippetDefinition Address => new("addr", "Address", "addr", "1 Main St");

    [Fact]
    public void NameKeywordAndTextAreRequired()
    {
        Assert.NotNull(SnippetRules.Validate(null));
        Assert.NotNull(SnippetRules.Validate(Signature with { Id = " " }));
        Assert.NotNull(SnippetRules.Validate(Signature with { Name = " " }));
        Assert.NotNull(SnippetRules.Validate(Signature with { Keyword = "" }));
        Assert.NotNull(SnippetRules.Validate(Signature with { Text = " \n " }));
        Assert.Null(SnippetRules.Validate(Signature, []));
    }

    [Theory]
    [InlineData("two words")]
    [InlineData("bad!")]
    [InlineData("a/b")]
    [InlineData("sig.")]
    public void KeywordsAreSingleWordsWithSafeCharacters(string keyword) =>
        Assert.NotNull(SnippetRules.Validate(Signature with { Keyword = keyword }, []));

    [Theory]
    [InlineData("sig")]
    [InlineData("my-sig_2")]
    public void HyphensUnderscoresAndDigitsAreAllowed(string keyword) =>
        Assert.Null(SnippetRules.Validate(Signature with { Keyword = keyword }, []));

    [Fact]
    public void KeywordsAreUniqueIgnoringCaseAndSpacingButEditingSameIdentityIsAllowed()
    {
        Assert.Null(SnippetRules.Validate(Signature, [Signature]));
        Assert.NotNull(SnippetRules.Validate(Address with { Keyword = " SIG " }, [Signature]));
        Assert.NotNull(SnippetRules.Validate(Signature with { Id = "other", Keyword = "SIG" }, [Signature]));
        Assert.Null(SnippetRules.Validate(Address, [Signature]));
    }

    [Fact]
    public void SizesAndCountAreBounded()
    {
        Assert.NotNull(SnippetRules.Validate(Signature with { Name = new string('n', SnippetRules.MaxNameLength + 1) }, []));
        Assert.Null(SnippetRules.Validate(Signature with { Name = new string('n', SnippetRules.MaxNameLength) }, []));
        Assert.NotNull(SnippetRules.Validate(Signature with { Keyword = new string('k', SnippetRules.MaxKeywordLength + 1) }, []));
        Assert.NotNull(SnippetRules.Validate(Signature with { Text = new string('t', SnippetRules.MaxTextLength + 1) }, []));
        Assert.Null(SnippetRules.Validate(Signature with { Text = new string('t', SnippetRules.MaxTextLength) }, []));

        var full = Enumerable.Range(0, SnippetRules.MaxSnippets)
            .Select(i => Signature with { Id = $"id{i}", Keyword = $"kw{i}" }).ToArray();
        Assert.NotNull(SnippetRules.Validate(Address with { Id = "extra", Keyword = "extra" }, full));
        Assert.Null(SnippetRules.Validate(full[0] with { Name = "Changed" }, full));
    }

    [Fact]
    public void ExpansionUsesTheProvidedMomentAndClipboardDeterministically()
    {
        Assert.Equal("2026-11-23 at 14:05: copied",
            SnippetExpander.Expand("{date} at {time}: {clipboard}", Now, "copied"));
        Assert.Equal("Best regards,\nFlowDesk", SnippetExpander.Expand(Signature, Now, null));
    }

    [Fact]
    public void NullClipboardBecomesEmptyAndUnknownPlaceholdersStayLiteral()
    {
        Assert.Equal("ab", SnippetExpander.Expand("a{clipboard}b", Now, null));
        Assert.Equal("", SnippetExpander.Expand((string?)null, Now, "ignored"));
        Assert.Equal("{date {DATE} {unknown}", SnippetExpander.Expand("{date {DATE} {unknown}", Now, null));
    }

    [Fact]
    public void PlaceholderTextIsNeverExpandedAgain()
    {
        string result = SnippetExpander.Expand("A {clipboard} B {date}", Now, "{date}{clipboard}");
        Assert.Equal("A {date}{clipboard} B 2026-11-23", result);
        Assert.Equal("2026-11-23 14:05", SnippetExpander.Expand("{date} {time}", Now, null));
    }

    [Fact]
    public void ExpansionKeepsTheBoundExactlyAndNeverTruncates()
    {
        string atBound = new('x', SnippetExpander.MaxExpandedLength);
        Assert.Equal(SnippetExpander.MaxExpandedLength, SnippetExpander.Expand(atBound, Now, null).Length);
        Assert.Throws<InvalidOperationException>(() => SnippetExpander.Expand(atBound + "x", Now, null));

        string clipboardAtBound = new('c', SnippetExpander.MaxExpandedLength);
        Assert.Equal(SnippetExpander.MaxExpandedLength, SnippetExpander.Expand("{clipboard}", Now, clipboardAtBound).Length);
        Assert.Throws<InvalidOperationException>(() => SnippetExpander.Expand("{clipboard}", Now, clipboardAtBound + "c"));
    }

    [Fact]
    public void AnEightThousandCharacterSnippetWithClipboardPlaceholdersReportsTheBound()
    {
        string text = string.Concat(Enumerable.Repeat("{clipboard}", 727)) + "abc";
        Assert.Equal(SnippetRules.MaxTextLength, text.Length);

        var error = Assert.Throws<InvalidOperationException>(() =>
            SnippetExpander.Expand(text, Now, new string('c', 100)));

        Assert.Contains(SnippetExpander.MaxExpandedLength.ToString(), error.Message);
        Assert.Contains("Shorten", error.Message);
    }

    [Fact]
    public void AHugeClipboardIsRejectedWithoutBuildingTheExpandedText()
    {
        string hugeClipboard = new('c', 1_000_000);
        Assert.Throws<InvalidOperationException>(() => SnippetExpander.Expand("{clipboard}", Now, hugeClipboard));
    }

    [Fact]
    public async Task SourceActionsPropagateAnOversizedExpansionInsteadOfPastingTruncatedText()
    {
        string text = string.Concat(Enumerable.Repeat("{clipboard}", 727)) + "abc";
        var snippet = new SnippetDefinition("big", "Big", "big", text);
        var source = new SnippetCommandSource(() => [snippet], _ => Task.CompletedTask,
            context: () => new SnippetContext(Now, new string('c', 100)));

        var match = Assert.Single(source.Query("big"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => match.Item.Actions[0].Run());
    }

    [Fact]
    public async Task SourceSearchesNameAndKeywordWithoutExpandingUntilAnActionRuns()
    {
        var snippets = new[] { Signature, Address };
        var pasted = new List<string>();
        var copied = new List<string>();
        int contextReads = 0;
        var source = new SnippetCommandSource(() => snippets,
            text => { pasted.Add(text); return Task.CompletedTask; },
            text => { copied.Add(text); return Task.CompletedTask; },
            () => { contextReads++; return new SnippetContext(Now, "clip"); });

        var byName = Assert.Single(source.Query("sign"));
        var byKeyword = Assert.Single(source.Query("ADDR"));
        Assert.Equal(0, contextReads);
        Assert.Empty(pasted);
        Assert.Empty(copied);

        Assert.Equal("snippet:sig", byName.Item.Id);
        Assert.False(byName.Item.RecordUsage);
        Assert.Equal("Paste", byName.Item.Actions[0].Title);
        Assert.Equal("Copy", byName.Item.Actions[1].Title);

        await byName.Item.Actions[0].Run();
        Assert.Equal("Best regards,\nFlowDesk", Assert.Single(pasted));

        await byKeyword.Item.Actions[1].Run();
        Assert.Equal("1 Main St", Assert.Single(copied));
        Assert.Equal(2, contextReads);
    }

    [Fact]
    public void InvalidSnippetsAreNotOffered()
    {
        var source = new SnippetCommandSource(
            () => [Signature, Signature with { Id = "bad", Keyword = "bad keyword" }, Signature with { Name = "" }],
            _ => Task.CompletedTask);
        Assert.Single(source.Query("sig"));
        Assert.False(SnippetRules.IsUsable(null));
        Assert.True(SnippetRules.IsUsable(Signature));
    }
}
