using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteSessionPinsTests
{
    private static CommandItem Item(string id, CommandKind kind = CommandKind.Clipboard) =>
        new(id, "Title " + id, "Subtitle", kind, "\uE8A5", () => Task.CompletedTask);

    [Fact]
    public void RememberKeepsTheExactLiveItemAndItsOriginalAction()
    {
        int runs = 0;
        var item = new CommandItem("clipboard:7", "copied text", "Just now", CommandKind.Clipboard, "\uE8A5",
            () => { runs++; return Task.CompletedTask; });
        var pins = new PaletteSessionPins();
        Assert.True(pins.Remember(item));
        Assert.Same(item, pins.Find("clipboard:7"));
        Assert.Equal(1, pins.Count);
        _ = pins.Find("clipboard:7")!.Primary();
        Assert.Equal(1, runs);
        Assert.Null(pins.Find("clipboard:8"));
    }

    [Fact]
    public void RememberingAnExistingIdDoesNotConsumeAnotherSlot()
    {
        var pins = new PaletteSessionPins();
        for (int i = 0; i < PaletteSessionPins.MaxEntries; i++) Assert.True(pins.Remember(Item("clipboard:" + i)));
        Assert.False(pins.Remember(Item("clipboard:overflow")));
        var update = Item("clipboard:0", CommandKind.Ai);
        Assert.True(pins.Remember(update));
        Assert.Equal(PaletteSessionPins.MaxEntries, pins.Count);
        Assert.Same(update, pins.Find("clipboard:0"));
    }

    [Fact]
    public void RemoveAndRemoveWhereForgetByKind()
    {
        var pins = new PaletteSessionPins();
        Assert.True(pins.Remember(Item("clipboard:1")));
        Assert.True(pins.Remember(Item("clipboard:2")));
        Assert.True(pins.Remember(Item("ai:answer", CommandKind.Ai)));
        Assert.True(pins.Remove("clipboard:1"));
        Assert.False(pins.Remove("clipboard:1"));
        Assert.Null(pins.Find("clipboard:1"));
        Assert.Equal(1, pins.RemoveWhere(item => item.Kind == CommandKind.Clipboard));
        Assert.Null(pins.Find("clipboard:2"));
        Assert.NotNull(pins.Find("ai:answer"));
        pins.Clear();
        Assert.Equal(0, pins.Count);
    }

    [Fact]
    public async Task ReadsAreSafeWhileAnotherThreadAddsAndRemoves()
    {
        var pins = new PaletteSessionPins();
        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 2_000; i++)
            {
                pins.Remember(Item("clipboard:" + (i % 100)));
                if (i % 3 == 0) pins.Remove("clipboard:" + (i % 100));
            }
        });
        for (int i = 0; i < 2_000; i++)
        {
            _ = pins.Find("clipboard:" + (i % 100));
            _ = pins.RemoveWhere(item => item.Id == "never");
        }
        await writer;
        Assert.True(pins.Count <= PaletteSessionPins.MaxEntries);
    }
}
