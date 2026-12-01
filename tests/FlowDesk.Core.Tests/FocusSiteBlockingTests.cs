using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;
using Microsoft.Extensions.Time.Testing;

namespace FlowDesk.Core.Tests;

public sealed class FocusSiteBlockingTests
{
    private readonly FakeWindowSystem windows = new();
    private readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-11-10T10:00:00Z"));
    private readonly FakeForeground foreground = new();
    private readonly FakeTabReader tabs = new();
    private readonly FakeInput input = new();

    private FocusWatcher Start(FocusStrictness strictness, params string[] sites)
    {
        var watcher = new FocusWatcher(windows, time, foreground: foreground, tabs: tabs, input: input);
        watcher.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = strictness, BlockedSites = [.. sites],
        }, TimeSpan.FromHours(1));
        // Start schedules an immediate timer tick; let it run before the test sets up its foreground
        // window so the 1-second site throttle starts from a known point.
        time.Advance(TimeSpan.FromSeconds(2));
        return watcher;
    }

    private WindowInfo Browser(string exe = @"C:\b\chrome.exe")
    {
        var window = windows.Add(exe, "YouTube - Google Chrome");
        foreground.Window = window;
        return window;
    }

    [Fact]
    public void Normal_mode_closes_a_blocked_tab_once_and_offers_an_allowance()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://www.youtube.com/watch?v=1";
        var events = new List<SiteBlockedEvent>();
        watcher.SiteBlocked += (_, e) => events.Add(e);

        watcher.Tick();

        Assert.Equal(2, tabs.Reads);
        Assert.Equal(1, input.CtrlWCount);
        var raised = Assert.Single(events);
        Assert.Equal("youtube.com", raised.Domain);
        Assert.True(raised.CanAllowTemporarily);
    }

    [Fact]
    public void Strict_mode_closes_without_an_allowance_offer()
    {
        using var watcher = Start(FocusStrictness.Strict, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        var events = new List<SiteBlockedEvent>();
        watcher.SiteBlocked += (_, e) => events.Add(e);

        watcher.Tick();

        Assert.Equal(1, input.CtrlWCount);
        Assert.False(Assert.Single(events).CanAllowTemporarily);
        Assert.False(watcher.AllowSiteTemporarily("youtube.com"));
    }

    [Fact]
    public void Same_url_is_not_closed_twice_within_one_second()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/watch";

        watcher.Tick();
        watcher.Tick();
        Assert.Equal(1, input.CtrlWCount);

        time.Advance(TimeSpan.FromSeconds(1.1));
        watcher.Tick();
        Assert.Equal(2, input.CtrlWCount);
    }

    [Fact]
    public void Editing_the_address_bar_does_not_close_the_tab_or_count_an_attempt()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        tabs.Editing = true;
        FocusSessionSummary? summary = null;
        watcher.SessionCompleted += (_, e) => summary = e;

        watcher.Tick();
        Assert.Equal(0, input.CtrlWCount);
        Assert.Equal(1, tabs.Reads);

        watcher.Stop(force: true);
        Assert.NotNull(summary);
        Assert.Equal(0, summary!.BlockedAttempts);

        // After navigation the next check closes normally.
        using var second = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        tabs.Editing = false;
        second.Tick();
        Assert.Equal(1, input.CtrlWCount);
    }

    [Fact]
    public void Held_modifiers_skip_the_send_without_debounce_or_an_attempt()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        input.CanSend = false;
        FocusSessionSummary? summary = null;
        watcher.SessionCompleted += (_, e) => summary = e;

        watcher.Tick();
        Assert.Equal(0, input.CtrlWCount);

        time.Advance(TimeSpan.FromSeconds(1.1));
        input.CanSend = true;
        watcher.Tick();
        Assert.Equal(1, input.CtrlWCount);

        watcher.Stop(force: true);
        Assert.NotNull(summary);
        Assert.Equal(1, summary!.BlockedAttempts);
    }

    [Fact]
    public void Allowance_is_per_domain_and_expires_after_five_minutes()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com", "reddit.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        watcher.Tick();
        Assert.True(watcher.AllowSiteTemporarily("youtube.com"));

        time.Advance(TimeSpan.FromSeconds(2));
        watcher.Tick();
        Assert.Equal(1, input.CtrlWCount);

        time.Advance(TimeSpan.FromSeconds(1.1));
        tabs.Url = "https://reddit.com/";
        watcher.Tick();
        Assert.Equal(2, input.CtrlWCount);

        time.Advance(TimeSpan.FromMinutes(5));
        tabs.Url = "https://youtube.com/";
        watcher.Tick();
        Assert.Equal(3, input.CtrlWCount);
    }

    [Theory]
    [InlineData(false, "https://youtube.com/", 0)] // not the foreground app: never read
    [InlineData(true, null, 1)]                    // URL unreadable
    [InlineData(true, "https://example.com/", 1)]  // not blocked
    public void Nothing_happens_without_a_foreground_browser_and_a_matching_url(bool browser, string? url, int reads)
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        if (browser) Browser(); else foreground.Window = windows.Add(@"C:\x\notepad.exe", "Notes");
        tabs.Url = url;

        watcher.Tick();

        Assert.Equal(0, input.CtrlWCount);
        Assert.Equal(reads, tabs.Reads);
    }

    [Fact]
    public void Paused_or_stopped_sessions_do_not_read_urls()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        watcher.Pause();
        watcher.Tick();
        Assert.Equal(0, tabs.Reads);

        watcher.Resume();
        watcher.Stop(force: true);
        time.Advance(TimeSpan.FromSeconds(2));
        watcher.Tick();
        Assert.Equal(0, tabs.Reads);
    }

    [Fact]
    public void Recheck_skips_ctrl_w_when_the_second_url_read_fails()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Urls.Enqueue(new BrowserTab("https://youtube.com/", false));
        tabs.Urls.Enqueue(default);

        watcher.Tick();

        Assert.Equal(0, input.CtrlWCount);
        Assert.Equal(2, tabs.Reads);
    }

    [Fact]
    public void Recheck_skips_ctrl_w_when_the_foreground_window_changed()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Urls.Enqueue(new BrowserTab("https://youtube.com/", false));
        tabs.Urls.Enqueue(new BrowserTab("https://youtube.com/", false));
        tabs.BeforeSecondRead = () => foreground.Window = windows.Add(@"C:\x\notepad.exe", "Notes");

        watcher.Tick();

        Assert.Equal(0, input.CtrlWCount);
    }

    [Fact]
    public void Only_known_browser_processes_are_inspected()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser(@"C:\x\notepad.exe");
        tabs.Url = "https://youtube.com/";

        watcher.Tick();

        Assert.Equal(0, tabs.Reads);
        Assert.Equal(0, input.CtrlWCount);
    }

    [Fact]
    public void Diagnostics_report_the_stage_and_never_a_domain()
    {
        var stages = new List<string>();
        using var watcher = new FocusWatcher(windows, time, foreground: foreground, tabs: tabs, input: input,
            siteDiagnostic: stages.Add);
        watcher.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = FocusStrictness.Normal, BlockedSites = ["youtube.com"],
        }, TimeSpan.FromHours(1));
        time.Advance(TimeSpan.FromSeconds(2));

        foreground.Window = windows.Add(@"C:\x\notepad.exe", "Notes");
        watcher.Tick();
        Assert.Contains(stages, stage => stage.StartsWith("stage=not-browser", StringComparison.Ordinal));

        Browser();
        tabs.Url = "https://example.com/";
        time.Advance(TimeSpan.FromSeconds(1.1));
        watcher.Tick();
        Assert.Contains(stages, stage => stage.StartsWith("stage=no-match", StringComparison.Ordinal));

        tabs.Url = "https://youtube.com/";
        time.Advance(TimeSpan.FromSeconds(1.1));
        watcher.Tick();
        Assert.Contains(stages, stage => stage.StartsWith("stage=sent", StringComparison.Ordinal));
        Assert.DoesNotContain(stages, stage => stage.Contains("youtube", StringComparison.OrdinalIgnoreCase) ||
            stage.Contains("example", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Diagnostics_distinguish_timeout_and_read_errors()
    {
        var stages = new List<string>();
        using var watcher = new FocusWatcher(windows, time, foreground: foreground, tabs: tabs, input: input,
            siteDiagnostic: stages.Add);
        watcher.Start(new FocusSettings
        {
            DurationMinutes = 25, Strictness = FocusStrictness.Normal, BlockedSites = ["youtube.com"],
        }, TimeSpan.FromHours(1));
        time.Advance(TimeSpan.FromSeconds(2));
        Browser();

        tabs.Status = BrowserReadStatus.Timeout;
        watcher.Tick();
        Assert.Contains(stages, stage => stage.StartsWith("stage=read-timeout", StringComparison.Ordinal));

        time.Advance(TimeSpan.FromSeconds(1.1));
        tabs.Status = BrowserReadStatus.Error;
        tabs.ErrorType = "InvalidOperationException";
        watcher.Tick();
        Assert.Contains(stages, stage => stage.StartsWith("stage=read-error InvalidOperationException", StringComparison.Ordinal));
        Assert.Equal(0, input.CtrlWCount);
    }

    [Fact]
    public void Session_completion_reports_focused_minutes_and_blocked_attempts()
    {
        using var watcher = Start(FocusStrictness.Normal, "youtube.com");
        Browser();
        tabs.Url = "https://youtube.com/";
        watcher.Tick();
        input.CtrlWCount = 0;
        time.Advance(TimeSpan.FromMinutes(10));
        FocusSessionSummary? summary = null;
        watcher.SessionCompleted += (_, e) => summary = e;

        watcher.Stop(force: true);

        Assert.NotNull(summary);
        Assert.Equal(25, summary!.PlannedMinutes);
        Assert.Equal(10, summary.FocusedMinutes);
        Assert.False(summary.EndedOnTime);
        Assert.Equal(1, summary.BlockedAttempts);
    }

    [Fact]
    public void Timer_end_is_recorded_as_on_time()
    {
        using var watcher = Start(FocusStrictness.Normal);
        time.Advance(TimeSpan.FromMinutes(25));
        FocusSessionSummary? summary = null;
        watcher.SessionCompleted += (_, e) => summary = e;

        watcher.Tick();

        Assert.NotNull(summary);
        Assert.True(summary!.EndedOnTime);
        Assert.Equal(25, summary.FocusedMinutes);
    }

    private sealed class FakeForeground : IFocusForeground
    {
        public WindowInfo? Window { get; set; }
        public WindowInfo? GetForegroundWindow() => Window;
    }

    private sealed class FakeTabReader : IBrowserTabReader
    {
        public Queue<BrowserTab> Urls { get; } = new();
        public string? Url { get; set; }
        public bool Editing { get; set; }
        public BrowserReadStatus Status { get; set; }
        public string? ErrorType { get; set; }
        public int Reads { get; private set; }
        public Action? BeforeSecondRead { get; set; }

        public BrowserTab ReadActiveTab(long windowHandle)
        {
            Reads++;
            if (Reads == 2) BeforeSecondRead?.Invoke();
            return Urls.Count > 0 ? Urls.Dequeue() : new(Url, Editing, Status, ErrorType);
        }
    }

    private sealed class FakeInput : IFocusInput
    {
        public bool CanSend { get; set; } = true;
        public int CtrlWCount { get; set; }
        public bool CanSendCloseTab() => CanSend;
        public void SendCtrlW() => CtrlWCount++;
    }
}
