using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Focus;

public enum BlockAction { Closed, Minimized }

/// <summary>Raised when a blocked app showed a window. The UI shows a status line / "Allow 5 min" from this.</summary>
public sealed record AppBlockedEvent(WindowInfo Window, FocusAppRule? Rule, string AppName, BlockAction Action, bool CanAllowTemporarily);

public sealed record FocusSessionState(DateTimeOffset StartedAt, DateTimeOffset EndsAt, FocusStrictness Strictness, bool Paused);

/// <summary>
/// Enforces a focus session by polling the open app windows. Windows are closed politely
/// (WM_CLOSE, so apps can save); a window that ignores it is minimized and closed again on the
/// next check. FlowDesk never kills processes. System shell windows and FlowDesk itself are exempt.
/// Thread-safe: the timer runs on the thread pool; events are raised there too (marshal to the UI thread).
/// </summary>
public sealed class FocusWatcher : IDisposable
{
    public static readonly TimeSpan TemporaryAllowance = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> SystemExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "applicationframehost", "searchhost", "searchapp", "startmenuexperiencehost",
        "shellexperiencehost", "textinputhost", "lockapp", "taskmgr", "systemsettings", "securityhealthsystray",
        "sihost", "ctfmon", "dwm", "winlogon", "consent", "credentialuibroker", "msedgewebview2", "openwith",
        "pickerhost", "smartscreen", "useroobebroker", "werfault",
    };

    /// <summary>Browser processes whose address bar is read while a session runs.</summary>
    private static readonly HashSet<string> BrowserExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "vivaldi", "opera", "firefox",
    };

    private readonly IWindowSystem _windows;
    private readonly TimeProvider _time;
    private readonly Action<Exception>? _onError;
    private readonly IFocusForeground? _foreground;
    private readonly IBrowserTabReader? _tabs;
    private readonly IFocusInput? _input;
    private readonly Action<string>? _siteDiagnostic;
    private readonly object _gate = new();
    private readonly object _siteGate = new();
    private readonly Dictionary<long, DateTimeOffset> _handled = new();   // window -> when we acted on it
    private readonly Dictionary<string, DateTimeOffset> _allowedUntil = new(); // app key -> temporary allowance end
    private readonly Dictionary<string, DateTimeOffset> _allowedSitesUntil = new(); // domain -> temporary allowance end
    private readonly Dictionary<string, DateTimeOffset> _recentlyClosed = new(); // URL -> last Ctrl+W (1 s debounce)
    // Windows this session minimized (handle -> identity). Tray apps (Discord) hide a minimized window and later only
    // "show" it, which leaves it minimized and invisible, so the app seems not to open. Undo on pause/end/allowance.
    private readonly Dictionary<long, (int ProcessId, string AppKey)> _minimizedByUs = new();
    private ITimer? _timer;
    private FocusSettings? _settings;
    private FocusSessionState? _state;
    private TimeSpan _remainingWhenPaused;
    private TimeSpan _pausedTotal;
    private DateTimeOffset? _pausedAt;
    private DateTimeOffset _lastSiteCheck = DateTimeOffset.MinValue;
    private volatile bool _siteCheckNeeded;
    private int _siteCheckQueued;
    private int _blockedAttempts;
    private bool _errorReported; // one diagnostic per failure streak, not every poll

    public FocusWatcher(IWindowSystem windows, TimeProvider? time = null, Action<Exception>? onError = null,
        IFocusForeground? foreground = null, IBrowserTabReader? tabs = null, IFocusInput? input = null,
        Action<string>? siteDiagnostic = null)
    {
        _windows = windows;
        _time = time ?? TimeProvider.System;
        _onError = onError;
        _foreground = foreground;
        _tabs = tabs;
        _input = input;
        _siteDiagnostic = siteDiagnostic;
    }

    public event EventHandler<AppBlockedEvent>? AppBlocked;
    /// <summary>Raised when a blocked website tab was closed; the UI offers the allowance in Normal mode.</summary>
    public event EventHandler<SiteBlockedEvent>? SiteBlocked;
    /// <summary>Raised once when the session's time is up (watcher stops itself first).</summary>
    public event EventHandler? SessionEnded;
    /// <summary>Raised when a session ends, on time or early, with its actual focused time and block count.</summary>
    public event EventHandler<FocusSessionSummary>? SessionCompleted;

    public FocusSessionState? State { get { lock (_gate) return _state; } }

    /// <summary>Active Focus rules take priority over workspace roaming, except for an app the user allowed temporarily.</summary>
    public bool BlocksRoaming(WindowInfo window)
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_state is not { Paused: false } || _state.EndsAt <= now || _settings is null) return false;
            // "Allow 5 minutes" means this app may stay open; it must not keep its window from following desktops.
            if (_allowedUntil.TryGetValue(window.AppKey, out var allowedUntil) && allowedUntil > now) return false;
            return IsBlocked(window, _settings, out _);
        }
    }

    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
            {
                if (_state is null) return TimeSpan.Zero;
                if (_state.Paused) return _remainingWhenPaused;
                var r = _state.EndsAt - _time.GetUtcNow();
                return r > TimeSpan.Zero ? r : TimeSpan.Zero;
            }
        }
    }

    public void Start(FocusSettings settings, TimeSpan? pollInterval = null)
    {
        lock (_gate)
        {
            _settings = Copy(settings);
            var now = _time.GetUtcNow();
            _state = new FocusSessionState(now, now + TimeSpan.FromMinutes(settings.DurationMinutes), settings.Strictness, false);
            _handled.Clear();
            _allowedUntil.Clear();
            _allowedSitesUntil.Clear();
            _recentlyClosed.Clear();
            _pausedTotal = TimeSpan.Zero;
            _pausedAt = null;
            _blockedAttempts = 0;
            _lastSiteCheck = DateTimeOffset.MinValue;
            _siteCheckNeeded = false;
            _timer?.Dispose();
            var every = pollInterval ?? TimeSpan.FromMilliseconds(750);
            _timer = _time.CreateTimer(_ => TimerTick(), null, TimeSpan.Zero, every);
        }
    }

    // An interop failure must never escape the timer's thread-pool callback: that would terminate the app
    // mid-session. Keep the session alive and report the first failure of a streak through the app log hook.
    private void TimerTick()
    {
        try
        {
            Tick();
            _errorReported = false;
        }
        catch (Exception ex)
        {
            if (_errorReported) return;
            _errorReported = true;
            try { _onError?.Invoke(ex); }
            catch (Exception) { /* diagnostics must never break the timer */ }
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state is null || _state.Paused || _settings!.Strictness == FocusStrictness.Strict) return; // Strict can't be paused
            var now = _time.GetUtcNow();
            _remainingWhenPaused = _state.EndsAt - now;
            _pausedAt = now;
            _state = _state with { Paused = true };
            UnMinimizeLocked(null);
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state is not { Paused: true }) return;
            var now = _time.GetUtcNow();
            if (_pausedAt is { } pausedAt) _pausedTotal += now - pausedAt;
            _pausedAt = null;
            _state = _state with { Paused = false, EndsAt = now + _remainingWhenPaused };
        }
    }

    /// <summary>Extend a live session without weakening its rules (including Strict and paused sessions).</summary>
    public bool AddFiveMinutes()
    {
        lock (_gate)
        {
            if (_state is null || (!_state.Paused && _state.EndsAt <= _time.GetUtcNow())) return false;
            _state = _state with { EndsAt = _state.EndsAt + TimeSpan.FromMinutes(5) };
            if (_state.Paused) _remainingWhenPaused += TimeSpan.FromMinutes(5);
            return true;
        }
    }

    /// <summary>Ends the session early. Returns false in Strict mode unless <paramref name="force"/> (the UI asks twice).</summary>
    public bool Stop(bool force = false)
    {
        FocusSessionSummary? completed;
        lock (_gate)
        {
            if (_state is null) return true;
            if (_settings!.Strictness == FocusStrictness.Strict && !force) return false;
            completed = StopLocked(onTime: false, record: true);
        }
        if (completed is not null) SessionCompleted?.Invoke(this, completed);
        return true;
    }

    /// <summary>"Allow 5 min" (Normal mode only). Returns false when not allowed.</summary>
    public bool AllowTemporarily(WindowInfo window)
    {
        lock (_gate)
        {
            if (_state is null || _settings!.Strictness != FocusStrictness.Normal) return false;
            _allowedUntil[window.AppKey] = _time.GetUtcNow() + TemporaryAllowance;
            UnMinimizeLocked(window.AppKey);
            return true;
        }
    }

    /// <summary>Runs one check now (also called by the timer). Public so tests and a foreground hook can trigger it.</summary>
    public void Tick()
    {
        List<AppBlockedEvent> raised = [];
        FocusSessionSummary? completed = null;
        SiteBlockedEvent? site = null;
        bool ended = false;
        lock (_gate)
        {
            if (_state is null || _settings is null) return;
            var now = _time.GetUtcNow();
            if (!_state.Paused && now >= _state.EndsAt)
            {
                completed = StopLocked(onTime: true, record: true);
                ended = true;
            }
            else if (!_state.Paused)
            {
                var open = _windows.GetAppWindows();
                var openHandles = open.Select(w => w.Handle).ToHashSet();
                foreach (var h in _handled.Keys.Where(h => !openHandles.Contains(h)).ToList()) _handled.Remove(h);
                // A closed handle must never be un-minimized later if Windows reuses it. Hidden tray
                // windows are still alive, so they stay and are restored on pause/end/allowance.
                foreach (var h in _minimizedByUs.Keys.Where(h => !_windows.IsAlive(h)).ToList()) _minimizedByUs.Remove(h);
                foreach (var appKey in _allowedUntil.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
                {
                    _allowedUntil.Remove(appKey);
                    // The allowance hid these windows from Act(); forget them so the next check is a fresh
                    // block that closes and warns again instead of silently minimizing a handled window.
                    foreach (var h in _handled.Keys.Where(h => open.Any(w => w.Handle == h && w.AppKey == appKey)).ToList())
                        _handled.Remove(h);
                }

                foreach (var w in open)
                {
                    if (!IsBlocked(w, _settings, out var rule)) continue;
                    if (_allowedUntil.ContainsKey(w.AppKey)) continue;
                    var e = Act(w, rule, now);
                    if (e is not null) raised.Add(e);
                }
            }
        }
        if (!ended) site = CheckSites();
        foreach (var e in raised) AppBlocked?.Invoke(this, e);
        if (site is not null) SiteBlocked?.Invoke(this, site);
        if (completed is not null)
        {
            SessionCompleted?.Invoke(this, completed);
            if (ended) SessionEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Lets the WinEvent hook wake the site check without doing UI Automation on the hook thread.</summary>
    public void NotifySiteCheckNeeded()
    {
        _siteCheckNeeded = true;
        if (Interlocked.Exchange(ref _siteCheckQueued, 1) != 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                // CheckSites keeps its own 1 s throttle, so a burst of title changes makes one read.
                if (CheckSites() is { } blocked) SiteBlocked?.Invoke(this, blocked);
            }
            catch (Exception) { /* a background check must never escape as an unobserved task */ }
            finally { Volatile.Write(ref _siteCheckQueued, 0); }
        });
    }

    /// <summary>"Allow 5 min" for one blocked website (Normal mode only).</summary>
    public bool AllowSiteTemporarily(string domain)
    {
        var normalized = FocusSites.Normalize(domain);
        if (normalized is null) return false;
        lock (_gate)
        {
            if (_state is null || _state.Paused || _state.EndsAt <= _time.GetUtcNow() ||
                _settings!.Strictness != FocusStrictness.Normal ||
                !_settings.BlockedSites.Contains(normalized, StringComparer.Ordinal)) return false;
            _allowedSitesUntil[normalized] = _time.GetUtcNow() + TemporaryAllowance;
            return true;
        }
    }

    // Runs on the watcher timer or a WinEvent wake task. UI Automation reads are throttled to one per
    // second and only ever target the foreground window; a background browser is never touched.
    private SiteBlockedEvent? CheckSites()
    {
        lock (_siteGate) return CheckSitesCore();
    }

    private SiteBlockedEvent? CheckSitesCore()
    {
        FocusSettings settings;
        bool throttled = false;
        lock (_gate)
        {
            if (_state is null || _state.Paused || _settings is null) return null;
            var now = _time.GetUtcNow();
            if (now >= _state.EndsAt) return null;
            if (_settings.BlockedSites.Count == 0 || _foreground is null || _tabs is null || _input is null) return null;
            bool requested = _siteCheckNeeded;
            _siteCheckNeeded = false;
            if (now - _lastSiteCheck < TimeSpan.FromSeconds(1))
            {
                if (requested) _siteCheckNeeded = true;
                throttled = true;
                settings = _settings;
            }
            else
            {
                _lastSiteCheck = now;
                settings = _settings;
            }
        }
        if (throttled) { Diagnose("throttled"); return null; }

        var foreground = _foreground!.GetForegroundWindow();
        if (foreground is null || !IsBrowser(foreground))
        {
            Diagnose("not-browser");
            return null;
        }
        var (tab, ms) = ReadTab(foreground.Handle);
        if (ReadFailed(tab, ms)) return null;
        // The omnibox value is what the user is typing, not the page being viewed: never close that tab.
        if (tab.Editing) { Diagnose("editing", ms); return null; }
        var host = FocusSites.HostFromUrl(tab.Url);
        if (host is null) { Diagnose(tab.Url is null ? "read-null" : "no-host", ms); return null; }
        string? domain = settings.BlockedSites.FirstOrDefault(d => FocusSites.Matches(host, d));
        if (domain is null) { Diagnose("no-match", ms); return null; }
        string? early = null;
        lock (_gate)
        {
            if (SiteAllowedLocked(domain)) early = "allowed";
            else if (SiteDebouncedLocked(tab.Url!)) early = "debounced";
        }
        if (early is not null) { Diagnose(early, ms); return null; }

        // The URL and the window can change while the first read was in flight. Read both again and only
        // press Ctrl+W when the same window is still foreground and its address is still blocked.
        var again = _foreground.GetForegroundWindow();
        if (again is null || again.Handle != foreground.Handle || !IsBrowser(again))
        {
            Diagnose("not-browser", ms);
            return null;
        }
        var (currentTab, currentMs) = ReadTab(foreground.Handle);
        if (ReadFailed(currentTab, currentMs)) return null;
        if (currentTab.Editing) { Diagnose("editing", currentMs); return null; }
        var currentHost = FocusSites.HostFromUrl(currentTab.Url);
        if (currentHost is null) { Diagnose(currentTab.Url is null ? "read-null" : "no-host", currentMs); return null; }
        string? currentDomain = settings.BlockedSites.FirstOrDefault(d => FocusSites.Matches(currentHost, d));
        if (currentDomain is null) { Diagnose("no-match", currentMs); return null; }
        var beforeSend = _foreground.GetForegroundWindow();
        if (beforeSend is null || beforeSend.Handle != foreground.Handle) { Diagnose("not-browser", ms); return null; }
        // Shift+Ctrl+W closes the whole window; Alt/Win would become a different shortcut. Retry next tick.
        if (!_input!.CanSendCloseTab()) { Diagnose("modifiers", ms); return null; }

        FocusStrictness strictness;
        string? lastEarly = null;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_state is null || _state.Paused || _state.EndsAt <= now) return null;
            if (SiteAllowedLocked(currentDomain)) lastEarly = "allowed";
            else if (SiteDebouncedLocked(currentTab.Url!)) lastEarly = "debounced";
            else
            {
                _recentlyClosed[currentTab.Url!] = now;
                foreach (var key in _recentlyClosed.Where(kv => now - kv.Value >= TimeSpan.FromSeconds(1)).Select(kv => kv.Key).ToList())
                    _recentlyClosed.Remove(key);
                _blockedAttempts++;
            }
            strictness = _state.Strictness;
        }
        if (lastEarly is not null) { Diagnose(lastEarly, currentMs); return null; }
        _input.SendCtrlW();
        Diagnose("sent", currentMs);
        return new SiteBlockedEvent(currentDomain, strictness == FocusStrictness.Normal);
    }

    private (BrowserTab Tab, long Milliseconds) ReadTab(long handle)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        BrowserTab tab = _tabs!.ReadActiveTab(handle);
        long ms = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return (tab, ms);
    }

    private bool ReadFailed(BrowserTab tab, long ms)
    {
        if (tab.Status == BrowserReadStatus.Timeout) { Diagnose("read-timeout", ms); return true; }
        if (tab.Status == BrowserReadStatus.Error) { Diagnose("read-error " + (tab.ErrorType ?? "Exception"), ms); return true; }
        return false;
    }

    private bool SiteAllowedLocked(string domain) =>
        _allowedSitesUntil.TryGetValue(domain, out var until) && until > _time.GetUtcNow();

    private bool SiteDebouncedLocked(string url) =>
        _recentlyClosed.TryGetValue(url, out var closedAt) &&
        _time.GetUtcNow() - closedAt < TimeSpan.FromSeconds(1);

    // Diagnostics contain a stage and a duration only: never a URL, host, domain or window title.
    private void Diagnose(string stage, long milliseconds = 0)
    {
        if (_siteDiagnostic is null) return;
        try { _siteDiagnostic($"stage={stage} ms={milliseconds}"); }
        catch (Exception) { /* diagnostics must never break a focus session */ }
    }

    private static bool IsBrowser(WindowInfo window) => BrowserExes.Contains(AppKeys.ExeName(window.ExePath));

    private AppBlockedEvent? Act(WindowInfo w, FocusAppRule? rule, DateTimeOffset now)
    {
        string name = rule?.Name is { Length: > 0 } n ? n : (w.ExeName.Length > 0 ? w.ExeName : w.Title);
        var strict = _settings!.Strictness;
        bool seen = _handled.TryGetValue(w.Handle, out var at);

        if (!seen)
        {
            _windows.Close(w.Handle);
            _handled[w.Handle] = now;
            _blockedAttempts++;
            return new AppBlockedEvent(w, rule, name, BlockAction.Closed, strict == FocusStrictness.Normal);
        }
        // Still open 2 s after WM_CLOSE (e.g. a "save changes?" prompt or an app that ignores it): tuck it away, retry.
        if (now - at >= TimeSpan.FromSeconds(2))
        {
            if (w.Show != WindowShow.Minimized)
            {
                _windows.Minimize(w.Handle);
                _minimizedByUs[w.Handle] = (w.ProcessId, w.AppKey);
            }
            _windows.Close(w.Handle);
            _handled[w.Handle] = now;
        }
        return null;
    }

    /// <summary>Pure rule check, exposed for tests and for the UI's "would this be blocked?" hints.</summary>
    public bool IsBlocked(WindowInfo w, FocusSettings s, out FocusAppRule? rule)
    {
        rule = null;
        if (w.ProcessId == _windows.OwnProcessId || w.Unresolved) return false;
        return WouldBlockApp(w.ExePath, w.Aumid, s, out rule);
    }

    public static bool WouldBlockApp(string? exePath, string? aumid, FocusSettings s, out FocusAppRule? rule)
    {
        rule = null;
        if (string.IsNullOrEmpty(exePath) && string.IsNullOrEmpty(aumid)) return false;
        if (SystemExes.Contains(AppKeys.ExeName(exePath)) && string.IsNullOrEmpty(aumid)) return false;
        if (s.Allowed.Any(r => r.Matches(exePath, aumid))) return false;
        rule = s.Blocked.FirstOrDefault(r => r.Matches(exePath, aumid));
        return rule is not null || s.BlockAllExceptAllowed;
    }

    /// <summary>Restores (without activating) the windows this session minimized; all of them, or one app's.</summary>
    private void UnMinimizeLocked(string? appKey)
    {
        foreach (var (h, expected) in _minimizedByUs.ToList())
        {
            if (appKey is not null && expected.AppKey != appKey) continue;
            _minimizedByUs.Remove(h);
            // A failure must not keep a session from stopping or pausing; the window just stays minimized.
            try
            {
                // A live window with another identity means the handle was recycled; leave it alone.
                // A null read means a hidden tray window, whose handle we still own.
                if (_windows.Get(h) is { } live && (live.ProcessId != expected.ProcessId || live.AppKey != expected.AppKey))
                    continue;
                _windows.UnMinimize(h);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
    }

    private FocusSessionSummary? StopLocked(bool onTime, bool record)
    {
        var state = _state;
        FocusSessionSummary? summary = null;
        if (state is not null && record)
        {
            var now = _time.GetUtcNow();
            var focused = now - state.StartedAt - _pausedTotal - (state.Paused && _pausedAt is { } pausedAt ? now - pausedAt : TimeSpan.Zero);
            if (focused < TimeSpan.Zero) focused = TimeSpan.Zero;
            summary = new FocusSessionSummary(state.StartedAt, now, _settings?.DurationMinutes ?? 0,
                (int)Math.Round(focused.TotalMinutes), onTime, _blockedAttempts);
        }
        UnMinimizeLocked(null);
        _timer?.Dispose();
        _timer = null;
        _state = null;
        _pausedAt = null;
        _pausedTotal = TimeSpan.Zero;
        _handled.Clear();
        _allowedUntil.Clear();
        _allowedSitesUntil.Clear();
        _recentlyClosed.Clear();
        return summary;
    }

    private static FocusSettings Copy(FocusSettings s) => new()
    {
        DurationMinutes = s.DurationMinutes, Strictness = s.Strictness, BlockAllExceptAllowed = s.BlockAllExceptAllowed, BreakAfterSession = s.BreakAfterSession,
        Blocked = [.. s.Blocked], Allowed = [.. s.Allowed], BlockedSites = [.. s.BlockedSites],
    };

    public void Dispose()
    {
        lock (_gate) StopLocked(onTime: false, record: false);
    }
}
