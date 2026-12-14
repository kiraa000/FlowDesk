using FlowDesk.App.ViewModels;
using FlowDesk.App.Views;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using FlowDesk.Core.Apps;

namespace FlowDesk.App.Services;

// Presentation-only interactions. All workspace decisions remain in the view models.
public sealed class UserInteraction(Window window, FrameworkElement root) : IUserInteraction
{
    private bool dialogOpen;
    // Fire-and-forget status updates may be dropped at shutdown; awaited work must use TryEnqueue.
    public void Enqueue(Action action) => TryEnqueue(action);
    public bool TryEnqueue(Action action) => window.DispatcherQueue.TryEnqueue(() => action());
    public bool HasOpenDialog => dialogOpen || DialogGuard.IsOpen(root.XamlRoot);
    private bool TryBeginDialog()
    {
        if (dialogOpen || DialogGuard.IsOpen(root.XamlRoot)) return false;
        dialogOpen = true;
        return true;
    }
    private void EndDialog() => dialogOpen = false;
    private ContentDialog Dialog(string title, UIElement content, string primary = "", string close = "Cancel") => new()
    {
        XamlRoot = root.XamlRoot, RequestedTheme = root.RequestedTheme,
        Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = close,
        DefaultButton = primary.Length == 0 ? ContentDialogButton.Close : ContentDialogButton.Primary
    };
    public async Task<string?> ShowArrangeWindowsAsync()
    {
        if (!TryBeginDialog()) return "Close the open dialog first.";
        try
        {
            var view = new ArrangeWindowsView();
            var dialog = Dialog("Arrange open windows", view, close: "Close");
            // Refresh is disabled while the list loads, so a reopened dialog would start on Apply layout: Enter must not move windows.
            DialogFocusReturn.FocusCloseButtonOnLoad(dialog, view);
            await dialog.ShowAsync();
            return null;
        }
        catch (Exception ex)
        {
            new CrashLog().TryWrite(CrashSource.UiThread, ex);
            return "Arrange open windows could not be opened.";
        }
        finally { EndDialog(); }
    }
    public async Task<bool> ConfirmAsync(string title, string message, string primary)
    {
        if (!TryBeginDialog()) return false;
        try { return await Dialog(title, Ui.Text(message), primary).ShowAsync() == ContentDialogResult.Primary; }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); return false; }
        finally { EndDialog(); }
    }
    public async Task<string?> PickPathAsync(ItemKind kind)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (kind == ItemKind.Folder)
        {
            var picker = new FolderPicker(); picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            return (await picker.PickSingleFolderAsync())?.Path;
        }
        else
        {
            var picker = new FileOpenPicker(); picker.FileTypeFilter.Add(kind == ItemKind.App ? ".exe" : "*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            return (await picker.PickSingleFileAsync())?.Path;
        }
    }
    public async Task<string?> PickFileAsync(string extension)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return (await picker.PickSingleFileAsync())?.Path;
    }
    public async Task<IReadOnlyList<WorkspaceItem>> PickAppsAsync(bool multiple = false)
    {
        if (!TryBeginDialog()) return [];
        try
        {
            var picker = new AppPicker(multiple, OpenWindowChoicesAsync, () => PickPathAsync(ItemKind.App));
            var dialog = Dialog(multiple ? "Add apps" : "Add app", picker, multiple ? "Add apps" : "Add app");
            dialog.IsPrimaryButtonEnabled = false;
            dialog.Opened += (_, _) => picker.FocusSearch();
            dialog.Closed += (_, _) => picker.Close();
            picker.SelectionUpdated += () => dialog.IsPrimaryButtonEnabled = picker.Selected.Count > 0;
            bool accepted = false;
            picker.Accepted += () => { if (picker.Selected.Count > 0) { accepted = true; dialog.Hide(); } };
            var result = await dialog.ShowAsync();
            return accepted || result == ContentDialogResult.Primary ? picker.Selected : [];
        }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); return []; }
        finally { EndDialog(); }
    }
    /// <summary>The picker's two providers, loaded together for the editor's persistent app panel.</summary>
    public Task<AppSourceLists> LoadAppSourcesAsync() =>
        AppPickerSources.LoadAllAsync(PaletteShellIndex.InstalledAppsAsync, OpenWindowsWithFoldersAsync);
    private static Task<IReadOnlyList<AppChoice>> OpenWindowChoicesAsync() =>
        Task.Run<IReadOnlyList<AppChoice>>(() => OpenWindowAppChoices.Read(App.ViewModels.Services.Capture));
    // The workspace editor's panel adds workspace items, so open File Explorer folders belong there too.
    private static Task<IReadOnlyList<AppChoice>> OpenWindowsWithFoldersAsync() =>
        Task.Run<IReadOnlyList<AppChoice>>(() => OpenWindowAppChoices.Read(App.ViewModels.Services.Capture, includeFolders: true));
    public async Task<WorkspaceItem?> NewWebsiteAsync()
    {
        if (!TryBeginDialog()) return null;
        try
        {
            var content = Ui.Stack();
            var name = new TextBox { Header = "Name", Text = "Websites", MaxLength = 120 };
            var links = new TextBox
            {
                Header = "Links, one per line", AcceptsReturn = true, MinHeight = 120, TextWrapping = TextWrapping.Wrap
            };
            var error = Ui.Text("Uses your default browser. Only http and https links are supported.", secondary: true);
            content.Children.Add(name); content.Children.Add(links); content.Children.Add(error);
            var dialog = Dialog("Add website", content, "Add website");
            List<string> urls = [];
            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(name.Text) && LinkValidation.TryParse(links.Text, out urls)) return;
                args.Cancel = true; error.Text = "Enter a name and complete http or https links.";
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
            return new WorkspaceItem { Kind = ItemKind.Website, Name = name.Text.Trim(), Urls = urls };
        }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); return null; }
        finally { EndDialog(); }
    }
    public async Task<WorkspaceItem?> EditItemAsync(WorkspaceItem item)
    {
        if (!TryBeginDialog()) return null;
        try
        {
            var content = Ui.Stack();
            var name = new TextBox { Header = "Name", Text = item.Name, MaxLength = 120 };
            var target = new TextBox { Header = item.Kind == ItemKind.Website ? "Links, one per line" : "Path",
                Text = item.Kind == ItemKind.Website ? string.Join("\n", item.Urls) : item.Path ?? "",
                AcceptsReturn = item.Kind == ItemKind.Website, TextWrapping = TextWrapping.Wrap };
            var arguments = new TextBox { Header = "Arguments", Text = SquirrelApp.OwnArguments(item.App?.ExePath, item.App?.Arguments) ?? "" };
            content.Children.Add(name);
            ToggleSwitch? reopen = null;
            if (item.Kind == ItemKind.App)
            {
                content.Children.Add(Ui.Text(item.App?.ExePath is { Length: > 0 } exe ? exe : item.App?.Aumid ?? "App unavailable", secondary: true));
                content.Children.Add(arguments);
                if (BrowserRestoreHelp.IsBrowserItem(item))
                {
                    reopen = new ToggleSwitch
                    {
                        OnContent = "Reopen my last tabs", OffContent = "Reopen my last tabs",
                        IsOn = item.ReopenLastTabs, HorizontalAlignment = HorizontalAlignment.Stretch,
                    };
                    ToolTipService.SetToolTip(reopen, "Starts the browser with its profile so it restores its own last session.");
                    AutomationProperties.SetName(reopen, "Reopen my last browser tabs");
                    content.Children.Add(reopen);
                }
            }
            else content.Children.Add(target);
            // Use the same system picker as Add. The dialog stays open and prefilled while browsing.
            if (item.Kind is ItemKind.File or ItemKind.Folder)
            {
                var browse = new Button { Content = "Browse…" };
                browse.Click += async (_, _) =>
                {
                    try { if (await PickPathAsync(item.Kind) is { } path) target.Text = path; }
                    catch (Exception) { /* Keep the existing path; the user can type or retry. */ }
                };
                content.Children.Add(browse);
            }
            var error = Ui.Text("", secondary: true); content.Children.Add(error);
            var dialog = Dialog("Edit item", content, "Save changes");
            WorkspaceItem? edited = null;
            dialog.PrimaryButtonClick += (_, args) =>
            {
                string? problem = WorkspaceItemEdits.Apply(item, name.Text, target.Text, arguments.Text,
                    File.Exists, Directory.Exists, out var candidate);
                if (problem is not null) { args.Cancel = true; error.Text = problem; }
                else
                {
                    if (reopen is not null) candidate.ReopenLastTabs = reopen.IsOn;
                    edited = candidate;
                }
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? edited : null;
        }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); return null; }
        finally { EndDialog(); }
    }
    public async Task ShowReportAsync(RestoreReport report, IReadOnlyList<WorkspaceItem> items)
    {
        if (!TryBeginDialog()) return;
        try
        {
            var content = Ui.Stack();
            var byId = new Dictionary<string, WorkspaceItem>(StringComparer.Ordinal);
            foreach (var item in items) byId.TryAdd(item.Id, item);
            foreach (var item in report.Items)
            {
                var row = Ui.Row(); row.Spacing = 12;
                row.Children.Add(ReportIcon(byId.GetValueOrDefault(item.ItemId)));
                var text = Ui.Stack(2); text.VerticalAlignment = VerticalAlignment.Center;
                text.Children.Add(Ui.Text(item.Name + " · " + RestoreReportText.Outcome(item.Outcome), "BodyStrongTextBlockStyle"));
                text.Children.Add(Ui.Text(RestoreReportText.Detail(item), secondary: true));
                row.Children.Add(text);
                content.Children.Add(row);
            }
            foreach (var note in report.PlacementNotes) content.Children.Add(Ui.Text(note, secondary: true));
            if (report.Context.Count > 0)
            {
                content.Children.Add(Ui.Text("Context", "BodyStrongTextBlockStyle"));
                foreach (var note in report.Context) content.Children.Add(Ui.Text(note.Text, secondary: true));
            }
            await Dialog("Workspace results", Ui.Scroll(content), close: "Close").ShowAsync();
        }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); }
        finally { EndDialog(); }
    }
    private static FrameworkElement ReportIcon(WorkspaceItem? item)
    {
        var image = new Image { Width = 24, Height = 24 };
        string? path = item?.App?.ExePath;
        if (item is not null && string.IsNullOrWhiteSpace(path) && item.Kind is ItemKind.File or ItemKind.Folder)
            path = item.Path;
        IconSource.SetPath(image, path ?? "");
        IconSource.SetExeName(image, item?.App?.ExePath is { Length: > 0 } exe ? AppKeys.ExeName(exe) : "");
        IconSource.SetAumid(image, item?.App?.Aumid ?? "");
        return IconWithFallback(item is null ? "\uE71D" : ItemDisplay.Glyph(item.Kind), image);
    }
    private static Grid IconWithFallback(string glyph, Image image)
    {
        var grid = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
        var fallback = Ui.Glyph(glyph);
        fallback.FontSize = 16;
        fallback.HorizontalAlignment = HorizontalAlignment.Center;
        fallback.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(fallback); grid.Children.Add(image);
        IconSource.SetFallback(image, fallback);
        return grid;
    }
}
