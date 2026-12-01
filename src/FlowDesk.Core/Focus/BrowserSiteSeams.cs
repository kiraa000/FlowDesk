using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Focus;

/// <summary>The window the user is working in. Null when it cannot be identified.</summary>
public interface IFocusForeground
{
    WindowInfo? GetForegroundWindow();
}

/// <summary>Why an address bar read produced no URL. Only used for diagnostics, never for behaviour.</summary>
public enum BrowserReadStatus { Ok, Timeout, Error }

/// <summary>An address bar read. Editing means the address edit has keyboard focus (the user is typing).</summary>
public readonly record struct BrowserTab(string? Url, bool Editing, BrowserReadStatus Status = BrowserReadStatus.Ok,
    string? ErrorType = null);

/// <summary>
/// Reads the active tab address of a browser window through UI Automation. Implementations must be safe
/// to call from a worker thread, return an empty result when the address cannot be read, and give up quickly.
/// </summary>
public interface IBrowserTabReader
{
    BrowserTab ReadActiveTab(long windowHandle);
}

/// <summary>Sends Ctrl+W to the foreground window. Only called after the foreground and URL were checked.</summary>
public interface IFocusInput
{
    /// <summary>False while Shift/Alt/Win is held, so Ctrl+W cannot become another shortcut.</summary>
    bool CanSendCloseTab();

    void SendCtrlW();
}

/// <summary>Raised when a blocked website tab was closed (or asked to close). Never contains the URL.</summary>
public sealed record SiteBlockedEvent(string Domain, bool CanAllowTemporarily);

/// <summary>One finished focus session, recorded for the history page. Times are local when recorded.</summary>
public sealed record FocusSessionSummary(DateTimeOffset StartedAt, DateTimeOffset EndedAt, int PlannedMinutes,
    int FocusedMinutes, bool EndedOnTime, int BlockedAttempts);
