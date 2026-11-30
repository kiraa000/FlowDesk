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

    private readonly IWindowSystem _windows;
    private readonly TimeProvider _time;
    private readonly Action<Exception>? _onError;
    private readonly object _gate = new();
    private readonly Dictionary<long, DateTimeOffset> _handled = new();   // window -> when we acted on it
    private readonly Dictionary<string, DateTimeOffset> _allowedUntil = new(); // app key -> temporary allowance end
    // Windows this session minimized (handle -> identity). Tray apps (Discord) hide a minimized window and later only
    // "show" it, which leaves it minimized and invisible, so the app seems not to open. Undo on pause/end/allowance.
    private readonly Dictionary<long, (int ProcessId, string AppKey)> _minimizedByUs = new();
    private ITimer? _timer;
    private FocusSettings? _settings;
    private FocusSessionState? _state;
    private TimeSpan _remainingWhenPaused;
    private bool _errorReported; // one diagnostic per failure streak, not every poll

    public FocusWatcher(IWindowSystem windows, TimeProvider? time = null, Action<Exception>? onError = null)
    {
        _windows = windows;
        _time = time ?? TimeProvider.System;
        _onError = onError;
    }

    public event EventHandler<AppBlockedEvent>? AppBlocked;
    /// <summary>Raised once when the session's time is up (watcher stops itself first).</summary>
    public event EventHandler? SessionEnded;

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
            _remainingWhenPaused = _state.EndsAt - _time.GetUtcNow();
            _state = _state with { Paused = true };
            UnMinimizeLocked(null);
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state is not { Paused: true }) return;
            _state = _state with { Paused = false, EndsAt = _time.GetUtcNow() + _remainingWhenPaused };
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
        lock (_gate)
        {
            if (_state is null) return true;
            if (_settings!.Strictness == FocusStrictness.Strict && !force) return false;
            StopLocked();
            return true;
        }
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
        bool ended = false;
        lock (_gate)
        {
            if (_state is null || _settings is null) return;
            var now = _time.GetUtcNow();
            if (!_state.Paused && now >= _state.EndsAt)
            {
                StopLocked();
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
        foreach (var e in raised) AppBlocked?.Invoke(this, e);
        if (ended) SessionEnded?.Invoke(this, EventArgs.Empty);
    }

    private AppBlockedEvent? Act(WindowInfo w, FocusAppRule? rule, DateTimeOffset now)
    {
        string name = rule?.Name is { Length: > 0 } n ? n : (w.ExeName.Length > 0 ? w.ExeName : w.Title);
        var strict = _settings!.Strictness;
        bool seen = _handled.TryGetValue(w.Handle, out var at);

        if (!seen)
        {
            _windows.Close(w.Handle);
            _handled[w.Handle] = now;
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

    private void StopLocked()
    {
        UnMinimizeLocked(null);
        _timer?.Dispose();
        _timer = null;
        _state = null;
        _handled.Clear();
        _allowedUntil.Clear();
    }

    private static FocusSettings Copy(FocusSettings s) => new()
    {
        DurationMinutes = s.DurationMinutes, Strictness = s.Strictness, BlockAllExceptAllowed = s.BlockAllExceptAllowed,
        Blocked = [.. s.Blocked], Allowed = [.. s.Allowed],
    };

    public void Dispose()
    {
        lock (_gate) StopLocked();
    }
}
