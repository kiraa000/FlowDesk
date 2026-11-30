using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

/// <summary>
/// 1.3.2 (c)/(f): Focus minimized Discord's window after it ignored WM_CLOSE; Discord then hid it to the tray and a
/// relaunch only showed it, so it stayed minimized and invisible. Undo our minimize on pause, end and allowance,
/// and let a workspace restore surface a tray app's hidden window.
/// </summary>
public class FocusTrayAppTests
{
    private readonly FakeWindowSystem _sys = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-29T10:00:00Z"));

    private FocusWatcher Start(FocusStrictness strictness = FocusStrictness.Normal, int minutes = 25)
    {
        var w = new FocusWatcher(_sys, _time);
        w.Start(new FocusSettings
        {
            DurationMinutes = minutes, Strictness = strictness,
            Blocked = [new FocusAppRule { Name = "Discord", ExeName = "discord" }, new FocusAppRule { Name = "Slack", ExeName = "slack" }],
        }, TimeSpan.FromHours(1)); // tests call Tick()
        return w;
    }

    /// <summary>Blocks the window, then lets 3 s pass so the retry path minimizes it.</summary>
    private void BlockUntilMinimized(FocusWatcher w)
    {
        w.Tick();
        _time.Advance(TimeSpan.FromSeconds(3));
        w.Tick();
    }

    [Fact]
    public void Stop_unminimizes_a_window_the_session_minimized_even_after_it_hid()
    {
        using var w = Start();
        var d = _sys.Add(@"C:\Users\u\AppData\Local\Discord\app-1.0.9270\Discord.exe", "Discord");
        BlockUntilMinimized(w);
        Assert.Contains(d.Handle, _sys.Minimized);
        _sys.HideWindow(d.Handle); // went to the tray: hidden, gone from the Alt-Tab list, handle still alive
        w.Tick();

        Assert.True(w.Stop());
        Assert.Equal([d.Handle], _sys.UnMinimized);
    }

    [Fact]
    public void Closed_minimized_window_is_pruned_and_never_unminimized()
    {
        using var w = Start();
        var d = _sys.Add(@"C:\d\Discord.exe", "Discord");
        BlockUntilMinimized(w);
        Assert.Contains(d.Handle, _sys.Minimized);
        _sys.CloseWindow(d.Handle);
        w.Tick(); // treats the closed handle as gone

        Assert.True(w.Stop());
        Assert.Empty(_sys.UnMinimized);
    }

    [Fact]
    public void Recycled_minimized_handle_is_not_unminimized_by_identity()
    {
        using var w = Start();
        var d = _sys.Add(@"C:\d\Discord.exe", "Discord");
        BlockUntilMinimized(w);
        _sys.CloseWindow(d.Handle);
        _sys.Windows.Add(d with { ProcessId = d.ProcessId + 100 }); // Windows reused the HWND for another process
        w.Tick();

        Assert.True(w.Stop());
        Assert.Empty(_sys.UnMinimized);
    }

    [Fact]
    public void Pause_unminimizes_and_session_end_does_too()
    {
        using var w = Start(minutes: 1);
        var d = _sys.Add(@"C:\d\Discord.exe", "Discord");
        BlockUntilMinimized(w);
        w.Pause();
        Assert.Equal([d.Handle], _sys.UnMinimized);

        w.Resume();
        _time.Advance(TimeSpan.FromSeconds(3));
        w.Tick(); // still listed 2 s after the last close: minimized again
        Assert.Equal(2, _sys.Minimized.Count(h => h == d.Handle));
        _time.Advance(TimeSpan.FromMinutes(2));
        w.Tick(); // time is up
        Assert.Null(w.State);
        Assert.Equal(2, _sys.UnMinimized.Count(h => h == d.Handle));
    }

    [Fact]
    public void Allow_five_minutes_unminimizes_only_that_app()
    {
        using var w = Start();
        var d = _sys.Add(@"C:\d\Discord.exe", "Discord");
        var s = _sys.Add(@"C:\s\slack.exe", "Slack");
        BlockUntilMinimized(w);
        Assert.Contains(s.Handle, _sys.Minimized);

        Assert.True(w.AllowTemporarily(d));
        Assert.Equal([d.Handle], _sys.UnMinimized);
        Assert.True(w.Stop());
        Assert.Equal([d.Handle, s.Handle], _sys.UnMinimized);
    }

    [Fact]
    public void Windows_the_user_minimized_are_left_alone()
    {
        using var w = Start();
        _sys.Add(@"C:\d\Discord.exe", "Discord", show: WindowShow.Minimized);
        BlockUntilMinimized(w);
        Assert.Empty(_sys.Minimized);
        Assert.True(w.Stop());
        Assert.Empty(_sys.UnMinimized);
    }

    [Fact]
    public async Task Restore_shows_the_hidden_window_of_an_already_running_tray_app()
    {
        const string exe = @"C:\Users\u\AppData\Local\Discord\app-1.0.9270\Discord.exe";
        var hidden = _sys.AddHidden(exe, "Discord");
        var launcher = new FakeLauncher(_sys); // the launch only signals the running instance: no new window
        var item = Build.App(exe, "Discord");
        var restorer = new WorkspaceRestorer(_sys, launcher, new SessionTracker(), launcher.Delay);

        var report = await restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast(maxPolls: 6));

        Assert.Equal(["discord"], _sys.ShowHiddenCalls);
        Assert.NotEqual(ItemOutcome.LaunchedNoWindow, report.Items.Single().Outcome);
        Assert.Contains(_sys.Placed, p => p.Handle == hidden.Handle);
    }

    [Fact]
    public async Task Restore_does_not_try_hidden_windows_when_the_app_opened_normally()
    {
        const string exe = @"C:\apps\tool.exe";
        var launcher = new FakeLauncher(_sys);
        var item = Build.App(exe, "Tool");
        launcher.Behaviour[item.Id] = (exe, "Tool", 1);
        var restorer = new WorkspaceRestorer(_sys, launcher, new SessionTracker(), launcher.Delay);

        await restorer.RestoreAsync(new Workspace { Items = [item] }, Build.Fast(maxPolls: 6));

        Assert.Empty(_sys.ShowHiddenCalls);
    }
}

public sealed class SquirrelLaunchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fd-squirrel-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private string Make(string relative)
    {
        string p = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "");
        return p;
    }

    [Fact]
    public void Versioned_exe_with_update_exe_uses_the_squirrel_launcher_even_after_an_update()
    {
        string update = Make(@"Discord\Update.exe");
        Make(@"Discord\app-1.0.9270\Discord.exe");
        string saved = Path.Combine(_root, @"Discord\app-1.0.9267\Discord.exe"); // removed by the update
        Assert.Equal(update, ShellLauncher.SquirrelUpdater(saved));
    }

    [Theory]
    [InlineData(@"Tool\app-1.2.3\Tool.exe", false)] // versioned folder but no Update.exe
    [InlineData(@"Tool\bin\Tool.exe", true)]        // Update.exe present but not a versioned folder
    [InlineData(@"Tool\app-latest\Tool.exe", true)] // "app-" without a version
    public void Other_layouts_are_not_squirrel(string relative, bool withUpdate)
    {
        if (withUpdate) Make(@"Tool\Update.exe");
        Assert.Null(ShellLauncher.SquirrelUpdater(Make(relative)));
    }

    [Fact]
    public void Empty_path_is_not_squirrel() => Assert.Null(ShellLauncher.SquirrelUpdater(null));
}
