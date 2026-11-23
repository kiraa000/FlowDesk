using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteActionDepthTests
{
    [Fact] public void ToggleCatalogHasStableUniqueIdsAndReadableLabels()
    {
        var catalog = PaletteSettingToggleCatalog.All;
        Assert.Equal(["quick-look", "clipboard-history", "hot-corners", "auto-game-mode", "lone-win-palette",
            "window-shortcuts", "minimize-previous", "resize-touching", "palette-windows", "palette-files",
            "palette-edge-bookmarks", "palette-chrome-bookmarks", "palette-firefox-bookmarks", "palette-calculator",
            "palette-system", "palette-web"], catalog.Select(t => t.Id));
        Assert.Equal(catalog.Count, catalog.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(catalog, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Label));
            Assert.False(t.Label.Contains("toggle", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(t.Synonyms));
        });
        Assert.Contains(catalog, t => t.Id == "quick-look" && t.Label == "Quick Look");
        Assert.Contains(catalog, t => t.Id == "lone-win-palette" && t.Label.Contains("Windows-key"));
    }

    [Fact] public async Task ToggleTitlesReadStateAtSnapshotAndRunAgainstCurrentState()
    {
        var state = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["quick-look"] = false,
            ["clipboard-history"] = true
        };
        var toggles = PaletteSettingToggleCatalog.All.Where(t => state.ContainsKey(t.Id)).ToArray();
        var items = PaletteSettingToggleCommands.Create(toggles, id => state[id], (id, value) => state[id] = value);
        Assert.Equal(2, items.Count);

        var quickLook = items.Single(i => i.Id == "action:toggle-quick-look");
        Assert.Equal("Turn on Quick Look", quickLook.Title);
        Assert.Contains("Off now", quickLook.Subtitle);
        Assert.Equal("Turn on", quickLook.ActionHint);
        Assert.Equal("Turn off Clipboard history", items.Single(i => i.Id == "action:toggle-clipboard-history").Title);

        // The palette stayed open while the setting changed: the closure must toggle what is true now,
        // not replay the stale snapshot target ("on").
        state["quick-look"] = true;
        await quickLook.Primary();
        Assert.False(state["quick-look"]);
        Assert.Equal("Turn off Clipboard history", items.Single(i => i.Id == "action:toggle-clipboard-history").Title);
    }

    [Fact] public async Task EveryAvailableToggleRunsThroughTheSuppliedSetter()
    {
        var state = PaletteSettingToggleCatalog.All.ToDictionary(t => t.Id, _ => false, StringComparer.Ordinal);
        var writes = new List<(string Id, bool Value)>();
        var items = PaletteSettingToggleCommands.Create(PaletteSettingToggleCatalog.All,
            id => state[id], (id, value) => { writes.Add((id, value)); state[id] = value; });

        foreach (var item in items) await item.Primary();

        Assert.Equal(PaletteSettingToggleCatalog.All.Count, items.Count);
        Assert.Equal(PaletteSettingToggleCatalog.All.Select(t => t.Id), writes.Select(w => w.Id));
        Assert.All(writes, w => Assert.True(w.Value));
        Assert.All(state, pair => Assert.True(pair.Value));
    }

    [Fact]
    public void UnboundTogglesAreHiddenAndDoNotAppearAsDeadRows()
    {
        var state = new Dictionary<string, bool>(StringComparer.Ordinal) { ["quick-look"] = false };
        var items = PaletteSettingToggleCommands.Create(PaletteSettingToggleCatalog.All,
            id => state[id], (id, value) => state[id] = value, id => state.ContainsKey(id));
        Assert.Equal("action:toggle-quick-look", Assert.Single(items).Id);
    }

    [Fact] public async Task WorkspaceRenameAndDeleteUseCurrentDelegateById()
    {
        var renamed = new List<string>();
        var deleted = new List<string>();
        var items = PaletteWorkspaceCommands.Create([new("w1", "Study")],
            id => { renamed.Add(id); return Task.CompletedTask; },
            id => { deleted.Add(id); return Task.CompletedTask; });

        Assert.Equal(["Rename workspace Study", "Delete workspace Study"], items.Select(i => i.Title));
        await items[0].Primary();
        Assert.Equal(["w1"], renamed);

        var delete = items[1];
        Assert.Equal("action:delete-workspace:w1", delete.Id);
        var action = Assert.Single(delete.Actions);
        Assert.True(action.NeedsConfirm);
        Assert.Contains("Press Enter again", action.ConfirmationPrompt);
        Assert.Contains("Study", action.ConfirmationPrompt);
        await action.Run();
        Assert.Equal(["w1"], deleted);
    }

    [Fact] public async Task NamedFocusPresetAppliesItsDurationAndStarts()
    {
        var started = new List<int>();
        var items = PaletteFocusCommands.Create(new(false, false, true, false, false),
            duration => { started.Add(duration); return Task.CompletedTask; },
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException());

        var preset = Assert.Single(items, i => i.Title == "Start Focus 50 min");
        await preset.Primary();
        Assert.Equal([50], started);
        Assert.Contains(new ActionCommandSource(() => items).Query("start focus 50"), match => match.Item.Title == "Start Focus 50 min");
    }
}
