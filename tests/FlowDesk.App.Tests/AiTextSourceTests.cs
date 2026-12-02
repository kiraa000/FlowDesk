using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class AiTextSourceTests
{
    [Fact] public async Task SelectionRowsDoNotReadUntilInvokedInEitherMode()
    {
        int reads = 0;
        var source = new PaletteContentSource([new AiSelectionCommandSource(_ => { reads++; return Task.CompletedTask; })]);
        foreach (var mode in new[] { PaletteMode.Commands, PaletteMode.Ai })
        {
            var rows = source.Query("", mode).ToArray();
            Assert.Equal(7, rows.Length); Assert.Equal(0, reads);
            Assert.All(rows, r => Assert.True(r.Item.KeepsPaletteOpen));
        }
        await source.Query("grammar").Single().Item.Primary();
        Assert.Equal(1, reads);
    }
    [Fact] public async Task TemplateSearchKeepsQueryTailAndOnlyPreviewsOnInvocation()
    {
        var command = new AiCommandDefinition("example", "Draft reply", "{query}", AiCommandInput.TypedTextOnly, Keyword: "reply");
        string? sent = null;
        var source = new AiTemplateCommandSource(() => [command], (_, text) => { sent = text; return Task.CompletedTask; });
        var row = Assert.Single(source.Query("reply be brief"));
        Assert.Equal("ai-command:example", row.Item.Id); Assert.Null(sent);
        await row.Item.Primary(); Assert.Equal("be brief", sent);
        Assert.Single(source.Query("Draft"));
        Assert.True(PalettePin.Capture(row.Item).IsPersistent);
    }
    [Fact] public void AiModeFreeTextKeepsAskAiFirstAndOnlyAnExactKeywordLeads()
    {
        var command = new AiCommandDefinition("example", "Draft reply", "{query}", AiCommandInput.TypedTextOnly, Keyword: "reply");
        var source = new AiTemplateCommandSource(() => [command], (_, _) => Task.CompletedTask);
        var ai = new AiCommandSource(() => new AiAvailability(new(), true), _ => Task.CompletedTask);
        var content = new PaletteContentSource([source]);
        var search = new CommandSearch([ai, content], new(Path.Combine(TestPaths.Root, "ai-mode-usage-" + Guid.NewGuid().ToString("N") + ".json")), (_, _) => { });

        var freeText = search.Query("reply with only a python hello world", default, PaletteMode.Ai);
        Assert.Equal("ai:ask", freeText[0].Item.Id);
        Assert.Contains(freeText, row => row.Item.Id == "ai-command:example");

        var exact = search.Query("reply", default, PaletteMode.Ai);
        Assert.Equal("ai-command:example", exact[0].Item.Id);
        var tail = Assert.Single(source.Query("reply with only a python hello world", PaletteMode.Ai));
        Assert.True(tail.Score < 1);
        Assert.Equal(2, Assert.Single(source.Query("reply be brief", PaletteMode.Commands)).Score);
    }
    [Fact] public void AiCommandInputFailureUsesPlainWords()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", "CommandPaletteService.AiCommands.cs"));
        Assert.Contains("No text is selected. Select text first, or use the clipboard version.", source);
        Assert.DoesNotContain("Check the command input in Settings", source);
        Assert.Contains("too long", source);
    }
}
