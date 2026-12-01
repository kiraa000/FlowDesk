using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.Core.Tests;

public sealed class ShortcutDiagnosticTests
{
    [Fact]
    public async Task Roaming_log_uses_existing_opt_in_and_only_fixed_schema_fields()
    {
        string folder = Path.Combine(TestPaths.Root, "TASK-051", "diagnostics");
        try
        {
            using var log = new ShortcutDiagnosticLog(folder);
            var record = new RoamingDiagnostic(RoamingDecision.Place, 0, WindowShow.Minimized, WindowShow.Normal);
            log.RecordRoaming(record); await log.FlushAsync(); Assert.False(Directory.Exists(folder));
            log.SetEnabled(true); log.RecordRoaming(record); await log.FlushAsync();
            string path = Path.Combine(folder, "shortcuts.log"); string text = File.ReadAllText(path);
            Assert.Contains("roaming=Place desktop=0 before=Minimized requested=Normal", text);
            Assert.DoesNotContain("exe=", text); Assert.DoesNotContain("title=", text); Assert.DoesNotContain("handle=", text);
            log.SetEnabled(false); log.RecordRoaming(new(RoamingDecision.Idle, 1)); await log.FlushAsync();
            Assert.Equal(text, File.ReadAllText(path));
            // An enabled Idle tick is still not written: it would be one line per window every 250 ms.
            log.SetEnabled(true); log.RecordRoaming(new(RoamingDecision.Idle, 1)); await log.FlushAsync();
            Assert.Equal(text, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void MainWindowCanSnapCycleMoveAndMinimize()
    {
        var windows = new FakeWindowOps();
        long main = windows.AddWindow(new(100, 100, 600, 400));
        windows.OwnHandles.Add(main); windows.MainWindow = main; windows.Foreground = main;
        var desktops = new FakeVirtualDesktops();
        var actions = new WindowShortcutActions(windows, desktops, new RecordingDelay());
        var snap = HotkeyCatalog.All.First(b => HotkeyCatalog.TryGetSnapDirection(b, out var d) && d == WindowDirection.Left);
        for (int i = 0; i < 3; i++) actions.Execute(snap, default);
        Assert.Equal(new[] { 964, 642, 1285 }, windows.Moves.Select(r => r.Width));
        actions.Execute(HotkeyCatalog.Find("desktop-move-2")!, default);
        Assert.Single(desktops.Moves);
        long other = windows.AddWindow(new PixelRect(1000, 0, 600, 400));
        actions.Execute(HotkeyCatalog.Find("next-window")!, default);
        Assert.Equal(other, windows.Activated);
        Assert.Contains($"minimize:{main}", windows.Log);
    }

    [Theory]
    [InlineData("palette")]
    [InlineData("dialog")]
    [InlineData("tray")]
    [InlineData("overlay")]
    public void OtherOwnWindowsNeverFallBackToAnUnrelatedWindow(string kind)
    {
        var windows = new FakeWindowOps();
        windows.MainWindow = windows.AddWindow(new(0, 0, 600, 400));
        long helper = windows.AddWindow(new(10, 10, 100, 100), title: kind);
        windows.OwnHandles.UnionWith([windows.MainWindow, helper]); windows.Foreground = helper;
        var outcomes = new List<ShortcutOutcome>();
        var actions = new WindowShortcutActions(windows, null, new RecordingDelay()) { Diagnostic = outcomes.Add };
        actions.Execute(HotkeyCatalog.All.First(b => HotkeyCatalog.TryGetSnapDirection(b, out _)), default);
        Assert.Empty(windows.Moves);
        Assert.Contains(ShortcutOutcome.OwnWindow, outcomes);
    }

    [Theory]
    [InlineData(0, false, false, false, ShortcutOutcome.NoForeground)]
    [InlineData(1, true, false, false, ShortcutOutcome.ShellWindow)]
    [InlineData(1, false, true, false, ShortcutOutcome.OwnWindow)]
    [InlineData(1, false, true, true, ShortcutOutcome.None)]
    public void ForegroundSkipReasons(long h, bool shell, bool own, bool main, ShortcutOutcome expected) =>
        Assert.Equal(expected, ShortcutSkip.Foreground(h, shell, own, main));

    [Theory]
    [InlineData(true, true, false, false, ShortcutOutcome.SessionLocked)]
    [InlineData(false, true, false, false, ShortcutOutcome.GameMode)]
    [InlineData(false, false, false, false, ShortcutOutcome.Disabled)]
    [InlineData(false, false, true, true, ShortcutOutcome.Paused)]
    [InlineData(false, false, true, false, ShortcutOutcome.None)]
    public void HostSkipReasons(bool locked, bool game, bool enabled, bool paused, ShortcutOutcome expected) =>
        Assert.Equal(expected, ShortcutSkip.Host(locked, game, enabled, paused));

    [Fact]
    public async Task LogIsOptInCappedRotatedAndRedacted()
    {
        string folder = Path.Combine(TestPaths.Root, "task-041", Guid.NewGuid().ToString("N"));
        try
        {
            using var log = new ShortcutDiagnosticLog(folder, 512);
            log.Record(ShortcutOutcome.Failed);
            await log.FlushAsync();
            Assert.False(Directory.Exists(folder));
            log.SetEnabled(true);
            for (int i = 0; i < 20; i++)
            {
                log.Record(ShortcutOutcome.MoveFailed, 0x41, 1, "snap-left", @"C:\private\secret\chrome.exe", "title with private text\nnewline");
                await log.FlushAsync();
            }
            string file = Path.Combine(folder, "shortcuts.log");
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            foreach (string path in Directory.GetFiles(folder))
            {
                Assert.InRange(new FileInfo(path).Length, 1, 512);
                string text = File.ReadAllText(path);
                Assert.Contains("exe=chrome.exe", text);
                Assert.Contains("class=redacted", text);
                Assert.DoesNotContain("private", text);
                Assert.DoesNotContain("newline", text);
            }
            string before = File.ReadAllText(file);
            log.SetEnabled(false); log.Record(ShortcutOutcome.Failed); await log.FlushAsync();
            Assert.Equal(before, File.ReadAllText(file));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(0x41u, 0u, false, false)]
    [InlineData(0x41u, 4u, false, false)]
    [InlineData(0x41u, 4u, true, true)]
    [InlineData(0x41u, 1u, false, true)]
    [InlineData(0x7Cu, 0u, true, true)]
    [InlineData(0x12u, 1u, true, false)]
    public void OrdinaryTypingIsNotRecorded(uint key, uint modifiers, bool binding, bool expected) =>
        Assert.Equal(expected, ShortcutSkip.RecordKey(key, modifiers, binding));

    [Fact]
    public void FailedSnapAndPauseHaveExplicitOutcomes()
    {
        var windows = new FakeWindowOps();
        windows.Foreground = windows.AddWindow(new(100, 100, 600, 400));
        windows.MoveFailures.Add(windows.Foreground);
        var outcomes = new List<ShortcutOutcome>();
        var actions = new WindowShortcutActions(windows, null, new RecordingDelay()) { Diagnostic = outcomes.Add };
        var snap = HotkeyCatalog.All.First(b => HotkeyCatalog.TryGetSnapDirection(b, out _));
        actions.Execute(snap, default);
        Assert.Contains(ShortcutOutcome.MoveFailed, outcomes);
        actions.SetPaused(true); outcomes.Clear(); actions.Execute(snap, default);
        Assert.Equal([ShortcutOutcome.Paused], outcomes);
    }

    [Fact]
    public async Task LogFailureDoesNotEscapeAndQueueIsBounded()
    {
        string root = Path.Combine(TestPaths.Root, "task-041");
        Directory.CreateDirectory(root);
        string blocker = Path.Combine(root, Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "not a folder");
        try
        {
            using var log = new ShortcutDiagnosticLog(blocker);
            log.SetEnabled(true);
            Parallel.For(0, 10000, _ => log.Record(ShortcutOutcome.Failed));
            await log.FlushAsync();
            Assert.Equal("not a folder", File.ReadAllText(blocker));
        }
        finally { File.Delete(blocker); }
    }
}
