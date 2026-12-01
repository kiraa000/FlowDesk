using System.Text.Json;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class PalettePersonalizationTests
{
    private static CommandItem Item(string id, string title, CommandKind kind = CommandKind.Action) =>
        new(id, title, kind.ToString(), kind, "\uE8A5", () => Task.CompletedTask);
    private static PaletteUsageStore Usage() => new("not-written.json");
    private static string StorePath(string name)
    {
        string folder = Path.Combine(TestPaths.Root, "opencode", "flowdesk-036a-tests", name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "palette-personalization.json");
    }

    [Fact] public async Task PinsAndAliasesRoundTripButSessionPinsDoNot()
    {
        string path = StorePath("roundtrip");
        var store = new PalettePersonalizationStore(path);
        Assert.True(store.Pin(PalettePin.Capture(Item("window:1", "Secret window", CommandKind.Window), "0x1234"), out _));
        Assert.True(store.Pin(PalettePin.Capture(Item("app:one", "One", CommandKind.App), @"D:\one.exe"), out _));
        Assert.True(store.Pin(PalettePin.Capture(Item("app:two", "Two", CommandKind.App), @"D:\two.exe"), out _));
        Assert.True(store.SetAlias("ace", "app:one", out _));
        await store.SaveAsync();
        string json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("0x1234", json); Assert.DoesNotContain("window:1", json);
        var loaded = new PalettePersonalizationStore(path); loaded.Load();
        Assert.Equal(new[] { "app:one", "app:two" }, loaded.Pins.Select(p => p.Id));
        Assert.Equal("app:one", loaded.ResolveAlias("ACE"));
        Assert.All(loaded.Pins, p => Assert.True(p.IsPersistent));
    }

    [Theory]
    [InlineData("tool:sha256")]
    [InlineData("color:hex")]
    [InlineData("emoji:1f600")]
    public void QueryResultRowsCannotBePinnedOrAliased(string id)
    {
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.False(store.Pin(PalettePin.Capture(Item(id, "Result", CommandKind.Action)), out string? pinError));
        Assert.False(string.IsNullOrEmpty(pinError));
        Assert.False(store.SetAlias("res", id, out string? aliasError));
        Assert.False(string.IsNullOrEmpty(aliasError));
        Assert.Empty(store.Pins); Assert.Empty(store.Aliases);
    }

    [Fact] public void SnippetPinsStayPersistent()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.True(store.Pin(PalettePin.Capture(Item("snippet:abc", "Signature", CommandKind.Action)), out _));
        Assert.True(store.Pins.Single().IsPersistent);
    }

    [Fact] public void GhostQueryResultPinsFromOlderVersionsAreDroppedOnLoadAndImport()
    {
        string path = StorePath("ghosts");
        var saved = new PalettePersonalizationData
        {
            Pins = [new("tool:sha256", "SHA", "", CommandKind.Action, ""), new("app:good", "Good", "", CommandKind.App, "", @"C:\good.exe")],
            Aliases = [new("hash", "tool:sha256"), new("g", "app:good")]
        };
        File.WriteAllText(path, JsonSerializer.Serialize(saved, JsonStore.Options));
        var store = new PalettePersonalizationStore(path); store.Load();
        Assert.Equal(new[] { "app:good" }, store.Pins.Select(p => p.Id));
        Assert.Equal(new[] { "app:good" }, store.Aliases.Select(a => a.CommandId));
    }

    [Fact] public void InvalidAndDuplicateSavedEntriesAreDropped()
    {
        string path = StorePath("invalid");
        var saved = new PalettePersonalizationData
        {
            Pins =
            [
                new("", "No id", "", CommandKind.App, ""),
                new("app:good", "Good", "", CommandKind.App, "", @"C:\good.exe"),
                new("app:good", "Duplicate", "", CommandKind.App, "")
            ],
            Aliases = [new("", "x"), new("dup", "a"), new("DUP", "b")]
        };
        File.WriteAllText(path, JsonSerializer.Serialize(saved, JsonStore.Options));
        var store = new PalettePersonalizationStore(path); store.Load();
        Assert.Single(store.Pins); Assert.Equal("Good", store.Pins[0].Title);
        Assert.Single(store.Aliases); Assert.Equal("a", store.Aliases[0].CommandId);
    }

    [Fact] public void DuplicateAliasesAreRejectedCaseInsensitively()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.True(store.SetAlias("Ace", "action:one", out _));
        Assert.False(store.SetAlias("ace", "action:two", out string? error));
        Assert.Contains("already", error ?? "");
        Assert.True(store.SetAlias("ACE", "action:one", out _));
        Assert.Equal("action:one", store.ResolveAlias("aCe"));
        Assert.True(store.RemoveAlias("ace")); Assert.Null(store.ResolveAlias("ace"));
    }

    [Fact] public void PinsAndAliasesRejectUnstableOrUnsafeInput()
    {
        Assert.False(PalettePin.TryNormalize(new("", "T", "", CommandKind.App, ""), out _, out _));
        Assert.False(PalettePin.TryNormalize(new("app:x", "T\n", "", CommandKind.App, ""), out _, out _));
        Assert.False(PalettePin.TryNormalize(new("app:x", "T", "", CommandKind.App, "", new string('p', 3000)), out _, out _));
        Assert.False(PaletteAlias.TryNormalize("", "app:x", out _, out _));
        Assert.False(PaletteAlias.TryNormalize(new string('a', 65), "app:x", out _, out _));
        Assert.False(PaletteAlias.TryNormalize("ok", "app:\0x", out _, out _));
        Assert.True(PalettePin.TryNormalize(new("app:x", "T", "", CommandKind.App, ""), out var pin, out _));
        Assert.True(pin!.IsPersistent);
    }

    [Fact] public void ExactAliasBeatsNormalFuzzyResultsAndWorksOutsideThem()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.True(store.SetAlias("acme", "action:zebra", out _));
        var zebra = Item("action:zebra", "Zebra");
        var fuzzy = Item("action:fuzzy", "Acme settings");
        var personalization = new PalettePersonalization(store) { ResolveCommand = id => id == "action:zebra" ? zebra : null };
        var search = new CommandSearch([new SnapshotCommandSource("all", () => [zebra, fuzzy])], Usage(), (_, _) => { }, personalization);
        var results = search.Query("ACME");
        Assert.Equal("action:zebra", results[0].Item.Id);
        Assert.Contains(results, m => m.Item.Id == "action:fuzzy");
        var promoted = personalization.Promote(results.Reverse().ToArray(), "acme", PaletteMode.Commands);
        Assert.Equal("action:zebra", promoted[0].Item.Id);
    }

    [Fact] public void PinsLeadTheEmptyQueryInStoredOrder()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var one = Item("app:one", "One", CommandKind.App);
        var two = Item("app:two", "Two", CommandKind.App);
        var recent = Item("app:recent", "Recent", CommandKind.App);
        Assert.True(store.Pin(PalettePin.Capture(one, @"C:\one.exe"), out _));
        Assert.True(store.Pin(PalettePin.Capture(two, @"C:\two.exe"), out _));
        var usage = Usage(); usage.Record("app:recent", DateTimeOffset.UtcNow);
        var items = new[] { recent, two, one };
        var personalization = new PalettePersonalization(store) { ResolvePin = p => items.FirstOrDefault(i => i.Id == p.Id) };
        var search = new CommandSearch([new SnapshotCommandSource("all", () => items)], usage, (_, _) => { }, personalization);
        var results = search.Query("");
        Assert.Equal(new[] { "app:one", "app:two", "app:recent" }, results.Take(3).Select(m => m.Item.Id));
        var promoted = personalization.Promote(results.Reverse().ToArray(), "", PaletteMode.Commands);
        Assert.Equal(new[] { "app:one", "app:two" }, promoted.Take(2).Select(m => m.Item.Id));
    }

    [Fact] public void ObsoletePinsAreIgnored()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var live = Item("app:live", "Live", CommandKind.App);
        Assert.True(store.Pin(PalettePin.Capture(Item("app:gone", "Gone", CommandKind.App)), out _));
        Assert.True(store.Pin(PalettePin.Capture(live, @"C:\live.exe"), out _));
        var personalization = new PalettePersonalization(store) { ResolvePin = p => p.Id == "app:live" ? live : null };
        var search = new CommandSearch([new SnapshotCommandSource("empty", () => [])], Usage(), (_, _) => { }, personalization);
        Assert.Equal("app:live", Assert.Single(search.Query("")).Item.Id);
    }

    [Fact] public async Task RealExecutableAndShellAumidIconsRoundTrip()
    {
        string exe = @"C:\Program Files\Very Long Vendor Name\Application\application.exe";
        string aumid = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";
        Assert.True(PalettePin.TryNormalize(new("app:exe", "Exe", "", CommandKind.App, exe), out var exePin, out _));
        Assert.True(PalettePin.TryNormalize(new("app:aumid", "Aumid", "", CommandKind.App, aumid), out var aumidPin, out _));
        Assert.Equal(exe, exePin!.Icon);
        Assert.Equal(aumid, aumidPin!.Icon);
        string path = StorePath("icons");
        var store = new PalettePersonalizationStore(path);
        Assert.True(store.Pin(exePin, out _)); Assert.True(store.Pin(aumidPin, out _));
        await store.SaveAsync();
        var loaded = new PalettePersonalizationStore(path); loaded.Load();
        Assert.Equal(new[] { exe, aumid }, loaded.Pins.Select(p => p.Icon));
        Assert.Equal(new[] { exe, aumid }, loaded.Transferable().Pins.Select(p => p.Icon));
    }

    [Fact] public void UnusableIconFallsBackToGlyphInsteadOfRejectingThePin()
    {
        string tooLong = @"C:\" + new string('a', PalettePin.MaxIconLength);
        Assert.True(PalettePin.TryNormalize(new("app:long", "Long", "", CommandKind.App, tooLong), out var pin, out _));
        Assert.Equal(PalettePin.DefaultIcon, pin!.Icon);
        Assert.True(PalettePin.TryNormalize(new("app:control", "Control", "", CommandKind.App, "a\0b"), out var control, out _));
        Assert.Equal(PalettePin.DefaultIcon, control!.Icon);
    }

    [Fact] public void NetworkOrDeviceIconFromAnImportedPinFallsBackToGlyph()
    {
        Assert.True(PalettePin.TryNormalize(new(@"registry:HKEY_CURRENT_USER\SOFTWARE", "Software", "", CommandKind.Registry,
            @"\\attacker\share\icon.exe"), out var pin, out _));
        Assert.Equal(PalettePin.DefaultIcon, pin!.Icon);
        Assert.True(PalettePin.TryNormalize(new("app:dev", "Dev", "", CommandKind.App, @"\\.\pipe\x"), out var device, out _));
        Assert.Equal(PalettePin.DefaultIcon, device!.Icon);
    }

    [Fact] public void PinBudgetIsSharedByPersistentAndSessionPins()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        for (int i = 0; i < 25; i++)
            Assert.True(store.Pin(PalettePin.Capture(Item("app:" + i, "App " + i, CommandKind.App), @"C:\app.exe"), out _));
        for (int i = 0; i < 25; i++)
            Assert.True(store.Pin(PalettePin.Capture(Item("window:" + i, "Window " + i, CommandKind.Window)), out _));
        Assert.Equal(PalettePersonalizationData.MaxPins, store.Pins.Count);
        Assert.False(store.Pin(PalettePin.Capture(Item("app:overflow", "Overflow", CommandKind.App)), out string? persistentError));
        Assert.Contains("50", persistentError ?? "");
        Assert.False(store.Pin(PalettePin.Capture(Item("window:overflow", "Overflow", CommandKind.Window)), out string? sessionError));
        Assert.Contains("50", sessionError ?? "");
    }

    [Fact] public void ReplaceSanitizesImportAndDropsSessionPins()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.True(store.Pin(PalettePin.Capture(Item("app:old", "Old", CommandKind.App), @"C:\old.exe"), out _));
        Assert.True(store.SetAlias("old", "app:old", out _));
        var import = new PalettePersonalizationData
        {
            Pins =
            [
                new("window:1", "Secret", "", CommandKind.Window, "", "0x1", "", SessionOnly: true),
                new("app:new", "New", "", CommandKind.App, "", @"C:\new.exe"),
                new("app:new", "Duplicate", "", CommandKind.App, "", @"C:\dupe.exe"),
                new("", "No id", "", CommandKind.App, "", @"C:\bad.exe")
            ],
            Aliases = [new("ace", "app:new"), new("ACE", "app:other")]
        };
        var stored = store.Replace(import);
        Assert.Equal("app:new", Assert.Single(store.Pins).Id);
        Assert.Equal("app:new", Assert.Single(store.Aliases).CommandId);
        Assert.Equal("app:new", store.ResolveAlias("ace"));
        Assert.Equal("app:new", stored.Pins.Single().Id);
        Assert.DoesNotContain(store.Pins, p => p.SessionOnly);
        Assert.Null(store.ResolveAlias("old"));
    }

    [Fact] public void PromoteReappliesPinsAndAliasAfterStreamingMerge()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var pinnedBookmark = Item("bookmark:docs", "Docs", CommandKind.Bookmark);
        var recentAction = Item("action:recent", "Recent action");
        var aliasBookmark = Item("bookmark:manual", "Manual", CommandKind.Bookmark);
        Assert.True(store.Pin(PalettePin.Capture(pinnedBookmark, "https://docs.example"), out _));
        Assert.True(store.SetAlias("manual", "bookmark:manual", out _));
        var personalization = new PalettePersonalization(store)
        {
            ResolvePin = p => p.Id == "bookmark:docs" ? pinnedBookmark : null,
            ResolveCommand = id => id == "bookmark:manual" ? aliasBookmark : null
        };
        var merged = PaletteResultMerge.Merge(
            [new(recentAction, 100, []), new(pinnedBookmark, 50, [])], PaletteMode.Commands);
        Assert.Equal("action:recent", merged[0].Item.Id); // bookmark grouping put the pinned row behind
        var promoted = personalization.Promote(merged, "", PaletteMode.Commands);
        Assert.Equal("bookmark:docs", promoted[0].Item.Id);
        var aliasMerged = PaletteResultMerge.Merge(
            [new(recentAction, 100, []), new(aliasBookmark, 50, [])], PaletteMode.Commands);
        var aliasPromoted = personalization.Promote(aliasMerged, "manual", PaletteMode.Commands);
        Assert.Equal("bookmark:manual", aliasPromoted[0].Item.Id);
    }

    [Fact] public void PromoteReAddsPinnedRowDroppedByTheMergeCap()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var pinned = Item("bookmark:docs", "Docs", CommandKind.Bookmark);
        var action = Item("action:recent", "Recent action");
        Assert.True(store.Pin(PalettePin.Capture(pinned, "https://docs.example"), out _));
        var personalization = new PalettePersonalization(store) { ResolvePin = p => p.Id == "bookmark:docs" ? pinned : null };
        var promoted = personalization.Promote([new(action, 100, [])], "", PaletteMode.Commands);
        Assert.Equal(new[] { "bookmark:docs", "action:recent" }, promoted.Select(m => m.Item.Id));
    }

    [Fact] public async Task EphemeralPinsStayInMemoryAndLoseTargets()
    {
        var window = PalettePin.Capture(Item("window:1", "Notepad", CommandKind.Window), "0xabc");
        var clipboard = PalettePin.Capture(Item("clipboard:1", "secret text", CommandKind.Clipboard), "secret text");
        Assert.True(window.SessionOnly); Assert.Null(window.Target); Assert.False(window.IsPersistent);
        Assert.True(clipboard.SessionOnly); Assert.Null(clipboard.Target); Assert.False(clipboard.IsPersistent);
        string path = StorePath("ephemeral");
        var store = new PalettePersonalizationStore(path);
        Assert.True(store.Pin(window, out _)); Assert.True(store.Pin(clipboard, out _));
        Assert.Empty(store.Transferable().Pins);
        await store.SaveAsync();
        var loaded = new PalettePersonalizationStore(path); loaded.Load();
        Assert.Empty(loaded.Pins);
        Assert.DoesNotContain("secret text", await File.ReadAllTextAsync(path));
    }

    [Fact] public async Task LargeClipboardTitleStillPinsAsSessionOnlyWithoutPersistingSecrets()
    {
        string secret = "CONFIDENTIAL " + new string('x', PalettePin.MaxTitleLength * 2);
        var item = new CommandItem("clipboard:1", secret, "", CommandKind.Clipboard, "\uE8A5", () => Task.CompletedTask);
        var pin = PalettePin.Capture(item, secret);
        Assert.True(pin.SessionOnly);
        Assert.Null(pin.Target);
        Assert.True(pin.Title.Length <= PalettePin.MaxTitleLength);
        Assert.StartsWith("CONFIDENTIAL ", pin.Title);
        string path = StorePath("clipboard-long");
        var store = new PalettePersonalizationStore(path);
        Assert.True(store.Pin(pin, out string? error));
        Assert.Null(error);
        Assert.Empty(store.Transferable().Pins);
        await store.SaveAsync();
        var loaded = new PalettePersonalizationStore(path); loaded.Load();
        Assert.Empty(loaded.Pins);
        string json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("clipboard:1", json);
        Assert.DoesNotContain("CONFIDENTIAL", json);
    }

    [Fact] public void CaptureKeepsTheLiveItemAndOnlyTruncatesDisplayFields()
    {
        string title = new('t', PalettePin.MaxTitleLength + 44);
        string subtitle = new('s', PalettePin.MaxSubtitleLength + 88);
        string synonyms = new('y', PalettePin.MaxSynonymsLength + 100);
        var item = new CommandItem("app:long", title, subtitle, CommandKind.App, "\uE8A5", () => Task.CompletedTask,
            Synonyms: synonyms);
        var pin = PalettePin.Capture(item, @"C:\long.exe");
        // The live result keeps its complete identity/action payload; only the pin display is limited.
        Assert.Equal(title, item.Title);
        Assert.Equal(subtitle, item.Subtitle);
        Assert.Equal(synonyms, item.Synonyms);
        Assert.Equal(@"C:\long.exe", pin.Target);
        Assert.Equal(PalettePin.MaxTitleLength, pin.Title.Length);
        Assert.Equal(title[..(PalettePin.MaxTitleLength - 1)] + "…", pin.Title);
        Assert.Equal(PalettePin.MaxSubtitleLength, pin.Subtitle.Length);
        Assert.Equal(subtitle[..(PalettePin.MaxSubtitleLength - 1)] + "…", pin.Subtitle);
        Assert.Equal(PalettePin.MaxSynonymsLength, pin.Synonyms.Length);
        Assert.Equal(synonyms[..(PalettePin.MaxSynonymsLength - 1)] + "…", pin.Synonyms);
        Assert.True(PalettePin.TryNormalize(pin, out var normalized, out string? error));
        Assert.Null(error);
        Assert.Equal(PalettePin.MaxTitleLength, normalized!.Title.Length);
        // A short display value is passed through untouched.
        Assert.Equal("Recents", PalettePin.Capture(Item("app:short", "Recents")).Title);
    }

    [Theory]
    [InlineData("w anything")]
    [InlineData("W anything")]
    [InlineData(">echo")]
    [InlineData("ai hello")]
    [InlineData("AI hello")]
    [InlineData("?query")]
    [InlineData("=1")]
    [InlineData("reg HKCU")]
    [InlineData("REG HKCU")]
    [InlineData("Reg HKCU\\Software")]
    public void AliasesThatStartWithAModePrefixAreRejected(string alias)
    {
        Assert.False(PaletteAlias.TryNormalize(alias, "action:one", out var result, out string? error));
        Assert.Null(result);
        Assert.Contains("prefix", error ?? "");
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.False(store.SetAlias(alias, "action:one", out _));
    }

    [Fact] public void PlainModeLikeAliasesAreAllowedAndDoNotActivateModes()
    {
        // A prefix needs its trailing space (or, for reg, the full "reg "), so a bare word is not a mode.
        Assert.Null(PalettePrefixes.Match("w"));
        Assert.Null(PalettePrefixes.Match("work"));
        Assert.NotNull(PalettePrefixes.Match("w "));
        Assert.True(PaletteAlias.TryNormalize("w", "action:one", out var w, out _));
        Assert.Equal("w", w!.Alias);
        Assert.True(PaletteAlias.TryNormalize("work", "action:two", out var work, out _));
        Assert.Equal("work", work!.Alias);
        var store = new PalettePersonalizationStore("not-written.json");
        Assert.True(store.SetAlias("w", "action:one", out _));
        Assert.True(store.SetAlias("work", "action:two", out _));
        Assert.Equal("action:one", store.ResolveAlias("W"));
        Assert.Equal("action:two", store.ResolveAlias("WORK"));
        Assert.NotEqual(store.ResolveAlias("w"), store.ResolveAlias("work"));
    }

    [Fact] public void LimitResultsKeepsAnExactAliasFirstWithinEighty()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var aliasItem = Item("action:alias", "Alias target");
        Assert.True(store.SetAlias("ace", "action:alias", out _));
        var personalization = new PalettePersonalization(store) { ResolveCommand = id => id == "action:alias" ? aliasItem : null };
        var matches = Enumerable.Range(0, 80)
            .Select(i => new CommandMatch(Item("action:" + i, "Action " + i), 1000 - i, [])).ToArray();
        var results = personalization.Promote(matches, "ace", PaletteMode.Commands);
        Assert.Equal(80, results.Count);
        Assert.Equal("action:alias", results[0].Item.Id);
        Assert.Equal(80, results.Select(m => m.Item.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(results.Skip(1), m => m.Item.Id == "action:alias");
    }

    [Fact] public void LimitResultsKeepsPinsInStoredOrderWithinEighty()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var pinned = Enumerable.Range(0, 50).Select(i => Item("app:" + i, "App " + i, CommandKind.App)).ToArray();
        foreach (var item in pinned) Assert.True(store.Pin(PalettePin.Capture(item, @"C:\app.exe"), out _));
        var personalization = new PalettePersonalization(store) { ResolvePin = pin => pinned.FirstOrDefault(i => i.Id == pin.Id) };
        var matches = Enumerable.Range(0, 80)
            .Select(i => new CommandMatch(Item("action:" + i, "Action " + i), 500 - i, [])).ToArray();
        var results = personalization.Promote(matches, "", PaletteMode.Commands);
        Assert.Equal(80, results.Count);
        Assert.Equal(pinned.Select(p => p.Id), results.Take(pinned.Length).Select(m => m.Item.Id));
        Assert.Equal(80, results.Select(m => m.Item.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact] public void LimitResultsKeepsADisplacedAiFallbackLast()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var aliasItem = Item("action:alias", "Alias target");
        Assert.True(store.SetAlias("ace", "action:alias", out _));
        var personalization = new PalettePersonalization(store) { ResolveCommand = id => id == "action:alias" ? aliasItem : null };
        var matches = Enumerable.Range(0, 100)
            .Select(i => new CommandMatch(Item("action:" + i, "Action " + i), 1000 - i, [])).ToList();
        matches.Add(new(Item("ai:ask", "Ask AI", CommandKind.Ai), 1, []));
        var results = personalization.Promote(matches, "ace", PaletteMode.Commands);
        Assert.Equal(80, results.Count);
        Assert.Equal("ai:ask", results[^1].Item.Id);
        Assert.Single(results, m => m.Item.Id == "ai:ask");
    }

    [Fact] public void LimitResultsDoesNotDuplicateAFallbackThatIsAlreadyPinned()
    {
        var store = new PalettePersonalizationStore("not-written.json");
        var ai = Item("ai:ask", "Ask AI", CommandKind.Ai);
        Assert.True(store.Pin(PalettePin.Capture(ai), out _));
        var personalization = new PalettePersonalization(store) { ResolvePin = pin => pin.Id == "ai:ask" ? ai : null };
        var matches = Enumerable.Range(0, 80)
            .Select(i => new CommandMatch(Item("action:" + i, "Action " + i), 1000 - i, [])).ToArray();
        var results = personalization.Promote(matches, "", PaletteMode.Commands);
        Assert.Equal(80, results.Count);
        Assert.Equal("ai:ask", results[0].Item.Id);
        Assert.Single(results, m => m.Item.Id == "ai:ask");
    }
}
