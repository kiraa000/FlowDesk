using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiCommandTests
{
    private static AiCommandDefinition Command => new("id", "Example", "Input: {selection}\nGuidance: {query}", AiCommandInput.SelectedText);
    [Fact] public void ExpansionIsSinglePass()
    {
        Assert.Equal("Input: {query}\nGuidance: be brief", AiCommandRules.Expand(Command, "{query}", "be brief"));
    }
    [Theory]
    [InlineData(AiCommandInput.Clipboard, "{selection}")]
    [InlineData(AiCommandInput.SelectedText, "{clipboard}")]
    [InlineData(AiCommandInput.TypedTextOnly, "{selection}")]
    public void PlaceholderMustMatchInput(AiCommandInput input, string prompt) => Assert.NotNull(AiCommandRules.Validate(Command with { Input = input, Prompt = prompt }, []));
    [Fact] public void UniqueNamesAndKeywords()
    {
        Assert.NotNull(AiCommandRules.Validate(Command with { Id = "second", Name = "EXAMPLE" }, [Command]));
        Assert.NotNull(AiCommandRules.Validate(Command with { Id = "second", Name = "Other", Keyword = "key" }, [Command with { Keyword = "KEY" }]));
        Assert.Null(AiCommandRules.Validate(Command with { Name = "Updated" }, [Command]));
    }
    [Fact] public void ValidationAndLimits()
    {
        Assert.NotNull(AiCommandRules.Validate(Command with { Name = "" }, []));
        Assert.NotNull(AiCommandRules.Validate(Command with { Prompt = "" }, []));
        Assert.NotNull(AiCommandRules.Validate(Command with { Prompt = new string('x', 8001) }, []));
        Assert.NotNull(AiCommandRules.Validate(Command with { Input = AiCommandInput.TypedTextOnly, Prompt = "test", Result = AiCommandResult.ReplaceSelection }, []));
        Assert.Throws<ArgumentException>(() => AiCommandRules.Expand(Command, new string('x', 24001), ""));
        Assert.Throws<ArgumentException>(() => AiCommandRules.Expand(Command with { Prompt = "{selection}{selection}" }, new string('x', 24000), ""));
        Assert.Throws<ArgumentException>(() => AiCommandRules.Expand(Command, "", ""));
    }
    [Fact] public void ExamplesAreSeededOnlyOnce()
    {
        var settings = new AiCommandSettings(); AiCommandRules.SeedOnce(settings);
        Assert.Equal(4, settings.Entries.Count);
        settings.Entries.Clear(); AiCommandRules.SeedOnce(settings);
        Assert.Empty(settings.Entries);
    }
    [Fact] public void QueryAfterKeywordAndName()
    {
        Assert.Equal("be brief", AiCommandRules.QueryAfterName(Command with { Keyword = "ex" }, "ex be brief"));
        Assert.Equal("be brief", AiCommandRules.QueryAfterName(Command, "Example be brief"));
        Assert.Empty(AiCommandRules.QueryAfterName(Command, "Examples be brief"));
    }
    [Fact] public void TypedAndClipboardExpansion()
    {
        Assert.Equal("question", AiCommandRules.Expand(Command with { Input = AiCommandInput.TypedTextOnly, Prompt = "{query}" }, "", "question"));
        Assert.Equal("clip", AiCommandRules.Expand(Command with { Input = AiCommandInput.Clipboard, Prompt = "{clipboard}" }, "clip", ""));
        Assert.Throws<ArgumentException>(() => AiCommandRules.Expand(Command with { Input = AiCommandInput.TypedTextOnly, Prompt = "{query}" }, "", ""));
    }
}
