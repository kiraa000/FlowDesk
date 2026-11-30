using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteMarkdownStructureTests
{
    [Fact] public void HeadingLevelsListsAndNestedIndentAreSemantic()
    {
        var blocks = AiMarkdown.Parse("# Main\n## Section\n### Detail\n- first\n  1. nested\n    + deeper\n          - capped");
        Assert.Equal(new[] { 1, 2, 3 }, blocks.Take(3).Select(b => b.Level));
        Assert.All(blocks.Take(3), b => Assert.Equal(AiBlockKind.Heading, b.Kind));
        Assert.Equal(new[] { 0, 1, 2, 2 }, blocks.Skip(3).Select(b => b.Level));
        Assert.Equal(new[] { "•", "1.", "•", "•" }, blocks.Skip(3).Select(b => b.Marker));
    }
    [Fact] public void QuotesRulesAndParagraphSpacingHaveDistinctBlocks()
    {
        var blocks = AiMarkdown.Parse("First\nline\n\nSecond\n> **Quote**\n---\nAfter");
        Assert.Equal(5, blocks.Count);
        Assert.Equal("First\nline", Assert.Single(blocks[0].Spans).Text);
        Assert.Equal(AiBlockKind.Quote, blocks[2].Kind); Assert.True(Assert.Single(blocks[2].Spans).Bold);
        Assert.Equal(AiBlockKind.Rule, blocks[3].Kind);
    }
    [Fact] public void PipeTablesKeepHeadersFormattingAndIncompleteRows()
    {
        var table = Assert.Single(AiMarkdown.Parse("| Name | Value |\n| :--- | ---: |\n| **One** | `two` |\n| partial"));
        Assert.Equal(AiBlockKind.Table, table.Kind); Assert.Equal(3, table.Rows!.Count);
        Assert.True(Assert.Single(table.Rows[1][0]).Bold); Assert.True(Assert.Single(table.Rows[1][1]).Code);
        Assert.Single(table.Rows[2]);
    }
    [Theory] [InlineData("https://example.com/path", true)] [InlineData("http://example.com", true)]
    [InlineData("javascript:alert(1)", false)] [InlineData("file:///D:/secret", false)] [InlineData("data:text/html,hi", false)]
    [InlineData("//example.com", false)] [InlineData("relative/path", false)]
    public void OnlyAbsoluteHttpLinksCanBeActivated(string url, bool safe)
    {
        Assert.Equal(safe, AiMarkdown.SafeLink(url));
        var span = Assert.Single(Assert.Single(AiMarkdown.Parse($"[label]({url})")).Spans, s => s.Text == "label");
        Assert.Equal(safe ? url : null, span.Link);
    }
    [Fact] public void StreamingPrefixesNeverThrowAndUnclosedFencesStayLiteralCode()
    {
        const string markdown = "# Heading\n\n[link](https://example.com)\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n\n```cs\n**literal**";
        for (int length = 0; length <= markdown.Length; length++) Assert.NotNull(AiMarkdown.Parse(markdown[..length]));
        var block = AiMarkdown.Parse(markdown)[^1]; Assert.True(block.Code); Assert.Equal("**literal**", Assert.Single(block.Spans).Text);
        Assert.Equal("[unfinished](https:", Assert.Single(Assert.Single(AiMarkdown.Parse("[unfinished](https:")).Spans).Text);
        Assert.Equal(AiBlockKind.Paragraph, Assert.Single(AiMarkdown.Parse("| A | B |\n| --")).Kind);
    }
    [Fact] public void PathologicalBlockAndTableCountsFallBackToReadableLiteralText()
    {
        var blocks = AiMarkdown.Parse(string.Concat(Enumerable.Repeat("- item\n", 10000)) + "last");
        Assert.InRange(blocks.Count, 1, 258); Assert.EndsWith("last", Assert.Single(blocks[^1].Spans).Text);
        var table = AiMarkdown.Parse("| A | B |\n| --- | --- |\n" + string.Concat(Enumerable.Repeat("| a | b |\n", 1000)));
        Assert.Equal(128, table[0].Rows!.Count);
        string partial = string.Concat(Enumerable.Repeat("[a](", 5000));
        Assert.Equal(partial, string.Concat(Assert.Single(AiMarkdown.Parse(partial)).Spans.Select(s => s.Text)));
    }
}
