using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.QuickLook;
using FlowDesk.Core.HotCorners;

namespace FlowDesk.App.Services;

/// <summary>
/// Owns global window shortcuts for as long as the feature is on. One dedicated thread runs the
/// message-only window, the RegisterHotKey ids and the low-level mouse hook; that thread only checks
/// keys/cooldown, submits the small menu-mask/release batch and queues actions. One serialized worker thread runs every action and the timed focus step,
/// so actions never overlap. Stop unregisters, unhooks, joins and drains stale work.
/// </summary>
public sealed class HotkeyHost : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int WM_QUIT = 0x0012;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const uint WM_CONFIGURE_HOTCORNERS = 0x800D;
    private const uint WM_CONFIGURE_BINDINGS = 0x800E;
    private const uint WM_CONFIGURE_WINDOWS_KEY = 0x8010;
    private const uint WM_CONFIGURE_EDGE_RESIZE = 0x8011;
    private const int WH_MOUSE_LL = 14;
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;
    private const int WH_KEYBOARD_LL = 13;
    private const uint WM_TIMER = 0x0113;
    private const nuint HookHealthTimerId = 1;
    private const uint HookHealthIntervalMilliseconds = 30_000;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_KEYUP = 0x0101, WM_SYSKEYUP = 0x0105;
    private const uint ModNoRepeat = 0x4000;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const ushort VkUnassigned = 0xE8;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private static readonly nint HWND_MESSAGE = -3;
    private static readonly string WindowClassName = "FlowDesk.HotkeyWindow";
    private static readonly WndProcDelegate WindowProc = WndProc;
    private static HotkeyHost? _current;
    private static bool _classRegistered;

    private readonly IVirtualDesktops? _desktops;
    private readonly Action<string>? _notify;
    private readonly WindowShortcutActions _actions;
    private readonly IWindowOps _windows;
    private readonly ShortcutDiagnosticLog? _diagnostics;
    private readonly string? _desktopHotkeyLog;
    private static readonly object DesktopHotkeyLogGate = new();
    private string? _diagnosticBinding; // worker only
    private string? _diagnosticForeground; // worker only
    private string? _hookSeenDesktopId; // message thread
    private long _hookSeenDesktopTick;
    private bool _resizeTogether = true;
    private EdgeResizeDragHook? _resizeDragHook;
    private WindowShortcutActions.DragSnapshot? _resizeDrag; // serialized worker only
    private long _resizeDragVersion;
    private long _resizeSnapshotVersion;

    public void SetResizeTouchingWindowsTogether(bool enabled)
    {
        if (Volatile.Read(ref _resizeTogether) == enabled) return;
        Volatile.Write(ref _resizeTogether, enabled);
        Interlocked.Increment(ref _resizeDragVersion);
        if (_hwnd != 0) HotkeyNativeMethods.PostMessageW(_hwnd, WM_CONFIGURE_EDGE_RESIZE, 0, 0);
    }
    private void ConfigureResizeDragHook()
    {
        _resizeDragHook?.Dispose(); _resizeDragHook = null;
        Interlocked.Increment(ref _resizeDragVersion);
        if (_windowShortcuts && Volatile.Read(ref _resizeTogether) && !_gameMode && Volatile.Read(ref _stopping) == 0)
        {
            _resizeDragHook = new EdgeResizeDragHook(OnResizeDrag);
            if (!_resizeDragHook.Installed) LogHookUnavailable("Shared-border drag hook");
        }
    }
    private void OnResizeDrag(bool starting, long handle)
    {
        if (!_windowShortcuts || !_resizeTogether || _gameMode || _sessionBlocked || Volatile.Read(ref _stopping) != 0) return;
        var frame = _windows.GetVisibleFrame(handle);
        if (frame is null) return;
        long version = starting ? Interlocked.Increment(ref _resizeDragVersion) : Volatile.Read(ref _resizeDragVersion);
        Enqueue(() =>
        {
            if (version != Volatile.Read(ref _resizeDragVersion) || !_resizeTogether || _gameMode || _sessionBlocked || _actions.IsPaused) return;
            _actions.ResizeTouchingWindowsTogether = true;
            if (starting)
            {
                _resizeDrag = null;
                // Anchor to the fast event-time read, not the later worker measurement.
                _resizeDrag = _actions.BeginResizeDrag(handle, frame);
                _resizeSnapshotVersion = version;
            }
            else
            {
                var snapshot = _resizeDrag; _resizeDrag = null;
                if (_resizeSnapshotVersion == version && snapshot?.Active.Handle == handle && _windows.GetVisibleFrame(handle) == frame) _actions.EndResizeDrag(snapshot);
            }
        });
    }
    private readonly MultiPressQueue _multiPress = new(new TimerOneShotScheduler());
    private readonly BlockingCollection<Action> _queue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<string> _conflicts = [];
    private readonly ShortcutRegistrations _registered = new();
    private readonly object _policyGate = new();
    private ShortcutPolicy _policy;
    private IReadOnlyList<HotkeyBinding> _bindings;
    private bool _desktopBindingsAvailable;
    private ShortcutRegistrationSnapshot _bindingStatus = ShortcutRegistrationSnapshot.Empty;
    private BindingChange? _bindingChange;
    private readonly HookProc _hookProc;
    private readonly HookProc _keyboardProc;
    private readonly WheelGestures _wheel = new();
    private readonly ShortcutKeyboardState _keyboard = new();
    private readonly ShortcutRepeatGate _repeatGate = new();
    private readonly HotkeyInputOwnership _inputOwnership = new();
    private readonly LoneWindowsKey _loneWindows = new();
    private bool _paletteWindowsKey;
    private bool _windowsMouseFailed;
    private WindowsKeyHookChange? _windowsKeyChange;
    private int _windowsKeyVersion, _seenWindowsKeyVersion;
    public void SetPaletteWindowsKey(bool enabled)
    {
        Volatile.Write(ref _paletteWindowsKey, enabled);
        Interlocked.Increment(ref _windowsKeyVersion);
    }
    private bool SoftwareRepeat => _windowShortcuts && _keyboardHook != 0;
    private QuickLookTrigger _quickLookTrigger = new();
    private bool _gameMode;
    private readonly GameModeInputBoundary _boundaryHeld = new();
    private IQuickLookInput? _quickLook;
    private IHotCornerInput? _hotCorners;
    private readonly object _hotCornerGate = new();
    private HotCornerHookChange? _hotCornerChange;
    private bool _sessionBlocked;
    private readonly bool _windowShortcuts;
    // Opt-in input trace; present in Release too, and free (one bool) when the variable is unset.
    private readonly string? _inputDiagnosticLog = Environment.GetEnvironmentVariable("FLOWDESK_HOTKEY_DIAGNOSTICS_LOG");
    private readonly bool _inputTraceEnabled;
    private readonly string _inputDiagnosticHost = Guid.NewGuid().ToString("N")[..8];
    private static readonly object InputDiagnosticFileGate = new();
    private long _inputDiagnosticSequence;
    private readonly Action? _openTerminal;
    private readonly Action? _reload;
    private readonly Action? _palette;
    private readonly Action? _clipboard;
    private readonly Action? _toggleGameMode;
    private Thread? _messageThread;
    private Thread? _workerThread;
    private uint _threadId;
    private nint _hwnd;
    private nint _hook;
    private nint _keyboardHook;
    private long _lastKeyboardCallbackTick; // written by the keyboard hook callback; read by the watchdog
    private long _lastMouseCallbackTick;    // written by the mouse hook callback; read by the watchdog
    private bool _sessionNotificationsRegistered;
    private int _stopping;

    public HotkeyHost(IWindowOps windows, IVirtualDesktops? desktops, Action<string>? notify,
        Action? openTerminal = null, Action? reload = null, bool windowShortcuts = true, IQuickLookInput? quickLook = null,
        IHotCornerInput? hotCorners = null, IEnumerable<string>? disabledShortcutIds = null, Action? palette = null, Action? clipboard = null,
        IReadOnlyDictionary<string, string>? shortcutOverrides = null, Action? toggleGameMode = null, bool gameMode = false,
        ShortcutDiagnosticLog? diagnostics = null, string? desktopHotkeyLogDirectory = null)
    {
        _desktops = desktops;
        _windows = windows;
        _notify = notify;
        _actions = new WindowShortcutActions(windows, desktops, new CancellableDelay());
        _diagnostics = diagnostics;
        _desktopHotkeyLog = string.IsNullOrWhiteSpace(desktopHotkeyLogDirectory)
            ? null : Path.Combine(desktopHotkeyLogDirectory, "desktop-hotkeys.log");
        _actions.Diagnostic = result =>
        {
            _diagnostics?.Record(result, binding: _diagnosticBinding);
            if (IsDesktopBindingId(_diagnosticBinding))
                LogDesktopHotkey("native", _diagnosticBinding!, result.ToString(), _diagnosticForeground);
        };
        _hookProc = MouseHookProc;
        _keyboardProc = KeyboardHookProc;
        _openTerminal = openTerminal;
        _reload = reload;
        _palette = palette;
        _clipboard = clipboard;
        _toggleGameMode = toggleGameMode;
        _gameMode = gameMode;
        _windowShortcuts = windowShortcuts;
        _quickLook = quickLook;
        _hotCorners = hotCorners;
        _policy = new(disabledShortcutIds);
        _bindings = ShortcutRebinding.Effective(shortcutOverrides);
        _inputTraceEnabled = !string.IsNullOrWhiteSpace(_inputDiagnosticLog) && Path.IsPathFullyQualified(_inputDiagnosticLog!);
    }

    public bool IsRunning { get; private set; }

    /// <summary>App-level bindings (shortcut sheet, workspace slots), raised on the hotkey thread.</summary>
    public Action<string>? AppCommand { get; set; }

    /// <summary>Raised after Alt+Shift+T changed the active window (true = now on top).</summary>
    public Action<bool>? TopmostChanged { set => _actions.TopmostChanged = value; }

    /// <summary>Shortcuts Windows refused because another app already owns them.</summary>
    public IReadOnlyList<string> Conflicts
    {
        get { lock (_conflicts) return _conflicts.ToArray(); }
    }

    public bool WheelHookAvailable { get; private set; }
    public bool WinWheelHookAvailable { get; private set; }
    public bool KeyboardHookAvailable => _keyboardHook != 0;
    internal bool KeyboardHookRequired => InputHookRequirements.For(_windowShortcuts, _quickLook is not null,
        _hotCorners is not null, _palette is not null || _clipboard is not null, _paletteWindowsKey).Keyboard;
    public bool PaletteWindowsKeyAvailable => KeyboardHookAvailable && !Volatile.Read(ref _windowsMouseFailed);
    public void SetQuickLook(IQuickLookInput? input) => Volatile.Write(ref _quickLook, input);
    public ShortcutRegistrationSnapshot BindingStatus => Volatile.Read(ref _bindingStatus);
    private sealed record BindingChange(ShortcutPolicy Policy, IReadOnlyList<HotkeyBinding> Bindings, bool Atomic, bool GameMode)
    {
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public async Task ConfigureBindingsAsync(IEnumerable<string> disabledIds, IReadOnlyDictionary<string, string>? overrides = null, bool atomic = false, bool? gameMode = null)
    {
        var change = new BindingChange(new(disabledIds), ShortcutRebinding.Effective(overrides), atomic, gameMode ?? _gameMode);
        lock (_hotCornerGate)
        {
            if (Volatile.Read(ref _stopping) != 0 || _bindingChange is not null) throw new InvalidOperationException("Input host is stopping or changing.");
            _bindingChange = change;
            if (!HotkeyNativeMethods.PostMessageW(_hwnd, WM_CONFIGURE_BINDINGS, 0, 0))
            { _bindingChange = null; throw new InvalidOperationException("Shortcut update could not be queued."); }
        }
        try { await change.Completion.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            lock (_hotCornerGate) { if (ReferenceEquals(_bindingChange, change)) _bindingChange = null; }
            if (change.Completion.Task.IsCompleted) { await change.Completion.Task.ConfigureAwait(false); return; }
            throw;
        }
    }
    private void ApplyBindingChange()
    {
        lock (_hotCornerGate)
        {
            var change = _bindingChange; _bindingChange = null;
            if (change is null) return;
            try
            {
                if (Volatile.Read(ref _stopping) != 0) throw new InvalidOperationException("Input host stopped.");
                var effective = change.Policy.ForModules(_windowShortcuts, _palette is not null, _clipboard is not null, change.GameMode);
                if (!SoftwareRepeat && change.Bindings.Where(b => effective.CanRegister(b, _desktops?.IsAvailable == true)).Any(b => _registered.NativeIds.Any(id => _registered.TryGet(id, out var held) &&
                    KeyChord.From(held) == KeyChord.From(b) && held.Repeat != b.Repeat)))
                    throw new InvalidOperationException("This swap needs the keyboard hook, which is unavailable. Your shortcuts were kept.");
                var required = change.Bindings.Where(b => KeyChord.From(b) != KeyChord.From(_bindings.Single(old => old.Id == b.Id)) ||
                    (change.Policy.Enabled(b.Id) && !_policy.Enabled(b.Id))).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
                var snapshot = _registered.Apply(effective, _desktops?.IsAvailable == true, new NativeRegistrar(this), change.Bindings, change.Atomic, required);
                if (_gameMode != change.GameMode)
                {
                    // Mask the already-forwarded Win/Alt hold before clearing ownership. Never inject
                    // modifier ups: the user's physical ups must still reach the foreground application.
                    if (_keyboard.Modifiers.Win || _keyboard.Modifiers.Alt) SendAltMenuMask();
                    // Our hook observes the physical/injected up before paired-up suppression.
                    // Async OS state can still say "down" for that suppressed up; reseeding
                    // from it resurrects the released toggle and rejects the next fresh press.
                    // Snapshot before resetting the gate, while all state is on this thread.
                    // Preserve still-held keys from an earlier boundary if another mode
                    // transition occurs before their up (the repeat gate was reset meanwhile).
                    _boundaryHeld.Seed(key => _repeatGate.IsDown(key) || _boundaryHeld.Contains((uint)key));
                    _keyboard.Seed(IsDown); _repeatGate.Reset(); _inputOwnership.Reset();
                    _loneWindows.Reset(); _quickLookTrigger = new();
                    Volatile.Write(ref _gameMode, change.GameMode);
                    ConfigureResizeDragHook();
                    _hotCorners?.SetHookAvailable(!change.GameMode && _hook != 0 && _sessionNotificationsRegistered);
                }
                while (HotkeyNativeMethods.PeekMessageW(out _, _hwnd, WM_HOTKEY, WM_HOTKEY, 1)) { }
                lock (_policyGate) { Volatile.Write(ref _policy, change.Policy); _bindings = change.Bindings; _multiPress.Reset(); }
                Volatile.Write(ref _bindingStatus, snapshot);
                Volatile.Write(ref _desktopBindingsAvailable, _desktops?.IsAvailable == true);
                UpdateConflictText(snapshot);
                _wheel.Reset();
                Enqueue(() => _actions.Search.Reset());
                change.Completion.TrySetResult(true);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _bindingStatus, BindingStatus with { Registered = _registered.RegisteredIds });
                change.Completion.TrySetException(ex);
            }
        }
    }

    private sealed record HotCornerHookChange(IHotCornerInput? Input)
    {
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public async Task ConfigureHotCornersAsync(IHotCornerInput? input)
    {
        var change = new HotCornerHookChange(input);
        lock (_hotCornerGate)
        {
            if (Volatile.Read(ref _stopping) != 0 || _hotCornerChange is not null) throw new InvalidOperationException("Input host is stopping or changing.");
            _hotCornerChange = change;
            if (!HotkeyNativeMethods.PostMessageW(_hwnd, WM_CONFIGURE_HOTCORNERS, 0, 0))
            { _hotCornerChange = null; throw new InvalidOperationException("Mouse hook update could not be queued."); }
        }
        try { await change.Completion.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            lock (_hotCornerGate)
            {
                if (ReferenceEquals(_hotCornerChange, change)) _hotCornerChange = null; // queued update must not apply late
            }
            if (change.Completion.Task.IsCompleted) { await change.Completion.Task.ConfigureAwait(false); return; }
            throw;
        }
    }
    private void ApplyHotCornerHookChange()
    {
        lock (_hotCornerGate)
        {
            var change = _hotCornerChange; _hotCornerChange = null;
            if (change is null) return;
            try
            {
                if (Volatile.Read(ref _stopping) != 0) throw new InvalidOperationException("Input host is stopping.");
                if (change.Input is not null)
                {
                    if (!_sessionNotificationsRegistered) throw new InvalidOperationException("Session safety notifications are unavailable.");
                    if (_hook == 0) _hook = HotkeyNativeMethods.SetWindowsHookExW(WH_MOUSE_LL, _hookProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
                    if (_hook == 0) throw new InvalidOperationException("Mouse hook could not be installed.");
                }
                var previous = Volatile.Read(ref _hotCorners);
                if (!ReferenceEquals(previous, change.Input)) previous?.SetHookAvailable(false);
                Volatile.Write(ref _hotCorners, change.Input);
                change.Input?.SetSessionBlocked(_sessionBlocked);
                change.Input?.SetHookAvailable(!_gameMode);
                ReleaseUnusedMouseHook();
                change.Completion.TrySetResult(true);
            }
            catch (Exception ex) { change.Completion.TrySetException(ex); }
        }
    }

    private sealed record WindowsKeyHookChange(bool Enabled)
    {
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public async Task<bool> ConfigurePaletteWindowsKeyAsync(bool enabled)
    {
        var change = new WindowsKeyHookChange(enabled);
        lock (_hotCornerGate)
        {
            if (Volatile.Read(ref _stopping) != 0 || _windowsKeyChange is not null) throw new InvalidOperationException("Input host is stopping or changing.");
            _windowsKeyChange = change;
            if (!HotkeyNativeMethods.PostMessageW(_hwnd, WM_CONFIGURE_WINDOWS_KEY, 0, 0))
            { _windowsKeyChange = null; throw new InvalidOperationException("Windows-key update could not be queued."); }
        }
        try { return await change.Completion.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            lock (_hotCornerGate) { if (ReferenceEquals(_windowsKeyChange, change)) _windowsKeyChange = null; }
            if (change.Completion.Task.IsCompleted) return await change.Completion.Task.ConfigureAwait(false);
            throw;
        }
    }
    private void ApplyWindowsKeyHookChange()
    {
        lock (_hotCornerGate)
        {
            var change = _windowsKeyChange; _windowsKeyChange = null;
            if (change is null) return;
            try
            {
                if (Volatile.Read(ref _stopping) != 0) throw new InvalidOperationException("Input host stopped.");
                if (change.Enabled && _keyboardHook == 0)
                { LogHookUnavailable("Windows-key keyboard hook"); change.Completion.TrySetResult(false); return; }
                if (change.Enabled && _hook == 0)
                {
                    _hook = HotkeyNativeMethods.SetWindowsHookExW(WH_MOUSE_LL, _hookProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
                    Volatile.Write(ref _windowsMouseFailed, _hook == 0);
                    if (_hook == 0) { LogHookUnavailable("Windows-key mouse hook"); change.Completion.TrySetResult(false); return; }
                }
                SetPaletteWindowsKey(change.Enabled);
                _loneWindows.Reset();
                ReleaseUnusedMouseHook();
                change.Completion.TrySetResult(true);
            }
            catch (Exception ex) { change.Completion.TrySetException(ex); }
        }
    }
    private void ReleaseUnusedMouseHook()
    {
        bool needed = InputHookRequirements.For(_windowShortcuts, _quickLook is not null, _hotCorners is not null,
            _palette is not null || _clipboard is not null, _paletteWindowsKey).Mouse;
        if (!needed && _hook != 0 && HotkeyNativeMethods.UnhookWindowsHookEx(_hook)) _hook = 0;
        WheelHookAvailable = _hook != 0;
        WinWheelHookAvailable = _hook != 0 && _keyboardHook != 0;
    }
    private void LogHookUnavailable(string feature)
    {
        if (_inputTraceEnabled) TraceWinInput($"hook-unavailable feature={feature} native-hotkeys-retained=true");
        new CrashLog().TryWrite(CrashSource.Activation, new InvalidOperationException(feature + " is unavailable; native hotkeys remain enabled."));
    }

    /// <summary>
    /// Every ~30 s and after resume/unlock: Windows silently removes a low-level hook whose callback
    /// ran too long. Settled physical input newer than the last callback means the installed hook
    /// missed it, so the hook is re-installed. The hook callbacks only write one timestamp.
    /// </summary>
    private void CheckHookHealth()
    {
        if (Volatile.Read(ref _stopping) != 0) return;
        long now = Environment.TickCount64;
        long lastInput = LastInputTick(now);
        // Per hook: a dead keyboard hook must not hide behind a live mouse hook (or the other way round).
        var (keyboard, mouse) = HookHealth.Decide(now, lastInput, Volatile.Read(ref _lastKeyboardCallbackTick),
            Volatile.Read(ref _lastMouseCallbackTick), _keyboardHook != 0, _hook != 0);
        if (keyboard || mouse) _diagnostics?.Record(ShortcutOutcome.HookLossSuspected);
        if (mouse) { ReinstallMouseHook(); Volatile.Write(ref _lastMouseCallbackTick, now); }
        if (keyboard) { ReinstallKeyboardHook(); Volatile.Write(ref _lastKeyboardCallbackTick, now); }
    }

    private void ReinstallMouseHook()
    {
        HotkeyNativeMethods.UnhookWindowsHookEx(_hook);
        _hook = HotkeyNativeMethods.SetWindowsHookExW(WH_MOUSE_LL, _hookProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
        _windowsMouseFailed = _paletteWindowsKey && _hook == 0;
        WheelHookAvailable = _hook != 0;
        WinWheelHookAvailable = _hook != 0 && _keyboardHook != 0;
        _hotCorners?.SetHookAvailable(!_gameMode && _hook != 0 && _sessionNotificationsRegistered);
        if (_inputTraceEnabled) TraceWinInput(_hook != 0 ? "hook-reinstalled hook=mouse" : "hook-reinstall-failed hook=mouse");
        _diagnostics?.Record(_hook != 0 ? ShortcutOutcome.HookReinstalled : ShortcutOutcome.HookUnavailable, binding: "mouse");
    }

    private void ReinstallKeyboardHook()
    {
        HotkeyNativeMethods.UnhookWindowsHookEx(_keyboardHook);
        _keyboardHook = HotkeyNativeMethods.SetWindowsHookExW(WH_KEYBOARD_LL, _keyboardProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
        WinWheelHookAvailable = _hook != 0 && _keyboardHook != 0;
        if (_inputTraceEnabled) TraceWinInput(_keyboardHook != 0 ? "hook-reinstalled hook=keyboard" : "hook-reinstall-failed hook=keyboard");
        _diagnostics?.Record(_keyboardHook != 0 ? ShortcutOutcome.HookReinstalled : ShortcutOutcome.HookUnavailable, binding: "keyboard");
    }

    // GetLastInputInfo reports the 32-bit tick; rebase it onto the 64-bit clock without a wrap problem.
    private static long LastInputTick(long now)
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!HotkeyNativeMethods.GetLastInputInfo(ref info)) return 0;
        return now - unchecked((uint)Environment.TickCount - info.dwTime);
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_messageThread is not null) throw new InvalidOperationException("The hotkey host is already started.");
        _multiPress.FiredWithContext += OnMultiPressFired;
        _workerThread = new Thread(WorkerLoop) { IsBackground = true, Name = "FlowDesk hotkey actions" };
        _workerThread.Start();
        _messageThread = new Thread(MessageLoop) { IsBackground = true, Name = "FlowDesk hotkeys" };
        _messageThread.Start();

        bool ready;
        try { ready = await _ready.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { ready = false; }
        catch (OperationCanceledException) { await StopAsync().ConfigureAwait(false); throw; }

        if (!ready)
        {
            await StopAsync().ConfigureAwait(false);
            throw new InvalidOperationException("The window shortcut message window could not be created.");
        }
        IsRunning = true;
    }

    /// <summary>Unregisters, unhooks and joins. No queued action runs after this returns.</summary>
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopping, 1) == 0)
        {
            _multiPress.FiredWithContext -= OnMultiPressFired;
            _multiPress.Reset();
            _cts.Cancel();
            if (_threadId != 0) HotkeyNativeMethods.PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
            try { _queue.CompleteAdding(); } catch (ObjectDisposedException) { }
        }
        await JoinThreadsAsync().ConfigureAwait(false);
        _actions.SetPaused(false);
        IsRunning = false;
        WheelHookAvailable = false;
        WinWheelHookAvailable = false;
    }

    private Task JoinThreadsAsync()
    {
        var messageThread = _messageThread;
        var workerThread = _workerThread;
        return Task.Run(() =>
        {
            // Do not report a stopped host (or dispose its queue/delegates) while either owner
            // is alive. Native desktop calls are bounded by the backend; short waits cancel.
            messageThread?.Join();
            workerThread?.Join();
        });
    }

    private void MessageLoop()
    {
        _current = this;
        try
        {
            _threadId = HotkeyNativeMethods.GetCurrentThreadId();
            EnsureWindowClass();
            _hwnd = HotkeyNativeMethods.CreateWindowExW(0, WindowClassName, "", 0, 0, 0, 0, 0,
                HWND_MESSAGE, 0, HotkeyNativeMethods.GetModuleHandleW(null), 0);
            if (_hwnd == 0)
            {
                _ready.TrySetResult(false);
                return;
            }

            // Stop can race thread startup, before Windows has created the thread queue.
            // In that case PostThreadMessage may fail, so cancellation is also checked here.
            if (Volatile.Read(ref _stopping) != 0) return;

            _sessionNotificationsRegistered = HotkeyNativeMethods.WTSRegisterSessionNotification(_hwnd, 0); // this session
            if (_inputTraceEnabled) TraceWinInput($"session-notifications registered={_sessionNotificationsRegistered} error={(_sessionNotificationsRegistered ? 0 : Marshal.GetLastWin32Error())}");
            _keyboard.Seed(IsDown);
            bool paletteInput = _palette is not null || _clipboard is not null;
            var requirements = InputHookRequirements.For(_windowShortcuts, _quickLook is not null, _hotCorners is not null, paletteInput, _paletteWindowsKey);
            if (requirements.Mouse) _hook = HotkeyNativeMethods.SetWindowsHookExW(WH_MOUSE_LL, _hookProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
            if (requirements.Keyboard) _keyboardHook = HotkeyNativeMethods.SetWindowsHookExW(WH_KEYBOARD_LL, _keyboardProc, HotkeyNativeMethods.GetModuleHandleW(null), 0);
            _diagnostics?.Record(_keyboardHook != 0 ? ShortcutOutcome.HookInstalled : ShortcutOutcome.HookUnavailable, binding: "keyboard");
            _diagnostics?.Record(_hook != 0 ? ShortcutOutcome.HookInstalled : ShortcutOutcome.HookUnavailable, binding: "mouse");
            if (requirements.Keyboard && _keyboardHook == 0) LogHookUnavailable("Keyboard hook (release protection off)");
            if (requirements.Mouse && _hook == 0) LogHookUnavailable("Mouse hook");
            _windowsMouseFailed = _paletteWindowsKey && _hook == 0;
            if (!paletteInput && _quickLook is not null && _keyboardHook == 0) throw new InvalidOperationException("Quick Look keyboard hook could not be installed.");
            if (!paletteInput && _hotCorners is not null && (_hook == 0 || !_sessionNotificationsRegistered)) throw new InvalidOperationException("Hot corner mouse/session safety hooks are unavailable.");
            _hotCorners?.SetSessionBlocked(_sessionBlocked);
            _hotCorners?.SetHookAvailable(!_gameMode && _hook != 0 && _sessionNotificationsRegistered);
            WheelHookAvailable = _hook != 0;
            WinWheelHookAvailable = _hook != 0 && _keyboardHook != 0;
            RegisterBindings();
            ConfigureResizeDragHook();
            // Watchdog baseline: any input after this moment must reach a hook callback.
            Volatile.Write(ref _lastKeyboardCallbackTick, Environment.TickCount64);
            Volatile.Write(ref _lastMouseCallbackTick, Environment.TickCount64);
            HotkeyNativeMethods.SetTimer(_hwnd, HookHealthTimerId, HookHealthIntervalMilliseconds, 0);
            _ready.TrySetResult(true);

            while (Volatile.Read(ref _stopping) == 0 &&
                   HotkeyNativeMethods.GetMessageW(out MSG message, 0, 0, 0) > 0)
            {
                HotkeyNativeMethods.TranslateMessage(ref message);
                HotkeyNativeMethods.DispatchMessageW(ref message);
            }
        }
        catch (Exception)
        {
            _ready.TrySetResult(false);
        }
        finally
        {
            _resizeDragHook?.Dispose(); _resizeDragHook = null;
            _diagnostics?.Record(ShortcutOutcome.HookStopped);
            Interlocked.Increment(ref _resizeDragVersion);
            _hotCorners?.SetHookAvailable(false);
            lock (_hotCornerGate)
            {
                _hotCornerChange?.Completion.TrySetException(new InvalidOperationException("Input host stopped."));
                _hotCornerChange = null;
                _bindingChange?.Completion.TrySetException(new InvalidOperationException("Input host stopped."));
                _bindingChange = null;
                _windowsKeyChange?.Completion.TrySetException(new InvalidOperationException("Input host stopped."));
                _windowsKeyChange = null;
            }
            Interlocked.Exchange(ref _stopping, 1);
            _cts.Cancel();
            _multiPress.Reset();
            _queue.CompleteAdding();
            if (_keyboardHook != 0)
            {
                HotkeyNativeMethods.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = 0;
            }
            if (_hook != 0)
            {
                HotkeyNativeMethods.UnhookWindowsHookEx(_hook);
                _hook = 0;
            }
            _registered.Clear(new NativeRegistrar(this));
            if (_sessionNotificationsRegistered)
            {
                HotkeyNativeMethods.WTSUnRegisterSessionNotification(_hwnd);
                _sessionNotificationsRegistered = false;
            }
            if (_hwnd != 0)
            {
                HotkeyNativeMethods.KillTimer(_hwnd, HookHealthTimerId);
                HotkeyNativeMethods.DestroyWindow(_hwnd);
                _hwnd = 0;
            }
            if (ReferenceEquals(_current, this)) _current = null;
            IsRunning = false;
            WheelHookAvailable = false;
            WinWheelHookAvailable = false;
        }
    }

    private void RegisterBindings()
    {
        var policy = Volatile.Read(ref _policy);
        bool desktopAvailable = _desktops?.IsAvailable == true;
        Volatile.Write(ref _desktopBindingsAvailable, desktopAvailable);
        var effective = policy.ForModules(_windowShortcuts, _palette is not null, _clipboard is not null, _gameMode);
        var snapshot = _registered.Apply(effective,
            desktopAvailable, new NativeRegistrar(this), _bindings);
        Volatile.Write(ref _bindingStatus, snapshot);
        UpdateConflictText(snapshot);
    }
    private void UpdateConflictText(ShortcutRegistrationSnapshot snapshot)
    {
        lock (_conflicts)
        {
            _conflicts.Clear();
            _conflicts.AddRange(_bindings.Where(b => snapshot.Conflicts.Contains(b.Id)).Select(b => b.Shortcut));
        }
    }
    private sealed class NativeRegistrar(HotkeyHost host) : IShortcutRegistrar
    {
        public ShortcutRegistrationResult Register(int id, HotkeyBinding binding)
        {
            uint modifiers = binding.Modifiers | (binding.Repeat || host.SoftwareRepeat ? 0u : ModNoRepeat);
            if (HotkeyNativeMethods.RegisterHotKey(host._hwnd, id, modifiers, binding.VirtualKey)) return ShortcutRegistrationResult.Active;
            return Marshal.GetLastWin32Error() == 1409 ? ShortcutRegistrationResult.Conflict : ShortcutRegistrationResult.Unavailable;
        }
        public bool Unregister(int id) => HotkeyNativeMethods.UnregisterHotKey(host._hwnd, id) || Marshal.GetLastWin32Error() == 1419;
    }

    private void OnHotkey(int id)
    {
        if (!_registered.TryGet(id, out var binding)) return;
        var skip = ShortcutSkip.Host(_sessionBlocked, _gameMode && !GameModeRules.Retained(binding.Id), Volatile.Read(ref _policy).Enabled(binding.Id));
        if (skip != ShortcutOutcome.None) { _diagnostics?.Record(skip, binding: binding.Id); LogDesktopNative(binding, skip.ToString()); return; }
        if (_keyboardHook != 0 && _boundaryHeld.Contains(binding.VirtualKey)) { LogDesktopNative(binding, "BoundaryHeld"); return; } // no auto-repeat may cross a mode boundary
        var policy = Volatile.Read(ref _policy);
        if (!policy.Enabled(binding.Id)) { LogDesktopNative(binding, "Disabled"); return; }
        if (_gameMode && !GameModeRules.Retained(binding.Id)) { LogDesktopNative(binding, "GameMode"); return; }
        if (SoftwareRepeat && !_repeatGate.Accept(binding)) { _diagnostics?.Record(ShortcutOutcome.RepeatSuppressed, binding: binding.Id); LogDesktopNative(binding, "RepeatSuppressed"); return; }
        // Native WM_HOTKEY grants foreground permission. Never replace it with a posted private message.
        if (_inputTraceEnabled) TraceWinInput($"native-hotkey id={binding.Id}");
        if (binding.Id == HotkeyCatalog.PaletteId) { _palette?.Invoke(); return; }
        if (binding.Id == HotkeyCatalog.GameModeToggleId) { _toggleGameMode?.Invoke(); return; }
        if (binding.Id == HotkeyCatalog.ClipboardId) { _clipboard?.Invoke(); return; }
        if (HotkeyCatalog.IsAppCommand(binding.Id)) { SendAltMenuMask(); AppCommand?.Invoke(binding.Id); return; }
        SendAltMenuMask();
        string? foreground = binding.IsDesktop ? ForegroundClass() : null;
        Enqueue(() => HandleBinding(binding, policy, foreground));
    }

    internal bool IsPaused => _actions.IsPaused;
    private void RecordForeground(string binding)
    {
        if (_diagnostics?.Enabled != true) return;
        var context = ShortcutForegroundDiagnostic.Read((nint)_windows.GetForeground());
        _diagnostics.Record(context.Elevated == true ? ShortcutOutcome.ElevatedForeground : ShortcutOutcome.None,
            binding: binding, executable: context.Executable, windowClass: context.Class);
    }
    public void TogglePause() => Enqueue(() => { if (!_windowShortcuts) return; _actions.SetPaused(!_actions.IsPaused); _multiPress.Reset(); });

    internal void HandleBinding(HotkeyBinding binding) => HandleBinding(binding, Volatile.Read(ref _policy));
    private void HandleBinding(HotkeyBinding binding, ShortcutPolicy policy, string? foregroundClass = null)
    {
        _diagnosticBinding = binding.Id;
        _diagnosticForeground = foregroundClass;
        var skip = ShortcutSkip.Host(_sessionBlocked, Volatile.Read(ref _gameMode), _windowShortcuts);
        if (skip != ShortcutOutcome.None) { _diagnostics?.Record(skip, binding: binding.Id); LogDesktopNative(binding, skip.ToString(), foregroundClass); return; }
        lock (_policyGate)
        {
            if (!policy.CanExecute(Volatile.Read(ref _policy), binding.Id)) { _diagnostics?.Record(ShortcutOutcome.Disabled, binding: binding.Id); LogDesktopNative(binding, "Disabled", foregroundClass); return; }
            if (HotkeyCatalog.TryGetFocusDirection(binding, out var direction))
            {
                if (!_actions.IsPaused) _multiPress.Press(direction, policy);
                return;
            }
        }
        if (binding.Id == "terminal-open") { _openTerminal?.Invoke(); return; }
        if (binding.Id == "engine-reload") { _reload?.Invoke(); return; }
        if (binding.Id == HotkeyCatalog.PauseToggleId || binding.Id == "pause")
        {
            bool paused = binding.Id == "pause" || !_actions.IsPaused;
            _actions.SetPaused(paused);
            _multiPress.Reset();
            _notify?.Invoke(paused ? "Window shortcuts paused" : "Window shortcuts on");
            return;
        }
        _actions.ResizeTouchingWindowsTogether = Volatile.Read(ref _resizeTogether);
        RecordForeground(binding.Id);
        _actions.Execute(binding, _cts.Token);
        _diagnostics?.Record(ShortcutOutcome.Dispatched, binding: binding.Id);
    }

    private void OnMultiPressFired(WindowDirection direction, int steps, object? context) =>
        Enqueue(() =>
        {
            if (!_sessionBlocked && !Volatile.Read(ref _gameMode) && context is ShortcutPolicy policy && policy.IsCurrent(Volatile.Read(ref _policy)) && !_actions.IsPaused)
            {
                _diagnosticBinding = "directional-focus";
                _actions.Focus(direction, steps, _cts.Token);
                _diagnostics?.Record(ShortcutOutcome.Dispatched, binding: _diagnosticBinding);
            }
        });

    private void Enqueue(Action action)
    {
        if (Volatile.Read(ref _stopping) != 0) return;
        try { _queue.Add(action); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { }
    }

    private void WorkerLoop()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            if (Volatile.Read(ref _stopping) != 0) continue;
            try { action(); } catch (Exception) { _diagnostics?.Record(ShortcutOutcome.Failed, binding: _diagnosticBinding); }
        }
    }

    private nint MouseHookProc(int nCode, nint wParam, nint lParam)
    {
        Volatile.Write(ref _lastMouseCallbackTick, Environment.TickCount64);
        if (Volatile.Read(ref _gameMode))
        {
            if (nCode >= 0 && _paletteWindowsKey)
            {
                int message = (int)wParam;
                _loneWindows.ObserveMouse(message is 0x201 or 0x204 or 0x207 or 0x20B,
                    message is 0x202 or 0x205 or 0x208 or 0x20C, message is 0x20A or 0x20E);
            }
            return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }
        if (nCode >= 0 && Volatile.Read(ref _stopping) == 0 && Volatile.Read(ref _paletteWindowsKey))
        {
            try
            {
                var loneInfo = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                int message = (int)wParam;
                // Moves do not disqualify a tap; every button and either wheel does. Injected clicks
                // (ours or another app's) are not the user's physical input and are never tracked.
                _loneWindows.ObserveMouse(message is 0x201 or 0x204 or 0x207 or 0x20B,
                    message is 0x202 or 0x205 or 0x208 or 0x20C, message is 0x20A or 0x20E,
                    injected: (loneInfo.Flags & 3) != 0);
            }
            catch (Exception) { /* hook records only; never let exceptions reach Windows */ }
        }
        if (nCode >= 0 && Volatile.Read(ref _stopping) == 0 && Volatile.Read(ref _hotCorners) is { } corners)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                corners.Observe(info.Point.X, info.Point.Y, (int)wParam, info.MouseData);
            }
            catch (Exception) { /* hook records only; never let exceptions reach Windows */ }
        }
        if (_windowShortcuts && nCode >= 0 && wParam == WM_MOUSEWHEEL && Volatile.Read(ref _stopping) == 0)
        {
            try
            {
                if (_keyboardHook != 0 && _keyboard.ReconcileStale(IsDown))
                {
                    _wheel.ObserveWin(_keyboard.Modifiers.Win);
                    _wheel.ObserveAlt(_keyboard.Modifiers.Alt);
                    Enqueue(() => _actions.Search.Reset());
                    if (_inputTraceEnabled) TraceWinInput($"resync=stale graceMs={ShortcutKeyboardState.StaleDownGraceMilliseconds} modifiers={_keyboard.Modifiers}");
                }
                var modifiers = _keyboardHook != 0 ? _keyboard.Modifiers : new ShortcutModifiers(
                    IsDown(VK_LWIN) || IsDown(VK_RWIN), IsDown(VK_MENU), IsDown(VK_SHIFT), IsDown(VK_CONTROL));
                // Without a keyboard hook we cannot safely mask Win release; resize still works.
                if (modifiers.Win && _keyboardHook == 0) return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (info.ExtraInfo == ShortcutKeyboardState.InjectionTag)
                    return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                int delta = (short)((info.MouseData >> 16) & 0xFFFF);
                if (delta == 0) return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                var policy = Volatile.Read(ref _policy);
                if (!policy.AllowsWheel(WheelGestures.Route(modifiers.Win, modifiers.Alt, modifiers.Shift, modifiers.Control), _desktopBindingsAvailable))
                    return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                var decision = _wheel.Accept(modifiers.Win, modifiers.Alt, modifiers.Shift, modifiers.Control, Environment.TickCount64, delta);
                if (decision.Gesture != WheelGesture.None)
                {
                    if (modifiers.Win)
                    {
                        // Partial high-resolution swipes are swallowed too: Win-up must not open Start
                        // just because no full notch was accumulated before the user released Win.
                        _keyboard.AcceptWinGesture();
                        if ((decision.Accepted || decision.MaskMenu) && _inputTraceEnabled)
                            TraceWinInput($"gesture={decision.Gesture} accepted={decision.Accepted} leftHold={_keyboard.LeftHoldId} rightHold={_keyboard.RightHoldId}");
                    }
                    // Alt may be released BEFORE Win. Keep the early mask for search only;
                    // the definitive Win mask is immediately adjacent to the replacement Win-up.
                    if (decision.MaskMenu && modifiers.Alt) SendAltMenuMask();
                    if (decision.Accepted) QueueWheel(decision.Gesture, delta > 0, policy);
                    return 1;
                }
            }
            catch (Exception) { /* never let a hook exception reach Windows */ }
        }
        return HotkeyNativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private nint KeyboardHookProc(int nCode, nint wParam, nint lParam)
    {
        long callbackStarted = _inputTraceEnabled ? Stopwatch.GetTimestamp() : 0;
        Volatile.Write(ref _lastKeyboardCallbackTick, Environment.TickCount64);
        bool swallow = false;
        try
        {
            if (nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN || wParam == WM_KEYUP || wParam == WM_SYSKEYUP))
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
                bool freshDown = down && !_repeatGate.IsDown((int)info.VirtualKey);
                _repeatGate.Observe(info.VirtualKey, down);
                var observed = _keyboard.Observe((int)info.VirtualKey, down, info.ExtraInfo, info.ScanCode, (info.Flags & 1) != 0);
                var expansionModifiers = _keyboard.Modifiers;
                if (freshDown && !observed.OwnInput) LogDesktopChordFromHook(info.VirtualKey, expansionModifiers);
                // Record shortcut chords only, never ordinary typing, scan codes or translated text.
                if (down && !observed.OwnInput && !KeyChord.IsModifier(info.VirtualKey) && _diagnostics?.Enabled == true)
                {
                    uint diagnosticMods = (expansionModifiers.Win ? 8u : 0) | (expansionModifiers.Alt ? 1u : 0) |
                        (expansionModifiers.Control ? 2u : 0) | (expansionModifiers.Shift ? 4u : 0);
                    var candidate = _bindings.FirstOrDefault(b => b.VirtualKey == info.VirtualKey && b.Modifiers == diagnosticMods);
                    if (ShortcutSkip.RecordKey(info.VirtualKey, diagnosticMods, candidate is not null))
                    {
                        var reason = ShortcutSkip.Host(_sessionBlocked, _gameMode && (candidate is null || !GameModeRules.Retained(candidate.Id)),
                            candidate is null || Volatile.Read(ref _policy).Enabled(candidate.Id));
                        _diagnostics.Record(reason, info.VirtualKey, diagnosticMods, candidate?.Id ?? "no-match");
                    }
                }
                Volatile.Read(ref _textExpansion)?.Buffer((int)info.VirtualKey, down, expansionModifiers.Shift,
                    (info.Flags & 0x10) != 0 || _gameMode || _sessionBlocked || _actions.IsPaused ||
                    expansionModifiers.Control || expansionModifiers.Alt || expansionModifiers.Win || Volatile.Read(ref _stopping) != 0);
                bool boundary = _boundaryHeld.Observe(info.VirtualKey, down);
                if (boundary || GameModeRules.PassHooks(_gameMode, _paletteWindowsKey))
                    return HotkeyNativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
                if (!observed.OwnInput && Volatile.Read(ref _stopping) == 0)
                {
                    int version = Volatile.Read(ref _windowsKeyVersion);
                    if (version != _seenWindowsKeyVersion) { _loneWindows.Reset(); _seenWindowsKeyVersion = version; }
                    var modifiers = _keyboard.Modifiers;
                    bool loneSetting = Volatile.Read(ref _paletteWindowsKey);
                    bool lonePolicy = Volatile.Read(ref _policy).Enabled(HotkeyCatalog.PaletteId);
                    bool lonePaused = !_gameMode && _actions.IsPaused;
                    bool loneEnabled = loneSetting && _hook != 0 && _keyboardHook != 0 && _palette is not null &&
                        !lonePaused && !_sessionBlocked && lonePolicy;
                    bool loneCandidate = _loneWindows.IsCandidate;
                    bool isWinKey = info.VirtualKey is 0x5B or 0x5C;
                    // Native sampling happens only on Win-down (a slow repeat included), never for typing:
                    // it drops held/mouse entries whose key-up the hook never saw before deciding.
                    Func<int, bool>? lonePhysical = down && isWinKey ? IsDownFunc : null;
                    var loneDecision = _loneWindows.ObserveDecision((int)info.VirtualKey, down, Environment.TickCount64, loneEnabled,
                        modifiers.Alt || modifiers.Control || modifiers.Shift, injected: (info.Flags & 0x10) != 0, physical: lonePhysical);
                    bool loneTap = loneDecision.Tap;
                    int callbackMicroseconds = ElapsedMicroseconds(callbackStarted);
                    if (loneTap)
                    {
                        var masked = WinKeyRelease.Process((ushort)info.VirtualKey, true, false, SendKeys);
                        swallow = masked.Swallow;
                        if (masked.Swallow) _palette?.Invoke(); // only open when Start suppression succeeded
                    }
                    if (_inputTraceEnabled && (isWinKey || loneCandidate))
                        TraceWinInput($"lone-win key=0x{info.VirtualKey:X2} down={down} reason={loneDecision.Reason} reconciled={loneDecision.Reconciled} " +
                            $"holdMs={loneDecision.HeldMilliseconds} callbackUs={callbackMicroseconds} enabled={loneEnabled} setting={loneSetting} " +
                            $"mouseHook={_hook != 0} keyboardHook={_keyboardHook != 0} callback={_palette is not null} paused={lonePaused} " +
                            $"sessionBlocked={_sessionBlocked} policy={lonePolicy} candidateBefore={loneCandidate} candidate={_loneWindows.IsCandidate} " +
                            $"held={_loneWindows.HeldCount} mouseDown={_loneWindows.MouseDown} tap={loneTap} masked.Swallow={swallow} " +
                            $"injected={(info.Flags & 0x10) != 0} modifiers={modifiers}");
                    // One line per decision that will forward the Win-up (Start opens): the reason must be obvious.
                    if (_inputTraceEnabled && isWinKey && !down && !swallow && loneSetting)
                        TraceWinInput($"lone-win-fail-open key=0x{info.VirtualKey:X2} reason={loneDecision.Reason} holdMs={loneDecision.HeldMilliseconds} " +
                            $"mask={(loneTap ? "failed" : "not-attempted")} enabled={loneEnabled} setting={loneSetting} paused={lonePaused} " +
                            $"sessionBlocked={_sessionBlocked} policy={lonePolicy} mouseHook={_hook != 0} keyboardHook={_keyboardHook != 0} " +
                            $"callback={_palette is not null} candidateBefore={loneCandidate} candidate={_loneWindows.IsCandidate} " +
                            $"held={_loneWindows.HeldCount} mouseDown={_loneWindows.MouseDown} callbackUs={callbackMicroseconds} " +
                            $"injected={(info.Flags & 0x10) != 0} modifiers={modifiers}");
                    uint mods = (modifiers.Win ? 8u : 0) | (modifiers.Alt ? 1u : 0) | (modifiers.Control ? 2u : 0) | (modifiers.Shift ? 4u : 0);
                    HotkeyBinding? matched = null;
                    if (down && !KeyChord.IsModifier(info.VirtualKey))
                        foreach (int id in _registered.NativeIds)
                            if (_registered.TryGet(id, out var binding) && binding.VirtualKey == info.VirtualKey && binding.Modifiers == mods)
                            { matched = binding; break; }
                    var owned = _gameMode ? default : _inputOwnership.Observe(info.VirtualKey, down, Environment.TickCount64, matched);
                    swallow |= owned.Swallow;
                    if ((owned.Swallow || owned.Armed) && _inputTraceEnabled) TraceWinInput($"paired-trigger key=0x{info.VirtualKey:X2} down={down} swallowed={owned.Swallow}");
                    if (owned.Armed)
                    {
                        _keyboard.AcceptWinGesture();
                        if (modifiers.Alt) SendAltMenuMask();
                    }
                    // Modifier downs were forwarded: forwarding their balanced ups is essential.
                    // An adjacent vkE8 mask prevents Alt-up opening the previous application's menu.
                    if (_inputOwnership.TakeAltMask(info.VirtualKey, down, Environment.TickCount64)) SendAltMenuMask();
                }
                if (!_gameMode && QuickLookTrigger.IsCandidate((int)info.VirtualKey))
                {
                    var quickLook = Volatile.Read(ref _quickLook);
                    if (down && quickLook?.Enabled == true) _keyboard.ReconcileStale(IsDown);
                    // Key-up pairing is evaluated even after disabling/focus loss. Only candidate downs
                    // need native context, so ordinary typing has no extra native calls.
                    var context = down && quickLook?.Enabled == true
                        ? QuickLookNative.Context(quickLook, _keyboard.Modifiers) : default;
                    var decision = _quickLookTrigger.Observe((int)info.VirtualKey, down,
                        observed.OwnInput, context);
                    swallow |= decision.Swallow;
                    if (down && quickLook?.Enabled == true && !observed.OwnInput && _inputTraceEnabled)
                        TraceWinInput($"quicklook key=0x{info.VirtualKey:X2} command={decision.Command} swallowed={decision.Swallow} " +
                            $"foreground={context.ForegroundClass} focus={context.FocusClass} shellView={context.UnderShellView} ime={context.ImeComposing} injected={(info.Flags & 0x10) != 0} modifiers={context.Modifiers}");
                    if (decision.Command != QuickLookCommand.None) quickLook?.Post(decision.Command, context.Foreground);
                }
                if (!observed.OwnInput)
                {
                    _wheel.ObserveWin(_keyboard.Modifiers.Win);
                    _wheel.ObserveAlt(_keyboard.Modifiers.Alt);
                    if (!_gameMode && observed.WinKeyUp && !swallow)
                    {
                        var result = WinKeyRelease.Process((ushort)info.VirtualKey, observed.GestureAccepted,
                            Volatile.Read(ref _stopping) != 0, SendKeys);
                        // Set before any diagnostics/queue work. No later exception can accidentally
                        // lose the successful replacement decision; failed injection forwards original up.
                        swallow = result.Swallow;
                        if (_inputTraceEnabled) TraceWinInput($"hold={observed.HoldId} key=0x{info.VirtualKey:X2} accepted={observed.GestureAccepted} repeats={observed.Repeats} " +
                            $"upSwallowed={swallow} maskInjected={result.MaskInjected} SendInput={result.Inserted}/3 attempted={result.Attempted} " +
                            $"cleanup={result.CleanupInserted} failed={result.Failed} stopping={Volatile.Read(ref _stopping) != 0}");
                    }
                    if (observed.ResetSearch) Enqueue(() => _actions.Search.Reset());
                }
            }
        }
        catch (Exception) { /* fail open, unless a complete replacement was already inserted; never throw into Windows */ }
        return swallow ? 1 : HotkeyNativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private FlowDesk.Core.Palette.TextExpansionBuffer? _textExpansion;
    internal void SetTextExpansion(FlowDesk.Core.Palette.TextExpansionBuffer? buffer) => Volatile.Write(ref _textExpansion, buffer);
    private void QueueWheel(WheelGesture gesture, bool up, ShortcutPolicy policy) => Enqueue(() =>
    {
        if (_sessionBlocked || Volatile.Read(ref _gameMode) || !policy.IsCurrent(Volatile.Read(ref _policy)) || !policy.AllowsWheel(gesture, Volatile.Read(ref _desktopBindingsAvailable))) return;
        _diagnosticBinding = null;
        switch (gesture)
        {
            case WheelGesture.Resize:
                _actions.ResizeTouchingWindowsTogether = Volatile.Read(ref _resizeTogether);
                _actions.ResizeWindow(up, _cts.Token); break;
            case WheelGesture.Desktop: _actions.DesktopWheel(up, false, _cts.Token); break;
            case WheelGesture.MoveDesktop: _actions.DesktopWheel(up, true, _cts.Token); break;
            case WheelGesture.Search:
                if (!_actions.IsPaused && !_cts.IsCancellationRequested) _actions.Search.Wheel(up);
                break;
        }
    });

    private static bool IsDown(int virtualKey) => (HotkeyNativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    private static readonly Func<int, bool> IsDownFunc = IsDown; // cached: no delegate allocation per Win-down

    private void OnSessionChange(uint reason)
    {
        _boundaryHeld.Seed(IsDown); // lost key-ups on lock/disconnect must not strand a retained shortcut
        _repeatGate.Reset();
        _inputOwnership.Reset();
        _loneWindows.Reset();
        if (reason is 2 or 4 or 6 or 7) { _sessionBlocked = true; Interlocked.Increment(ref _resizeDragVersion); _hotCorners?.SetSessionBlocked(true); }
        else if (reason is 1 or 3 or 5 or 8 or 0xF) { _sessionBlocked = false; _hotCorners?.SetSessionBlocked(false); }
        // Resume/unlock: a hook dropped while the session was away is already stale here.
        if (reason is 1 or 3 or 5 or 8 or 0xF) CheckHookHealth();
        if (Volatile.Read(ref _stopping) != 0 || !_keyboard.ReseedForSessionChange(reason, IsDown)) return;
        // A session boundary starts fresh bookkeeping, even if the snapshot still includes Win.
        _wheel.ObserveWin(false);
        _wheel.ObserveAlt(false);
        Enqueue(() => _actions.Search.Reset());
        if (_inputTraceEnabled) TraceWinInput($"resync=session reason=0x{reason:X} modifiers={_keyboard.Modifiers}");
    }

    private static void SendAltMenuMask()
    {
        SendKeys([new(VkUnassigned, false), new(VkUnassigned, true)]);
    }

    private static uint SendKeys(ShortcutKeyStroke[] keys)
    {
        var inputs = new INPUT[keys.Length];
        for (int i = 0; i < keys.Length; i++)
            inputs[i] = new INPUT { Type = INPUT_KEYBOARD, Data = new INPUTUNION { Keyboard = new KEYBDINPUT {
                VirtualKey = keys[i].VirtualKey, ExtraInfo = keys[i].ExtraInfo,
                Flags = (keys[i].KeyUp ? KEYEVENTF_KEYUP : 0) | (keys[i].Extended ? KEYEVENTF_EXTENDEDKEY : 0),
            } } };
        return HotkeyNativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static bool IsDesktopBindingId(string? id) =>
        id is not null && (id.StartsWith("desktop-switch-", StringComparison.Ordinal) || id.StartsWith("desktop-move-", StringComparison.Ordinal));

    private static string ForegroundClass()
    {
        nint foreground = QuickLookNative.GetForegroundWindow();
        return foreground == 0 ? "none" : QuickLookNative.ClassName(foreground);
    }

    private static string DesktopLogToken(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "none";
        return value.Length <= 96 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':') ? value : "redacted";
    }

    // Always-on, fixed-schema line per Alt+digit press observed by the hook (queued off the hook thread).
    private void LogDesktopChordFromHook(uint virtualKey, ShortcutModifiers modifiers)
    {
        if (!modifiers.Alt) return;
        uint mods = (modifiers.Win ? 8u : 0) | (modifiers.Alt ? 1u : 0) | (modifiers.Control ? 2u : 0) | (modifiers.Shift ? 4u : 0);
        HotkeyBinding? binding = null;
        foreach (var candidate in _bindings)
            if (candidate.IsDesktop && candidate.VirtualKey == virtualKey && candidate.Modifiers == mods) { binding = candidate; break; }
        if (binding is null) return;
        _hookSeenDesktopId = binding.Id;
        _hookSeenDesktopTick = Environment.TickCount64;
        LogDesktopHotkey("hook", binding.Id, "hook-seen");
    }

    private void LogDesktopNative(HotkeyBinding binding, string outcome, string? foregroundClass = null)
    {
        if (binding.IsDesktop) LogDesktopHotkey("native", binding.Id, outcome, foregroundClass);
    }

    private void LogDesktopHotkey(string path, string bindingId, string outcome, string? foregroundClass = null)
    {
        string? file = _desktopHotkeyLog;
        if (string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file)) return;
        try
        {
            var status = Volatile.Read(ref _bindingStatus);
            bool enabled = Volatile.Read(ref _policy).Enabled(bindingId);
            bool hookSeen = path == "hook" || (_hookSeenDesktopId == bindingId && Environment.TickCount64 - _hookSeenDesktopTick <= 1000);
            string line = $"{DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)} event=desktop-hotkey path={path} binding={DesktopLogToken(bindingId)} enabled={(enabled ? "yes" : "no")} registered={(status.Registered.Contains(bindingId) ? "yes" : "no")} conflict={(status.Conflicts.Contains(bindingId) ? "yes" : "no")} hook={(_keyboardHook != 0 ? "yes" : "no")} hookSeen={(hookSeen ? "yes" : "no")} foreground={DesktopLogToken(foregroundClass ?? ForegroundClass())} desktopsReady={(Volatile.Read(ref _desktopBindingsAvailable) ? "yes" : "no")} desktopsNow={(_desktops?.IsAvailable == true ? "yes" : "no")} sessionBlocked={(_sessionBlocked ? "yes" : "no")} gameMode={(_gameMode ? "yes" : "no")} outcome={DesktopLogToken(outcome)}{Environment.NewLine}";
            ThreadPool.QueueUserWorkItem(_ => AppendDesktopHotkeyLog(file, line));
        }
        catch (Exception) { /* diagnostics must never affect input */ }
    }

    private static void AppendDesktopHotkeyLog(string file, string line)
    {
        try
        {
            lock (DesktopHotkeyLogGate)
            {
                string? directory = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(file) && new FileInfo(file).Length > 1_048_576)
                    File.Move(file, file + ".1", overwrite: true);
                File.AppendAllText(file, line, new UTF8Encoding(false));
            }
        }
        catch (Exception) { /* diagnostics must never affect input */ }
    }

    /// <summary>Release-enabled opt-in trace (FLOWDESK_HOTKEY_DIAGNOSTICS_LOG). Callers gate on
    /// <see cref="_inputTraceEnabled"/> so nothing is allocated unless the variable is set.</summary>
    private void TraceWinInput(string detail)
    {
        string? file = _inputDiagnosticLog;
        if (string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file)) return;
        string path = file;
        try
        {
            string line = $"{DateTimeOffset.UtcNow:O} host={_inputDiagnosticHost} seq={Interlocked.Increment(ref _inputDiagnosticSequence)} {detail}{Environment.NewLine}";
            // Never do file I/O or take a file lock on the hook thread. Out-of-order writes retain seq.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { lock (InputDiagnosticFileGate) File.AppendAllText(path, line); }
                catch (Exception) { /* optional diagnostics cannot affect input */ }
            });
        }
        catch (Exception) { }
    }

    // Callback duration for the trace; Stopwatch is faster and finer than TickCount64 here.
    private static int ElapsedMicroseconds(long started)
    {
        if (started == 0) return 0;
        long elapsed = Stopwatch.GetTimestamp() - started;
        return elapsed <= 0 ? 0 : (int)Math.Min(int.MaxValue, elapsed * 1_000_000L / Stopwatch.Frequency);
    }

    private static void EnsureWindowClass()
    {
        if (_classRegistered) return;
        var wndClass = new WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProc),
            hInstance = HotkeyNativeMethods.GetModuleHandleW(null),
            lpszClassName = WindowClassName,
        };
        if (HotkeyNativeMethods.RegisterClassW(ref wndClass) == 0 &&
            Marshal.GetLastWin32Error() != ERROR_CLASS_ALREADY_EXISTS)
        {
            throw new InvalidOperationException("The window shortcut class could not be registered.");
        }
        _classRegistered = true;
    }

    private static nint WndProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (message == WM_CONFIGURE_BINDINGS && _current is { } bindingHost)
        { try { bindingHost.ApplyBindingChange(); } catch (Exception) { } return 0; }
        if (message == WM_CONFIGURE_HOTCORNERS && _current is { } cornerHost)
        { try { cornerHost.ApplyHotCornerHookChange(); } catch (Exception) { } return 0; }
        if (message == WM_CONFIGURE_WINDOWS_KEY && _current is { } windowsKeyHost)
        { try { windowsKeyHost.ApplyWindowsKeyHookChange(); } catch (Exception) { } return 0; }
        if (message == WM_CONFIGURE_EDGE_RESIZE && _current is { } resizeHost)
        { try { resizeHost.ConfigureResizeDragHook(); } catch (Exception) { } return 0; }
        if (message == WM_TIMER && wParam == (nint)HookHealthTimerId && _current is { } healthHost)
        { try { healthHost.CheckHookHealth(); } catch (Exception) { /* never cross a native callback */ } return 0; }
        if (message == WM_WTSSESSION_CHANGE && _current is { } sessionHost)
        {
            try { sessionHost.OnSessionChange((uint)wParam); } catch (Exception) { /* never cross a native callback */ }
            return 0;
        }
        if (message == WM_HOTKEY && _current is { } host)
        {
            try { host.OnHotkey((int)wParam); } catch (Exception) { /* never cross a native callback */ }
            return 0;
        }
        return HotkeyNativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        try { StopAsync().GetAwaiter().GetResult(); } catch (Exception) { }
        _multiPress.FiredWithContext -= OnMultiPressFired;
        _queue.Dispose();
        _cts.Dispose();
    }

    private delegate nint WndProcDelegate(nint hwnd, uint message, nint wParam, nint lParam);
    private delegate nint HookProc(int nCode, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public POINT Point;
        // Windows keeps a trailing DWORD here (lPrivate); it shares the struct's final padding on
        // x64. Declaring it keeps the size at 48 bytes and the layout identical to the SDK header.
        public uint LPrivate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint VirtualKey, ScanCode, Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSW
    {
        public uint Style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public INPUTUNION Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
        [FieldOffset(0)] public KEYBDINPUT Keyboard;
        [FieldOffset(0)] public HARDWAREINPUT Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx, Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint Message;
        public ushort ParamL;
        public ushort ParamH;
    }

    private static class HotkeyNativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WTSRegisterSessionNotification(nint hwnd, uint flags);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool WTSUnRegisterSessionNotification(nint hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern ushort RegisterClassW(ref WNDCLASSW wndClass);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
        [DllImport("user32.dll")] public static extern bool DestroyWindow(nint hwnd);
        [DllImport("user32.dll")] public static extern nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);
        [DllImport("user32.dll")] public static extern int GetMessageW(out MSG message, nint hwnd, uint filterMin, uint filterMax);
        [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG message, nint hwnd, uint filterMin, uint filterMax, uint remove);
        [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG message);
        [DllImport("user32.dll")] public static extern nint DispatchMessageW(ref MSG message);
        [DllImport("user32.dll")] public static extern bool PostThreadMessageW(uint threadId, uint message, nint wParam, nint lParam);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UnregisterHotKey(nint hwnd, int id);
        [DllImport("user32.dll")] public static extern nint SetWindowsHookExW(int hook, HookProc callback, nint module, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")] public static extern nuint SetTimer(nint hwnd, nuint timerId, uint interval, nint callback);
        [DllImport("user32.dll")] public static extern bool KillTimer(nint hwnd, nuint timerId);
        [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int virtualKey);
        [DllImport("user32.dll")] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);
    }
}
