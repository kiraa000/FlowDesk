using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

public sealed class WorkspaceItemFactoryTests
{
    private static AppChoice Choice(WorkspaceItem item) => new("choice", item);

    [Fact]
    public void Adds_a_new_identity_and_clears_the_saved_window_without_mutating_the_choice()
    {
        var original = new WorkspaceItem { Kind = ItemKind.App, Name = "Editor",
            App = new() { ExePath = @"D:\Apps\editor.exe" }, Window = new() { MonitorStableId = "m1" } };
        var added = WorkspaceItemFactory.FromChoice(Choice(original));
        Assert.NotEqual(original.Id, added.Id);
        Assert.Null(added.Window);
        Assert.Equal("Editor", added.Name);
        Assert.Equal("m1", original.Window!.MonitorStableId);
    }

    [Fact]
    public void Chromium_app_opens_a_blank_new_window_and_forgets_last_tabs()
    {
        var added = WorkspaceItemFactory.FromChoice(Choice(new WorkspaceItem { Kind = ItemKind.App,
            Name = "Chrome", ReopenLastTabs = true, App = new() { ExePath = @"D:\Apps\chrome.exe" } }));
        Assert.False(added.ReopenLastTabs);
        Assert.EndsWith("--new-window about:blank", added.App!.Arguments);
    }

    [Fact]
    public void Firefox_uses_its_own_new_window_flag()
    {
        var added = WorkspaceItemFactory.FromChoice(Choice(new WorkspaceItem { Kind = ItemKind.App,
            Name = "Firefox", App = new() { ExePath = @"D:\Apps\firefox.exe" } }));
        Assert.EndsWith(" -new-window about:blank", added.App!.Arguments);
    }

    [Fact]
    public void Non_browser_app_keeps_its_arguments()
    {
        var added = WorkspaceItemFactory.FromChoice(Choice(new WorkspaceItem { Kind = ItemKind.App,
            Name = "Editor", App = new() { ExePath = @"D:\Apps\editor.exe", Arguments = "--profile Work" } }));
        Assert.Equal("--profile Work", added.App!.Arguments);
    }
}
