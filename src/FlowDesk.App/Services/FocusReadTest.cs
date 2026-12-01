using System.Diagnostics;
using FlowDesk.Core.Focus;

namespace FlowDesk.App.Services;

/// <summary>
/// Debug/opt-in self check for the UI Automation address reader:
/// FlowDesk.App.exe --focus-read-test &lt;hwnd&gt; with FLOWDESK_FOCUS_DIAGNOSTICS_LOG set.
/// Writes found/editing/ms/stage only (never the URL) and exits.
/// </summary>
internal static class FocusReadTest
{
    internal static bool TryRun(string[] args)
    {
        if (!FocusSiteDiagnostics.Enabled || args.Length < 3 ||
            !string.Equals(args[1], "--focus-read-test", StringComparison.OrdinalIgnoreCase) ||
            !long.TryParse(args[2], out long hwnd)) return false;

        long started = Stopwatch.GetTimestamp();
        var tab = new UiaAddressBarReader().Read(hwnd);
        long ms = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        string stage = tab.Status switch
        {
            BrowserReadStatus.Timeout => "read-timeout",
            BrowserReadStatus.Error => "read-error " + (tab.ErrorType ?? "Exception"),
            _ when tab.Url is null => "read-null",
            _ when tab.Editing => "editing",
            _ => "found",
        };
        FocusSiteDiagnostics.Write($"focus-read-test found={tab.Url is not null} editing={tab.Editing} ms={ms} stage={stage}");
        Environment.Exit(0);
        return true;
    }
}
