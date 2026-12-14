using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiExpandedWindowsSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(TestPaths.Root, "TASK-048", "expanded-" + Guid.NewGuid().ToString("N"));
    private static readonly AiActionCatalog Catalogue = new([], [], [], []);
    public static IEnumerable<object[]> Ids => AiWindowsSettings.All.Select(s => new object[] { s.Id });
    private static string Valid(AiSettingDefinition s) => s.Choices is not null ? JsonSerializer.Serialize(s.Choices[^1]) :
        s.Colour ? "\"#1234AB\"" : s.Boolean ? "true" : s.Max.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static AiActionDecision Parse(string id, string json) => Assert.Single(AiSafeActions.Parse(
        "{\"actions\":[{\"name\":\"set_setting\",\"setting\":" + JsonSerializer.Serialize(id) + ",\"value\":" + json + "}]}", Catalogue));
    private AiSettingsTransaction Transaction(IAiWindowsSettingsBackend backend) => new(backend, Path.Combine(folder, "undo.json"));

    [Theory, MemberData(nameof(Ids))]
    public void EachIdEnforcesJsonTypeRangeAndRejectsInjection(string id)
    {
        var s = AiWindowsSettings.Find(id)!;
        var valid = Parse(id, Valid(s));
        Assert.True(valid.Allowed); Assert.True(AiSafeActions.IsValid(valid.Action!, Catalogue));
        foreach (string bad in new[] { "null", "{}", "[]", "\"on; powershell.exe evil\"", "\"HKCU\\\\arbitrary\"" })
            Assert.False(Parse(id, bad).Allowed);
        if (s.Choices is not null || s.Colour)
        {
            Assert.False(Parse(id, "1").Allowed); Assert.False(Parse(id, "true").Allowed);
            Assert.False(Parse(id, "\"arbitrary\"").Allowed);
        }
        else if (s.Boolean) { Assert.False(Parse(id, "0").Allowed); Assert.False(Parse(id, "\"true\"").Allowed); }
        else
        {
            Assert.True(Parse(id, s.Min.ToString()).Allowed); Assert.True(Parse(id, s.Max.ToString()).Allowed);
            Assert.False(Parse(id, (s.Min - 1).ToString()).Allowed); Assert.False(Parse(id, (s.Max + 1).ToString()).Allowed);
            Assert.False(Parse(id, "1.5").Allowed); Assert.False(Parse(id, "\"1\"").Allowed); Assert.False(Parse(id, "true").Allowed);
        }
        Assert.Contains(id, AiWindowsSettings.Prompt);
    }

    [Theory, MemberData(nameof(Ids))]
    public void EachNativeMappingReadsAppliesNotifiesAndRestoresExactSnapshotAfterRestart(string id)
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os);
        var before = backend.Capture(id);
        var tx = Transaction(backend);
        var definition = AiWindowsSettings.Find(id)!;
        string target = Valid(definition);
        using (var json = JsonDocument.Parse(target))
            if (definition.Decode(json.RootElement) == before.Value)
                target = definition.Choices is not null ? JsonSerializer.Serialize(definition.Choices[0]) : definition.Boolean ? "false" : definition.Min.ToString();
        var changes = tx.Prepare([Parse(id, target).Action!]);
        Assert.Empty(os.Calls);
        tx.Apply(changes);
        Assert.Equal(changes[0].After, backend.Read(id));
        Assert.NotEmpty(os.Calls);
        string[] applyCalls = os.Calls.ToArray(); os.Calls.Clear();
        Transaction(new WindowsAiSettingsBackend(os)).Undo();
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(backend.Capture(id)));
        Assert.NotEmpty(os.Calls);
        foreach (var signal in applyCalls.Where(c => c.StartsWith("notify:") || c is "refresh-explorer" or "reload-cursors")) Assert.Contains(signal, os.Calls);
        string expected = id switch
        {
            "pointer_precision" => "mouse:profile+broadcast",
            "pointer_size" or "pointer_style" => "reload-cursors",
            "file_extensions" or "hidden_files" => "refresh-explorer",
            "taskbar_alignment" => "notify:TraySettings",
            "taskbar_autohide" => "taskbar:state",
            "background_colour" => "wallpaper:apply",
            "cursor_blink_ms" => @"notify:Control Panel\Desktop",
            "app_theme" or "windows_theme" or "accent_colour" or "accent_title_bars" or "accent_taskbar" or "transparency" => "notify:ImmersiveColorSet",
            _ => "spi:profile+broadcast"
        };
        Assert.Contains(expected, applyCalls);
    }

    [Fact]
    public void PrecisionUsesDefaultTupleAndRestoresNonstandardThresholdsExactly()
    {
        foreach (var (value, tuple) in new[] { ("false", new[] { 0, 0, 0 }), ("true", new[] { 6, 10, 1 }) })
        {
            int[] original = value == "false" ? [9, 17, 2] : [9, 17, 0];
            var os = new FakePlatform { Mouse = original.ToArray() }; var backend = new WindowsAiSettingsBackend(os);
            var tx = Transaction(backend); tx.Apply(tx.Prepare([Parse("pointer_precision", value).Action!]));
            Assert.Equal(tuple, os.Mouse); tx.Undo(); Assert.Equal(original, os.Mouse);
        }
    }

    [Fact]
    public void PointerSizeUpdatesBothFixedValuesAndStyleReloadsCursors()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os);
        backend.Apply("pointer_size", 15);
        Assert.Equal(256, os.Registry[(WindowsAiSettingsBackend.Cursors, "CursorBaseSize")].Number);
        Assert.Equal(15, os.Registry[(WindowsAiSettingsBackend.Accessibility, "CursorSize")].Number);
        backend.Apply("pointer_style", 2);
        Assert.Equal(2, os.Registry[(WindowsAiSettingsBackend.Accessibility, "CursorType")].Number);
        Assert.Contains("reload-cursors", os.Calls);
    }

    [Fact]
    public void ColourByteOrdersAndAllNamedColoursAreFixed()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os);
        backend.Apply("accent_colour", 0x1234ab);
        Assert.Equal(unchecked((int)0xffab3412), os.Registry[(WindowsAiSettingsBackend.Dwm, "AccentColor")].Number);
        Assert.Equal(unchecked((int)0xff1234ab), os.Registry[(WindowsAiSettingsBackend.Dwm, "ColorizationColor")].Number);
        Assert.Equal(0x1234ab, backend.Read("accent_colour"));
        foreach (string name in new[] { "black", "white", "red", "green", "blue", "orange" }) Assert.True(Parse("accent_colour", JsonSerializer.Serialize(name)).Allowed);
        foreach (string bad in new[] { "#123", "#12345678", "#GG1234", "#123456;evil", "rgb(1,2,3)" }) Assert.False(Parse("accent_colour", JsonSerializer.Serialize(bad)).Allowed);
    }

    [Fact]
    public void LegacyThemeWritesBothThemesAndUndoRestoresThemSeparately()
    {
        var os = new FakePlatform();
        os.Registry[(WindowsAiSettingsBackend.Personalize, "AppsUseLightTheme")] = new(true, 4, 0);
        os.Registry[(WindowsAiSettingsBackend.Personalize, "SystemUsesLightTheme")] = new(true, 4, 1);
        var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var legacy = AiSafeActions.Validate("theme", "dark", null, Catalogue);
        Assert.True(legacy.Allowed);
        var changes = tx.Prepare([legacy.Action!]); Assert.Equal("windows_theme", Assert.Single(changes).Id);
        tx.Apply(changes); Assert.Equal(0, backend.Read("app_theme")); Assert.Equal(0, backend.Read("windows_theme"));
        tx.Undo(); Assert.Equal(0, backend.Read("app_theme")); Assert.Equal(1, backend.Read("windows_theme"));
        Assert.Throws<InvalidOperationException>(() => tx.Prepare([legacy.Action!, Parse("app_theme", "\"light\"").Action!]));
    }

    [Fact]
    public void RegistryAbsenceAndUnexpectedTypesAreNotFlattened()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        Assert.False(os.Registry.ContainsKey((WindowsAiSettingsBackend.Advanced, "HideFileExt")));
        tx.Apply(tx.Prepare([Parse("file_extensions", "true").Action!])); tx.Undo();
        Assert.False(os.Registry.ContainsKey((WindowsAiSettingsBackend.Advanced, "HideFileExt")));
        os.Registry[(WindowsAiSettingsBackend.Personalize, "EnableTransparency")] = new(true, 1, Text: "1");
        os.Calls.Clear(); Assert.Throws<InvalidOperationException>(() => tx.Prepare([Parse("transparency", "true").Action!]));
        Assert.Empty(os.Calls);
    }

    [Fact]
    public void StaleRawRegistryStateIsRefusedEvenIfTheDisplayedValueHasNotChanged()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var changes = tx.Prepare([Parse("file_extensions", "true").Action!]);
        os.Registry[(WindowsAiSettingsBackend.Advanced, "HideFileExt")] = new(true, 4, 1); // Same effective value, no longer absent.
        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes)); Assert.Empty(os.Calls);
    }

    [Fact]
    public void SlideshowIsClearlyRefusedWithoutJournalOrWrites()
    {
        var os = new FakePlatform(); os.Wallpaper = os.Wallpaper with { Slideshow = true };
        var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var ex = Assert.Throws<AiSettingRefusedException>(() => tx.Prepare([Parse("background_colour", "\"red\"").Action!]));
        Assert.Contains("slideshow", ex.Message); Assert.False(tx.HasUndo); Assert.Empty(os.Calls);
    }

    [Fact]
    public void Solid_colour_wallpaper_journals_as_restored_without_a_wallpaper_path()
    {
        var os = new FakePlatform { Wallpaper = new(0x102030, 4, true, false, [new("monitor-1", ""), new("monitor-2", "")]) };
        var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var before = backend.Capture("background_colour");
        Assert.True(before.Wallpaper!.SolidColour); Assert.False(before.Wallpaper.Enabled);
        tx.Apply(tx.Prepare([Parse("background_colour", "\"blue\"").Action!]));
        tx.Undo();
        Assert.False(tx.HasUndo);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(backend.Capture("background_colour")));
        Assert.All(os.Wallpaper.Monitors, m => Assert.Equal("", m.Path));
    }

    [Fact]
    public void WallpaperAndTaskbarKeepAllPriorDetails()
    {
        var os = new FakePlatform { Taskbar = 2 }; var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var old = os.Wallpaper;
        tx.Apply(tx.Prepare([Parse("background_colour", "\"blue\"").Action!, Parse("taskbar_autohide", "true").Action!]));
        Assert.False(os.Wallpaper.Enabled); Assert.Equal(3, os.Taskbar);
        tx.Undo(); Assert.Equal(2, os.Taskbar);
        Assert.Equal(JsonSerializer.Serialize(old), JsonSerializer.Serialize(os.Wallpaper));
    }

    [Fact]
    public void BlinkRegistryAndNativeTimeRestoreIndependently()
    {
        var os = new FakePlatform { Blink = 530 }; var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        os.Registry[(WindowsAiSettingsBackend.Desktop, "CursorBlinkRate")] = new(true, 1, Text: "500");
        tx.Apply(tx.Prepare([Parse("cursor_blink_ms", "0").Action!]));
        Assert.Equal(-1, os.Blink); Assert.Equal("-1", os.Registry[(WindowsAiSettingsBackend.Desktop, "CursorBlinkRate")].Text);
        tx.Undo(); Assert.Equal(530, os.Blink); Assert.Equal("500", os.Registry[(WindowsAiSettingsBackend.Desktop, "CursorBlinkRate")].Text);
    }

    [Fact]
    public void OriginalIntegerOnlyJournalStillRestoresSpiValues()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "undo.json"), "[{\"Id\":\"pointer_speed\",\"Before\":10,\"After\":14}]");
        var os = new FakePlatform(); Transaction(new WindowsAiSettingsBackend(os)).Undo(); Assert.Equal(10, os.Spi[0x70]);
    }

    [Fact]
    public void PartialMultiValueWriteRollsBackEveryRawValueAndLeavesNothingToUndo()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        os.Registry[(WindowsAiSettingsBackend.Dwm, "AccentColor")] = new(true, 4, unchecked((int)0xff224466));
        var before = backend.Capture("accent_colour");
        var changes = tx.Prepare([Parse("accent_colour", "\"#ABCDEF\"").Action!]);
        os.FailRegistryWrite = 3;
        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(backend.Capture("accent_colour")));
        Assert.False(tx.HasUndo);
    }

    // 1.4.6 bug: SPI_SETCURSORS returns FALSE on Windows 11 although it reloads the cursors. That made a pointer
    // size change roll back, kept its journal, made Undo fail forever, and so blocked every later plan (theme too).
    [Fact]
    public void Refused_cursor_reload_still_applies_pointer_size_and_undo_clears()
    {
        var os = new FakePlatform { RefuseCursorReload = true }; var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend); var before = backend.Capture("pointer_size");
        tx.Apply(tx.Prepare([Parse("pointer_size", "3").Action!]));
        Assert.Equal(3, backend.Read("pointer_size")); Assert.True(tx.HasUndo);
        Transaction(new WindowsAiSettingsBackend(os)).Undo();
        Assert.False(tx.HasUndo);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(backend.Capture("pointer_size")));
    }

    [Fact]
    public void Journal_left_by_146_no_longer_blocks_light_mode_and_undo_restores_dark()
    {
        var os = ThemedPlatform();
        Directory.CreateDirectory(folder);
        // The rolled-back pointer batch exactly as 1.4.6 left it; Windows already matches its snapshot.
        File.WriteAllText(Path.Combine(folder, "undo.json"), "[{\"Id\":\"pointer_size\",\"Before\":1,\"After\":3,\"Snapshot\":{\"Value\":1," +
            "\"Registry\":[{\"Exists\":true,\"Kind\":4,\"Number\":48,\"Text\":null},{\"Exists\":true,\"Kind\":4,\"Number\":1,\"Text\":null}]," +
            "\"Mouse\":null,\"Wallpaper\":null,\"Native\":null}}]");
        var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        var changes = tx.Prepare([Theme("light")]);
        Assert.Equal(["app_theme", "windows_theme"], changes.Select(c => c.Id));
        tx.Apply(changes);
        Assert.Equal(1, backend.Read("app_theme")); Assert.Equal(1, backend.Read("windows_theme"));
        // The pointer entry had nothing left to undo, so only the theme stays saved.
        Assert.DoesNotContain("pointer_size", File.ReadAllText(Path.Combine(folder, "undo.json")));
        tx.Undo();
        Assert.Equal(0, backend.Read("app_theme")); Assert.Equal(0, backend.Read("windows_theme")); Assert.False(tx.HasUndo);
    }

    // The second half of the 1.4.6 report: after light mode applied, "change to dark mode" was refused until Undo.
    [Fact]
    public void Light_then_dark_both_apply_and_leave_nothing_to_undo()
    {
        var os = ThemedPlatform(); var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        tx.Apply(tx.Prepare([Theme("light")]));
        Assert.True(tx.HasUndo);
        tx.Apply(tx.Prepare([Theme("dark")]));
        Assert.Equal(0, backend.Read("app_theme")); Assert.Equal(0, backend.Read("windows_theme"));
        Assert.False(tx.HasUndo);
    }

    [Fact]
    public void Light_then_pointer_size_undo_restores_both()
    {
        var os = ThemedPlatform(); var backend = new WindowsAiSettingsBackend(os); var tx = Transaction(backend);
        tx.Apply(tx.Prepare([Theme("light")]));
        tx.Apply(tx.Prepare([Parse("pointer_size", "3").Action!]));
        Assert.Equal(3, backend.Read("pointer_size")); Assert.Equal(1, backend.Read("app_theme"));
        Transaction(new WindowsAiSettingsBackend(os)).Undo();
        Assert.Equal(1, backend.Read("pointer_size")); Assert.Equal(0, backend.Read("app_theme"));
        Assert.Equal(0, backend.Read("windows_theme")); Assert.False(tx.HasUndo);
    }

    [Fact]
    public void Picture_wallpaper_with_the_same_stored_colour_is_a_change_and_undo_restores_the_picture()
    {
        var original = new AiWallpaperSnapshot(0x000000, 4, true, false,
            [new("monitor-1", @"D:\Pictures\one.jpg"), new("monitor-2", @"D:\Pictures\two.png")]);
        var os = new FakePlatform { Wallpaper = original };
        var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend);
        var decision = Parse("background_colour", "\"black\"");

        var changes = tx.Prepare([decision.Action!]);

        var change = Assert.Single(changes);
        Assert.Equal(0, change.Before);
        Assert.Equal(0, change.After);
        var preview = AiWindowsSettings.Preview([decision], changes);
        Assert.Equal("Solid-colour background: Picture → Black", Assert.Single(preview).Display);
        Assert.False(tx.HasUndo);
        tx.Apply(changes);
        Assert.False(os.Wallpaper.Enabled);
        Assert.Contains("wallpaper:apply", os.Calls);
        // The same colour again is now a solid-colour no-op.
        Assert.Empty(tx.Prepare([decision.Action!]));
        tx.Undo();
        Assert.False(tx.HasUndo);
        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(os.Wallpaper));
        Assert.True(os.Wallpaper.Enabled);
    }

    [Fact]
    public void Picture_wallpaper_with_another_stored_colour_previews_from_picture()
    {
        var os = new FakePlatform { Wallpaper = new(0x102030, 4, true, false, [new("monitor-1", @"D:\Pictures\one.jpg")]) };
        var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend);
        var decision = Parse("background_colour", "\"red\"");

        var changes = tx.Prepare([decision.Action!]);

        Assert.Equal(0xff0000, Assert.Single(changes).After);
        Assert.Equal("Solid-colour background: Picture → Red", Assert.Single(AiWindowsSettings.Preview([decision], changes)).Display);
    }

    [Fact]
    public void Solid_colour_already_active_stays_a_no_op()
    {
        var os = new FakePlatform { Wallpaper = new(0x102030, 4, true, false, [new("monitor-1", ""), new("monitor-2", "")]) };
        var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend);
        var decision = Parse("background_colour", "\"#102030\"");

        var changes = tx.Prepare([decision.Action!]);

        Assert.Empty(changes);
        Assert.Empty(AiWindowsSettings.Preview([decision], changes));
        tx.Apply(changes);
        Assert.Empty(os.Calls);
        Assert.False(tx.HasUndo);
    }

    [Fact]
    public void Failed_picture_to_solid_apply_restores_the_picture_and_leaves_no_journal()
    {
        var original = new AiWallpaperSnapshot(0x000000, 4, true, false, [new("monitor-1", @"D:\Pictures\one.jpg")]);
        var os = new FakePlatform { Wallpaper = original, FailWallpaperApply = true };
        var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend);
        var changes = tx.Prepare([Parse("background_colour", "\"black\"").Action!]);

        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));

        Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(os.Wallpaper));
        Assert.Contains("wallpaper:restore", os.Calls);
        Assert.False(tx.HasUndo);
    }

    [Fact]
    public void Stale_picture_state_refuses_the_same_colour_plan_without_writing()
    {
        var os = new FakePlatform { Wallpaper = new(0x000000, 4, true, false, [new("monitor-1", @"D:\Pictures\one.jpg")]) };
        var backend = new WindowsAiSettingsBackend(os);
        var tx = Transaction(backend);
        var changes = tx.Prepare([Parse("background_colour", "\"black\"").Action!]);
        os.Wallpaper = os.Wallpaper with { Monitors = [new("monitor-1", @"D:\Pictures\other.jpg")] };

        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));

        Assert.DoesNotContain("wallpaper:apply", os.Calls);
        Assert.False(tx.HasUndo);
    }

    private static AiSafeAction Theme(string value) => AiSafeActions.Validate("theme", value, null, Catalogue).Action!;
    private static FakePlatform ThemedPlatform()
    {
        var os = new FakePlatform { RefuseCursorReload = true };
        os.Registry[(WindowsAiSettingsBackend.Cursors, "CursorBaseSize")] = new(true, 4, 48);
        os.Registry[(WindowsAiSettingsBackend.Accessibility, "CursorSize")] = new(true, 4, 1);
        os.Registry[(WindowsAiSettingsBackend.Personalize, "AppsUseLightTheme")] = new(true, 4, 0);
        os.Registry[(WindowsAiSettingsBackend.Personalize, "SystemUsesLightTheme")] = new(true, 4, 0);
        return os;
    }

    [Fact]
    public void MalformedNativeSnapshotsAreRejectedBeforeAnyWrite()
    {
        var os = new FakePlatform(); var backend = new WindowsAiSettingsBackend(os);
        Assert.Throws<InvalidOperationException>(() => backend.Restore("pointer_precision", new(1, Mouse: [6, 10, 99])));
        Assert.Throws<InvalidOperationException>(() => backend.Restore("app_theme", new(1, Registry: [new(true, 1, Text: "evil")])));
        Assert.Throws<InvalidOperationException>(() => backend.Restore("taskbar_autohide", new(1, Native: 8)));
        Assert.Throws<InvalidOperationException>(() => backend.Restore("background_colour", new(0, Wallpaper: os.Wallpaper with { Monitors = [new("monitor", @"\\server\share\evil.jpg")] })));
        Assert.Empty(os.Calls);
    }

    internal sealed class FakePlatform : IWindowsAiSettingsPlatform
    {
        public readonly Dictionary<(string, string), AiRegistryValue> Registry = [];
        public readonly Dictionary<uint, int> Spi = new() { [0x70] = 10, [0x68] = 3, [0] = 500, [0x5e] = 0, [0x16] = 1, [0x0a] = 20, [0x1042] = 1 };
        public readonly List<string> Calls = [];
        public int? FailRegistryWrite;
        private int registryWrites;
        public int[] Mouse = [7, 13, 2]; public int Taskbar = 2, Blink = 530;
        public AiWallpaperSnapshot Wallpaper = new(0x102030, 4, true, false, [new("monitor-1", @"D:\Pictures\one.jpg"), new("monitor-2", @"D:\Pictures\two.png")]);
        public bool FailWallpaperApply;
        public int ReadSpi(uint action) => Spi[action];
        public void WriteSpi(uint action, uint parameter, nint value)
        {
            uint get = action switch { 0x71 => 0x70, 0x69 => 0x68, 0x20 => 0, 0x5d => 0x5e, 0x17 => 0x16, 0x0b => 0x0a, 0x1043 => 0x1042, _ => throw new InvalidOperationException() };
            Spi[get] = action is 0x71 or 0x1043 ? (int)value : (int)parameter; Calls.Add("spi:profile+broadcast");
        }
        public int[] ReadMouse() => Mouse.ToArray();
        public void WriteMouse(int[] tuple) { Mouse = tuple.ToArray(); Calls.Add("mouse:profile+broadcast"); }
        public AiRegistryValue ReadRegistry(string key, string name) => Registry.GetValueOrDefault((key, name)) ?? new();
        public void WriteRegistry(string key, string name, AiRegistryValue value)
        {
            if (++registryWrites == FailRegistryWrite) throw new InvalidOperationException("Injected registry write failure");
            if (value.Exists) Registry[(key, name)] = value; else Registry.Remove((key, name)); Calls.Add("registry");
        }
        public void Broadcast(string section) => Calls.Add("notify:" + section);
        public bool RefuseCursorReload;
        public void ReloadCursors()
        {
            Calls.Add("reload-cursors");
            if (RefuseCursorReload) throw new System.ComponentModel.Win32Exception(0);
        }
        public void RefreshExplorer() => Calls.Add("refresh-explorer");
        public int GetTaskbarState() => Taskbar;
        public void SetTaskbarState(int state) { Taskbar = state; Calls.Add("taskbar:state"); }
        public int GetBlink() => Blink;
        public void SetBlink(int milliseconds) { Blink = milliseconds; Calls.Add("blink"); }
        public AiWallpaperSnapshot GetWallpaper() => Wallpaper with { Monitors = Wallpaper.Monitors.ToArray() };
        public void SetSolidBackground(int colour)
        {
            if (FailWallpaperApply) throw new InvalidOperationException("Injected wallpaper failure");
            Wallpaper = Wallpaper with { Colour = colour, Enabled = false }; Calls.Add("wallpaper:apply");
        }
        public void RestoreWallpaper(AiWallpaperSnapshot state) { Wallpaper = state; Calls.Add("wallpaper:restore"); }
    }
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
