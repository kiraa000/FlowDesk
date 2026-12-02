using FlowDesk.Core.Model;

namespace FlowDesk.Core.Windows;

/// <summary>A top-level window as FlowDesk sees it. Handles are stored as long so tests can fake them.</summary>
public sealed record WindowInfo
{
    public required long Handle { get; init; }
    /// <summary>Process that owns the content (for UWP frames: the app inside the frame, not ApplicationFrameHost).</summary>
    public required int ProcessId { get; init; }
    public required string ExePath { get; init; }
    public string? Aumid { get; init; }
    /// <summary>Arguments the process was started with (null if unreadable).</summary>
    public string? Arguments { get; init; }
    public required string Title { get; init; }
    public required string ClassName { get; init; }
    /// <summary>Outer rect of the window in its normal (restored) state.</summary>
    public required PixelRect NormalRect { get; init; }
    public required WindowShow Show { get; init; }
    public string MonitorDevice { get; init; } = "";
    /// <summary>True for a UWP frame whose app could not be identified (app suspended).</summary>
    public bool Unresolved { get; init; }
    public int? DesktopIndex { get; init; }
    public Guid? DesktopId { get; init; }
    public bool? IsOnCurrentDesktop { get; init; }
    /// <summary>DWM cloak flags; -1 means unavailable. Unknown is not proof of an uncloaked window.</summary>
    public int CloakReason { get; init; }
    /// <summary>
    /// The HWND is alive but not visible: a tray app (Discord, Slack, ...) closed its window with X and keeps
    /// running. Only <see cref="IWindowSystem.Get"/> returns such windows; the app window lists never do.
    /// </summary>
    public bool IsHidden { get; init; }
    /// <summary>A minimized window that goes back to maximized when restored (WPF_RESTORETOMAXIMIZED).</summary>
    public bool RestoresMaximized { get; init; }

    public string AppKey => AppKeys.For(ExePath, Aumid);
    public string ExeName => AppKeys.ExeName(ExePath);
}

public sealed record MonitorInfo(string Device, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary, int Dpi,
    string FriendlyName = "", string StableId = "", bool IsInternal = false);

public enum PlaceOutcome { Ok, WindowGone, AccessDenied, Failed }

/// <summary>
/// Everything the restorer, capture and focus watcher need from the OS. The real
/// implementation is <see cref="Win32WindowSystem"/>; tests use a fake.
/// </summary>
public interface IWindowSystem
{
    /// <summary>Alt-Tab-style app windows on the current virtual desktop, front to back.</summary>
    IReadOnlyList<WindowInfo> GetAppWindows();
    /// <summary>Capturable windows on all desktops; legacy fake/backends can retain current-only behavior.</summary>
    IReadOnlyList<WindowInfo> GetAllAppWindows() => GetAppWindows();
    WindowInfo? Get(long handle);
    bool IsAlive(long handle);
    IReadOnlyList<MonitorInfo> GetMonitors();
    /// <summary>Moves/resizes the window to <paramref name="normalRect"/> (outer rect) and applies the show state.</summary>
    PlaceOutcome Place(long handle, PixelRect normalRect, WindowShow show);
    /// <summary>Placement that must never fall back to an activating show command.</summary>
    PlaceOutcome PlaceNoActivate(long handle, PixelRect normalRect, WindowShow show) => Place(handle, normalRect, show);
    /// <summary>
    /// Difference between the outer rect and the visible frame (invisible resize borders on Windows 10/11),
    /// as (left, top, right, bottom) amounts to ADD to a visible rect to get the outer rect.
    /// </summary>
    (int L, int T, int R, int B) GetInvisibleBorders(long handle);
    void BringToFront(long handle);
    bool Activate(long handle);
    void Close(long handle);
    /// <summary>Minimizes without activating the window (SW_SHOWMINNOACTIVE).</summary>
    void Minimize(long handle);
    /// <summary>
    /// Undoes a <see cref="Minimize"/> without activating the window. A window that is hidden by now (an app that
    /// went to the tray) is restored and hidden again, so the app's own "show" later brings back a normal window.
    /// Does nothing when the window is gone or no longer minimized.
    /// </summary>
    void UnMinimize(long handle) { }
    /// <summary>
    /// Tray apps (Discord, Slack, ...) keep a running process with a HIDDEN main window; a second launch may only
    /// signal that process, which does not always show it. Shows (without activating) the largest hidden,
    /// captioned, unowned top-level window of a process named <paramref name="exeName"/>. True when one was shown.
    /// </summary>
    bool ShowHiddenAppWindow(string exeName) => false;
    /// <summary>
    /// Shows this hidden window without activating it (a bound tray app window that the user closed with X).
    /// True when it is visible afterwards. Placement alone (SetWindowPos) never shows a hidden window.
    /// </summary>
    bool ShowNoActivate(long handle) => false;
    int OwnProcessId { get; }
}
