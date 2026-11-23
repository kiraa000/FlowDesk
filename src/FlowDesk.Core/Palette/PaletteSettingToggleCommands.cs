namespace FlowDesk.Core.Palette;

/// <summary>
/// One boolean FlowDesk setting the palette can turn on or off. The palette never writes
/// <c>AppSettings</c> directly: the app binds every id to the existing Settings view-model property
/// so apply and persistence behaviour stays in one place.
/// </summary>
public sealed record PaletteSettingToggle(string Id, string Label, string Synonyms);

/// <summary>The Discoverable settings; ids are stable because the app binds them to view-model properties.</summary>
public static class PaletteSettingToggleCatalog
{
    public static IReadOnlyList<PaletteSettingToggle> All { get; } =
    [
        new("quick-look", "Quick Look", "quick look space preview files"),
        new("clipboard-history", "Clipboard history", "clipboard history copy text"),
        new("hot-corners", "Hot corners", "hot corners screen corners"),
        new("auto-game-mode", "Automatic game mode", "automatic game mode full screen detect"),
        new("lone-win-palette", "Windows-key palette", "lone win windows key palette shortcut"),
        new("window-shortcuts", "Window shortcuts", "window shortcuts hotkeys alt"),
        new("minimize-previous", "Minimize previous windows", "minimize previous windows leave"),
        new("resize-touching", "Resize touching windows together", "resize touching windows shared borders"),
        new("palette-windows", "Windows results in the palette", "windows results open windows switch"),
        new("palette-files", "File search in the palette", "file search files folders"),
        new("palette-edge-bookmarks", "Edge bookmarks in the palette", "edge bookmarks favourites"),
        new("palette-chrome-bookmarks", "Chrome bookmarks in the palette", "chrome bookmarks favourites"),
        new("palette-firefox-bookmarks", "Firefox bookmarks in the palette", "firefox bookmarks favourites"),
        new("palette-calculator", "Calculator results in the palette", "calculator math conversions"),
        new("palette-system", "System commands in the palette", "system commands lock sleep shutdown"),
        new("palette-web", "Web search in the palette", "web search internet browser")
    ];
}

/// <summary>
/// One table-driven source for "Turn X on/off" commands. The state is read at snapshot time for
/// the row title and read again when the row runs, so a palette left open never applies a stale
/// target. <paramref name="set"/> must route to the existing setting property, not the raw store.
/// </summary>
public static class PaletteSettingToggleCommands
{
    public static IReadOnlyList<CommandItem> Create(
        IReadOnlyList<PaletteSettingToggle> toggles,
        Func<string, bool> isOn,
        Action<string, bool> set,
        Func<string, bool>? available = null)
    {
        var items = new List<CommandItem>();
        foreach (var toggle in toggles)
        {
            if (available is not null && !available(toggle.Id)) continue;
            bool on = isOn(toggle.Id);
            string title = (on ? "Turn off " : "Turn on ") + toggle.Label;
            string id = toggle.Id;
            items.Add(new("action:toggle-" + id, title,
                "FlowDesk setting · " + (on ? "On" : "Off") + " now", CommandKind.Action, "\uE73E",
                () => { set(id, !isOn(id)); return Task.CompletedTask; },
                Synonyms: toggle.Synonyms + " toggle turn on turn off", ActionHint: on ? "Turn off" : "Turn on"));
        }
        return items;
    }
}
