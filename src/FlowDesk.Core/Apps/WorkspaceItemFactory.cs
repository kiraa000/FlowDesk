using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.Core.Apps;

/// <summary>
/// The add rules shared by "Add app", the zone picker and the drag/search panel: clone the choice,
/// give it a new identity, clear any saved window, and make a browser open a new blank window.
/// </summary>
public static class WorkspaceItemFactory
{
    public static WorkspaceItem FromChoice(AppChoice choice) => FromItem(choice.Item);

    public static WorkspaceItem FromItem(WorkspaceItem source)
    {
        var added = source.Clone();
        added.Id = WorkspaceItem.NewId();
        added.Window = null;
        if (ShellLauncher.IsBrowser(added.App?.ExePath))
        {
            added.ReopenLastTabs = false;
            added.App!.Arguments = (BrowserSession.ProfileArgs(added.App.ExePath, added.App.Arguments) ?? "")
                + (AppKeys.ExeName(added.App.ExePath) == "firefox" ? " -new-window about:blank" : " --new-window about:blank");
        }
        return added;
    }
}
