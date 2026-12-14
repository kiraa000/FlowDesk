namespace FlowDesk.App.Services;

/// <summary>What the pending workspace-open focus request should do next.</summary>
public enum FocusReturnDecision { Cancel, WaitForForeground, Focus }

/// <summary>Prefer the invoker, then stop at the first usable control in its own card.</summary>
public static class FocusReturnPolicy
{
    public static bool TryRestore<T>(IEnumerable<T> candidates, Func<T, bool> tryFocus)
    {
        foreach (var candidate in candidates)
            if (tryFocus(candidate)) return true;
        return false;
    }

    /// <summary>
    /// True only when focus is on an enabled control other than the one WinUI displaced it to
    /// (e.g. the NavigationView pane toggle when PageFrame was disabled).
    /// </summary>
    public static bool IsUserMoved(object? focusedOtherControl, object? displacedFocus) =>
        focusedOtherControl is not null && !ReferenceEquals(focusedOtherControl, displacedFocus);

    /// <summary>
    /// After a workspace open: focus when the list is still showing, idle, the main window is in front
    /// and the user did not move focus to another control. Not foreground waits for the next activation;
    /// everything else cancels the request.
    /// </summary>
    public static FocusReturnDecision Decide(bool pageLoaded, bool pageIsCurrent, bool busy, bool foreground, bool movedToAnotherControl)
    {
        if (!pageLoaded || !pageIsCurrent || busy || movedToAnotherControl) return FocusReturnDecision.Cancel;
        return foreground ? FocusReturnDecision.Focus : FocusReturnDecision.WaitForForeground;
    }
}
