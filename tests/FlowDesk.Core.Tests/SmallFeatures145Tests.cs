using FlowDesk.Core.Calm;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Storage;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

public sealed class SmallFeatures145Tests
{
    [Fact]
    public void AlwaysOnTopTogglesTheActiveWindowAndReportsTheNewState()
    {
        var ops = new FakeWindowOps();
        var actions = new WindowShortcutActions(ops, null, new RecordingDelay());
        var states = new List<bool>();
        actions.TopmostChanged = states.Add;
        long active = ops.AddWindow(new PixelRect(100, 100, 800, 600));
        ops.Foreground = active;

        actions.Execute(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!, CancellationToken.None);
        actions.Execute(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!, CancellationToken.None);

        Assert.Equal(new[] { true, false }, states);
        Assert.Empty(ops.Topmost);
    }

    [Fact]
    public void AlwaysOnTopNeverTouchesShellOrFlowDeskWindowsAndRespectsPause()
    {
        var ops = new FakeWindowOps();
        var actions = new WindowShortcutActions(ops, null, new RecordingDelay());
        long shell = ops.AddWindow(new PixelRect(0, 0, 1920, 40), cls: "Shell_TrayWnd");
        ops.ShellHandles.Add(shell); ops.Foreground = shell;
        actions.Execute(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!, CancellationToken.None);
        long own = ops.AddWindow(new PixelRect(0, 0, 800, 600));
        ops.OwnHandles.Add(own); ops.Foreground = own;
        actions.Execute(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!, CancellationToken.None);
        long app = ops.AddWindow(new PixelRect(0, 0, 800, 600));
        ops.Foreground = app; actions.SetPaused(true);
        actions.Execute(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!, CancellationToken.None);
        Assert.DoesNotContain(ops.Log, line => line.StartsWith("topmost:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("workspace-open-1", 1)]
    [InlineData("workspace-open-9", 9)]
    [InlineData("workspace-open-0", 0)]
    [InlineData("workspace-open-10", 0)]
    [InlineData("workspace-open-x", 0)]
    [InlineData("desktop-switch-1", 0)]
    public void WorkspaceSlotsParseOnlyOneToNine(string id, int slot)
    {
        Assert.Equal(slot, HotkeyCatalog.WorkspaceSlot(id));
        Assert.Equal(slot > 0, HotkeyCatalog.IsAppCommand(id));
    }

    [Fact]
    public void AppCommandsAreTheSheetAndNineWorkspaceSlotsWithDistinctChords()
    {
        var app = HotkeyCatalog.All.Where(b => HotkeyCatalog.IsAppCommand(b.Id)).ToArray();
        Assert.Equal(10, app.Length);
        Assert.Contains(app, b => b.Id == HotkeyCatalog.ShortcutSheetId && b.Shortcut == "Alt+Shift+K");
        Assert.Equal(HotkeyCatalog.All.Count(b => !b.IsMouseWheel), HotkeyCatalog.All.Where(b => !b.IsMouseWheel).Select(KeyChord.From).Distinct().Count());
        // Off with window shortcuts, like the other window commands; the palette and game toggle stay separate.
        var policy = new ShortcutPolicy(null).ForModules(windowShortcuts: false, palette: true);
        Assert.All(app, b => Assert.False(policy.Enabled(b.Id)));
        Assert.All(app.Append(HotkeyCatalog.Find(HotkeyCatalog.AlwaysOnTopId)!), b => Assert.True(new ShortcutPolicy(null).ForModules(true, true).Enabled(b.Id)));
    }

    [Fact]
    public void ShortcutSheetMergesTwinBindingsListsOffRowsLastAndFilters()
    {
        var bindings = HotkeyCatalog.All;
        var rows = ShortcutSheet.Rows(bindings, id => id != "center" && !id.StartsWith("snap-up", StringComparison.Ordinal));
        var snapLeft = Assert.Single(rows, r => r.Title.StartsWith("Snap the active window left", StringComparison.Ordinal));
        Assert.Equal("Alt+A or Alt+Left", snapLeft.Shortcut);
        Assert.True(snapLeft.Enabled);
        var snapUp = Assert.Single(rows, r => r.Title.StartsWith("Snap the active window up", StringComparison.Ordinal));
        Assert.False(snapUp.Enabled); Assert.Equal("Alt+W or Alt+Up", snapUp.Shortcut);
        Assert.Equal("Command palette", rows[0].Group);
        int firstOff = rows.ToList().FindIndex(r => !r.Enabled);
        Assert.All(rows.Skip(firstOff), r => Assert.False(r.Enabled));
        Assert.Equal(rows.Count, rows.Select(r => r.Id).Distinct().Count());

        var filtered = ShortcutSheet.Rows(bindings, _ => true, "workspaces 3");
        Assert.Equal("Ctrl+Alt+3", Assert.Single(filtered).Shortcut);
        Assert.Empty(ShortcutSheet.Rows(bindings, _ => true, "no such shortcut"));
    }

    [Fact]
    public void ShortcutSheetUsesReboundKeys()
    {
        var bindings = ShortcutRebinding.Effective(new Dictionary<string, string> { [HotkeyCatalog.AlwaysOnTopId] = "Alt+Shift+P" });
        var row = Assert.Single(ShortcutSheet.Rows(bindings, _ => true, "on top"));
        Assert.Equal("Alt+Shift+P", row.Shortcut);
    }

    private static StartupEntry Entry(string id, bool? enabled, string command = "\"C:\\Apps\\a.exe\" --min") =>
        new(id, id, command, new RegistryAddress(StartupCatalog.Approved + "Run", id), enabled);

    [Fact]
    public void DelayedStartupOpensOnlyRememberedEntriesThatAreStillOffInWindows()
    {
        var current = new[]
        {
            Entry("startup-run:Off", false), Entry("startup-run:BackOn", true), Entry("startup-run:Custom", null),
            Entry("startup-run:NotDelayed", false), Entry("startup-run:FlowDesk", false), Entry("startup-run:Empty", false, " "),
            Entry("startup-folder:Tool.lnk", false, @"C:\Startup\Tool.lnk"),
        };
        string[] ids = ["startup-run:Off", "startup-run:BackOn", "startup-run:Custom", "startup-run:Gone", "startup-run:FlowDesk",
            "startup-run:Empty", "startup-folder:Tool.lnk"];
        Assert.Equal(new[] { "startup-run:Off", "startup-folder:Tool.lnk" }, StartupDelay.Due(ids, current).Select(e => e.Id));
        Assert.Equal(new[] { "startup-run:BackOn", "startup-run:Custom", "startup-run:Gone" }, StartupDelay.Stale(ids, current));
        Assert.True(StartupDelay.IsShellFile(current[^1])); Assert.False(StartupDelay.IsShellFile(current[0]));
        Assert.False(StartupDelay.CanDelay(Entry("startup-run:FlowDesk", true)));
        Assert.False(StartupDelay.CanDelay(Entry("startup-run:Custom", null)));
        Assert.True(StartupDelay.CanDelay(Entry("startup-run:Off", true)));
        Assert.Equal(TimeSpan.FromMinutes(1), StartupDelay.Delay);
    }

    [Fact]
    public void FocusBreakSettingRoundTripsAndDefaultsOff()
    {
        Assert.False(new FlowDesk.Core.Model.FocusSettings().BreakAfterSession);
        Assert.Equal(TimeSpan.FromMinutes(5), FlowDesk.Core.Model.FocusSettings.BreakLength);
        var json = System.Text.Json.JsonSerializer.Serialize(new FlowDesk.Core.Model.FocusSettings { BreakAfterSession = true }, JsonStore.Options);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<FlowDesk.Core.Model.FocusSettings>(json, JsonStore.Options)!.BreakAfterSession);
        // An older file without the field keeps breaks off.
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<FlowDesk.Core.Model.FocusSettings>("{\"DurationMinutes\":25}", JsonStore.Options)!.BreakAfterSession);
    }
}
