namespace FlowDesk.App.Tests;

/// <summary>Source-level checks for the fixes in TASK-200 that need WinUI to run.</summary>
public sealed class Task200WiringTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Reopen_last_tabs_toggle_is_in_the_editor_details_for_browser_items_only()
    {
        var editor = Source("Views", "WorkspaceEditor.xaml.cs");
        int start = editor.IndexOf("private void AddDetails", StringComparison.Ordinal);
        Assert.True(start >= 0, "AddDetails not found");
        var details = editor[start..editor.IndexOf("private void RenderTray", start, StringComparison.Ordinal)];
        Assert.Contains("BrowserRestoreHelp.IsBrowserItem(item)", details);
        Assert.Contains("Reopen my last tabs", details);
        Assert.Contains("ReopenLastTabs", details);
        Assert.Contains("Save();", details);

        var ui = Source("Services", "UserInteraction.cs");
        int edit = ui.IndexOf("public async Task<WorkspaceItem?> EditItemAsync", StringComparison.Ordinal);
        Assert.True(edit >= 0, "EditItemAsync not found");
        var editBody = ui[edit..ui.IndexOf("public async Task ShowReportAsync", edit, StringComparison.Ordinal)];
        Assert.Contains("BrowserRestoreHelp.IsBrowserItem(item)", editBody);
        Assert.Contains("ReopenLastTabs", editBody);
    }

    [Fact]
    public void Dialogs_focus_close_after_the_content_loaded_not_from_opened()
    {
        var helper = Source("Services", "DialogFocusReturn.cs");
        Assert.Contains("content.Loaded += (_, _) => content.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low", helper);
        var advanced = Source("Services", "AdvancedDialogs.cs");
        Assert.Contains("DialogFocusReturn.FocusCloseButtonOnLoad(dialog, content);", advanced);
        Assert.DoesNotContain("dialog.Opened", advanced);
    }

    [Fact]
    public void Arrange_dialog_shows_its_title_once()
    {
        var view = Source("Views", "ArrangeWindowsView.xaml");
        Assert.DoesNotContain("Text=\"Arrange open windows\"", view);
        Assert.Contains("Dialog(\"Arrange open windows\"", Source("Services", "UserInteraction.cs"));
    }

    [Fact]
    public void Arrange_open_windows_uses_the_shared_dialog_guard_theme_and_reports_status()
    {
        var ui = Source("Services", "UserInteraction.cs");
        int start = ui.IndexOf("public async Task<string?> ShowArrangeWindowsAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "ShowArrangeWindowsAsync not found");
        var body = ui[start..ui.IndexOf("public async Task<bool> ConfirmAsync", start, StringComparison.Ordinal)];
        Assert.Contains("if (!TryBeginDialog())", body);
        Assert.Contains("Dialog(\"Arrange open windows\"", body);
        Assert.Contains("new ArrangeWindowsView()", body);
        Assert.Contains("DialogFocusReturn.FocusCloseButtonOnLoad(dialog, view);", body);
        Assert.Contains("finally { EndDialog(); }", body);
        Assert.Contains("new CrashLog().TryWrite(CrashSource.UiThread, ex)", body);
        Assert.Contains("Task<string?> ShowArrangeWindowsAsync();", Source("Services", "IUserInteraction.cs"));
        var main = Source("MainWindow.xaml.cs");
        int arrange = main.IndexOf("App.ViewModels.Workspaces.ArrangeWindows = async () =>", StringComparison.Ordinal);
        Assert.True(arrange >= 0, "ArrangeWindows wiring not found");
        var handler = main[arrange..main.IndexOf("TrayGameMode.Command", arrange, StringComparison.Ordinal)];
        Assert.Contains("ShowArrangeWindowsAsync()", handler);
        Assert.Contains("ShowStatus(", handler);
        Assert.DoesNotContain("new ContentDialog", handler);
    }

    [Fact]
    public void Workspace_open_focus_waits_for_busy_and_respects_page_control_and_foreground()
    {
        var page = Source("Views", "WorkspacesPage.xaml.cs");
        Assert.DoesNotContain("++attempts < 5", page);
        Assert.Contains("nameof(AppViewModels.IsBusy)", page);
        Assert.Contains("App.ViewModels.PropertyChanged +=", page);
        Assert.Contains("App.ViewModels.PropertyChanged -=", page);
        Assert.Contains("Unloaded +=", page);
        Assert.Contains("GetForegroundWindow()", page);
        Assert.Contains("IsWorkspacesPageOpen", page);
        Assert.Contains("FocusManager.GetFocusedElement(XamlRoot)", page);
        Assert.Contains("ReferenceEquals(button.Command, workspace.OpenCommand)", page);
        Assert.DoesNotContain("Content = \"Open\"", page);
        Assert.Contains("FocusReturnPolicy.Decide(", page);
        Assert.Contains("FocusReturnPolicy.IsUserMoved(", page);
        Assert.Contains("ScheduleDisplacedCapture", page);
        Assert.Contains("Activated +=", page);
        Assert.Contains("Activated -=", page);
        Assert.Contains("WindowActivationState.Deactivated", page);
        Assert.Contains("WorkspaceOpenFailed", page);
        Assert.Contains("MainWindowInstance", Source("App.xaml.cs"));
        Assert.Contains("internal bool IsWorkspacesPageOpen", Source("ViewModels", "AppViewModels.cs"));
    }
}
