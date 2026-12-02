using System.Text;
using System.Text.Json.Nodes;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class AiCommandSettingsTests
{
    [Fact] public void OldSettingsSeedAndDeletionSurvivesReload()
    {
        var settings = AppSettings.FromJson("{}");
        Assert.Equal(4, settings.AiCommands.Entries.Count);
        settings.AiCommands.Entries.Clear();
        Assert.Empty(AppSettings.FromJson(settings.ToJson()).AiCommands.Entries);
    }
    [Fact] public void ImportExportRoundTripAndMerge()
    {
        AiCommandDefinition original = new("a", "Original", "{query}", AiCommandInput.TypedTextOnly);
        AiCommandDefinition added = original with { Id = "b", Name = "Added" };
        var source = new AppSettings { AiCommands = new() { SeedVersion = 1, Entries = [original, added] } };
        var local = new AppSettings { AiCommands = new() { SeedVersion = 1, Entries = [original with { Prompt = "local" }] } };
        var preview = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(SettingsTransfer.Export(new(), source, new(), "test")));
        var merged = SettingsTransfer.Merge(new(), local, preview, new());
        Assert.Equal(new[] { "local", "{query}" }, merged.Settings.AiCommands.Entries.Select(c => c.Prompt));
        var replaced = SettingsTransfer.Merge(new(), local, preview, new(Replace: true));
        Assert.Equal(source.AiCommands.Entries, replaced.Settings.AiCommands.Entries);
        var json = JsonNode.Parse(SettingsTransfer.Export(new(), source, new(), "test"))!;
        json["sections"]!["settings"]!.AsObject().Remove("AiCommands");
        var old = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(json.ToJsonString()));
        Assert.Equal("local", Assert.Single(SettingsTransfer.Merge(new(), local, old, new(Replace: true)).Settings.AiCommands.Entries).Prompt);
    }
    [Fact] public void AiCommandPinsContainOnlyStableIdentity()
    {
        var item = new CommandItem("ai-command:example", "AI · Example", "Typed text only", CommandKind.Ai, "", () => Task.CompletedTask);
        var pin = PalettePin.Capture(item);
        Assert.True(pin.IsPersistent); Assert.Null(pin.Target);
        Assert.True(PalettePin.TryNormalize(pin, out var normalized, out _));
        Assert.True(normalized!.IsPersistent);
        Assert.False(PalettePin.Capture(item with { Id = "ai:ask" }).IsPersistent);
    }
}
