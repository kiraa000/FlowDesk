using System.Text;
using System.Text.Json.Nodes;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class PalettePersonalizationTransferTests
{
    private static PalettePersonalizationData Sample()
    {
        var palette = new PalettePersonalizationData
        {
            Pins = [new("app:a", "App A", "App", CommandKind.App, "\uE8A5", @"C:\Apps\a.exe")],
            Aliases = [new("aa", "app:a")]
        };
        palette.Pins.Add(new("window:1", "Secret window", "", CommandKind.Window, "", "0x1234", "", SessionOnly: true));
        return palette;
    }
    private static TransferPreview Parse(string text) => SettingsTransfer.Parse(Encoding.UTF8.GetBytes(text));
    private static string Envelope(string sections) =>
        "{\"format\":\"flowdesk-export\",\"version\":1,\"sections\":" + sections + "}";

    [Fact] public void PinsAndAliasesRoundTripThroughTheAllowList()
    {
        string json = SettingsTransfer.Export(new(), new(), new(), "test", palette: Sample());
        Assert.Contains("\"palette\"", json);
        Assert.DoesNotContain("Secret window", json); Assert.DoesNotContain("0x1234", json);
        var preview = Parse(json);
        Assert.Null(preview.Error);
        Assert.Null(preview.Sections.Single(s => s.Id == "palette").Error);
        var plan = SettingsTransfer.Merge(new(), new(), preview, new());
        Assert.NotNull(plan.Palette);
        Assert.Single(plan.Palette!.Pins);
        Assert.Equal(@"C:\Apps\a.exe", plan.Palette.Pins[0].Target);
        Assert.Equal("app:a", plan.Palette.Aliases.Single().CommandId);
    }

    [Fact] public void ExportContainsOnlyStableDescriptorFields()
    {
        string json = SettingsTransfer.Export(new(), new(), new(), "test", palette: Sample());
        var section = JsonNode.Parse(json)!["sections"]!["palette"]!.AsObject();
        Assert.Equal(new[] { "Aliases", "Pins", "Version" }, section.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
        var pin = section["Pins"]!.AsArray()[0]!.AsObject();
        Assert.Equal(new[] { "Icon", "Id", "Kind", "Subtitle", "Synonyms", "Target", "Title" },
            pin.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }

    [Fact] public void TransferSelectionCanExcludePalette()
    {
        string json = SettingsTransfer.Export(new(), new(), new(Palette: false), "test", palette: Sample());
        Assert.DoesNotContain("\"palette\"", json);
        var plan = SettingsTransfer.Merge(new(), new(), Parse(SettingsTransfer.Export(new(), new(), new(), "test", palette: Sample())), new(Palette: false));
        Assert.Null(plan.Palette);
    }

    [Fact] public void ImportMergesPinsAndKeepsLocalAliasOnConflict()
    {
        var imported = new PalettePersonalizationData
        {
            Pins = [new("app:b", "App B", "App", CommandKind.App, "\uE8A5", @"C:\Apps\b.exe")],
            Aliases = [new("ace", "app:b")]
        };
        var preview = Parse(SettingsTransfer.Export(new(), new(), new(), "test", palette: imported));
        var local = new PalettePersonalizationData
        {
            Pins = [new("app:a", "App A", "App", CommandKind.App, "\uE8A5", @"C:\Apps\a.exe")],
            Aliases = [new("ACE", "app:a")]
        };
        var plan = SettingsTransfer.Merge(new(), new(), preview, new(), localPalette: local);
        Assert.Equal(new[] { "app:a", "app:b" }, plan.Palette!.Pins.Select(p => p.Id));
        Assert.Equal("app:a", plan.Palette.Aliases.Single().CommandId);
        Assert.Contains(plan.Warnings, w => w.Contains("Alias 'ace'"));
    }

    [Fact] public void ReplaceDropsLocalPaletteEntries()
    {
        var imported = new PalettePersonalizationData
        {
            Pins = [new("app:b", "App B", "App", CommandKind.App, "\uE8A5", @"C:\Apps\b.exe")],
            Aliases = [new("ace", "app:b")]
        };
        var preview = Parse(SettingsTransfer.Export(new(), new(), new(), "test", palette: imported));
        var local = new PalettePersonalizationData
        {
            Pins = [new("app:a", "App A", "App", CommandKind.App, "\uE8A5", @"C:\Apps\a.exe")],
            Aliases = [new("old", "app:a")]
        };
        var plan = SettingsTransfer.Merge(new(), new(), preview, new(Replace: true), localPalette: local);
        Assert.Equal("app:b", plan.Palette!.Pins.Single().Id);
        Assert.Equal("ace", plan.Palette.Aliases.Single().Alias);
    }

    [Fact] public void MergeBoundsPinsAndAliasesAndWarnsAboutDroppedOverflow()
    {
        var imported = new PalettePersonalizationData
        {
            Pins = Enumerable.Range(0, 8).Select(i => new PalettePin("app:imp" + i, "Imported " + i, "", CommandKind.App, "", @"C:\imp" + i + ".exe")).ToList(),
            Aliases = Enumerable.Range(0, 6).Select(i => new PaletteAlias("imp" + i, "app:imp" + i)).ToList()
        };
        var preview = Parse(SettingsTransfer.Export(new(), new(), new(), "test", palette: imported));
        var local = new PalettePersonalizationData
        {
            Pins = Enumerable.Range(0, PalettePersonalizationData.MaxPins)
                .Select(i => new PalettePin("app:local" + i, "Local " + i, "", CommandKind.App, "", @"C:\local" + i + ".exe")).ToList(),
            Aliases = Enumerable.Range(0, PalettePersonalizationData.MaxAliases)
                .Select(i => new PaletteAlias("local" + i, "app:local" + i)).ToList()
        };
        var plan = SettingsTransfer.Merge(new(), new(), preview, new(), localPalette: local);
        Assert.Equal(PalettePersonalizationData.MaxPins, plan.Palette!.Pins.Count);
        Assert.Equal(Enumerable.Range(0, PalettePersonalizationData.MaxPins).Select(i => "app:local" + i), plan.Palette.Pins.Select(p => p.Id));
        Assert.Equal(PalettePersonalizationData.MaxAliases, plan.Palette.Aliases.Count);
        Assert.Equal(Enumerable.Range(0, PalettePersonalizationData.MaxAliases).Select(i => "local" + i), plan.Palette.Aliases.Select(a => a.Alias));
        Assert.Contains(plan.Warnings, w => w.Contains("pin", StringComparison.OrdinalIgnoreCase) && w.Contains("8"));
        Assert.Contains(plan.Warnings, w => w.Contains("alias", StringComparison.OrdinalIgnoreCase) && w.Contains("6"));
    }

    [Fact] public void MergeCapStillAppliesWithReplace()
    {
        var imported = new PalettePersonalizationData
        {
            Pins = Enumerable.Range(0, PalettePersonalizationData.MaxPins)
                .Select(i => new PalettePin("app:imp" + i, "Imported " + i, "", CommandKind.App, "", @"C:\imp" + i + ".exe")).ToList(),
            Aliases = [new("imp", "app:imp0")]
        };
        var preview = Parse(SettingsTransfer.Export(new(), new(), new(), "test", palette: imported));
        var local = new PalettePersonalizationData
        {
            Pins = [new("app:local", "Local", "", CommandKind.App, "", @"C:\local.exe")],
            Aliases = [new("local", "app:local")]
        };
        var plan = SettingsTransfer.Merge(new(), new(), preview, new(Replace: true), localPalette: local);
        Assert.Equal(PalettePersonalizationData.MaxPins, plan.Palette!.Pins.Count);
        Assert.All(plan.Palette.Pins, p => Assert.StartsWith("app:imp", p.Id));
        Assert.Equal("imp", plan.Palette.Aliases.Single().Alias);
        Assert.Empty(plan.Warnings);
    }

    [Fact] public void DamagedPaletteSectionIsIsolated()
    {
        var preview = Parse(Envelope("{\"palette\":{\"Version\":1,\"Pins\":[{\"Id\":\"\",\"Title\":\"x\",\"Subtitle\":\"\",\"Kind\":\"App\",\"Icon\":\"\"}],\"Aliases\":[]},\"focus\":{}}"));
        Assert.Null(preview.Error);
        Assert.NotNull(preview.Sections.Single(s => s.Id == "palette").Error);
        Assert.Null(preview.Sections.Single(s => s.Id == "focus").Error);
        Assert.Null(preview.Palette);
    }

    [Fact] public void UnknownFieldsAreIgnoredAndSessionPinsAreDropped()
    {
        var preview = Parse(Envelope("{\"palette\":{\"Version\":1,\"Note\":\"x\",\"Pins\":[" +
            "{\"Id\":\"app:a\",\"Title\":\"A\",\"Subtitle\":\"\",\"Kind\":\"App\",\"Icon\":\"E8A5\",\"Target\":\"C:\\\\a.exe\",\"Secret\":\"no\"}," +
            "{\"Id\":\"window:1\",\"Title\":\"W\",\"Subtitle\":\"\",\"Kind\":\"Window\",\"Icon\":\"E8A5\",\"Target\":\"0x1\",\"SessionOnly\":true}]," +
            "\"Aliases\":[{\"Alias\":\"aa\",\"CommandId\":\"app:a\",\"Note\":\"x\"}]}}"));
        Assert.Null(preview.Sections.Single(s => s.Id == "palette").Error);
        var palette = preview.Palette!;
        Assert.Single(palette.Pins); Assert.Equal("app:a", palette.Pins[0].Id);
        Assert.Equal("aa", palette.Aliases.Single().Alias);
        var merged = SettingsTransfer.Merge(new(), new(), preview, new()).Palette!;
        Assert.DoesNotContain("no", merged.Pins.Select(p => p.Target ?? ""));
    }
}
