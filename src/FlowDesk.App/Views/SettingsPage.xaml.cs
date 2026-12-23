using CommunityToolkit.WinUI.Controls;
using FlowDesk.App.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml;

namespace FlowDesk.App.Views;

public sealed partial class SettingsPage : Page
{
    public ViewModels.HotkeysViewModel Hotkeys => App.ViewModels.Hotkeys;
    public ViewModels.SettingsViewModel ViewModel => App.ViewModels.Settings;
    private bool ready, changing, dialogOpen;
    private readonly (string Tag, string Title, StackPanel Panel)[] sections;
    private string current = MainTag;
    private const string MainTag = "";
    public SettingsPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.Settings;
        // Re-read registry-backed state (Start with Windows) every time Settings is shown.
        App.ViewModels.Settings.Load();
        AdvancedModeSwitch.IsOn = App.ViewModels.Advanced.Enabled;
        // Everyday settings are on the first screen; each feature and the extras open in their own section.
        sections = [(MainTag, "Settings", MainSection), ("Shortcuts", "Window shortcuts", ShortcutsSection),
            ("Palette", "Command palette", PaletteSection), ("Ai", "AI answers", AiSection),
            ("Clipboard", "Clipboard history", ClipboardSection), ("More", "More settings", MoreSection)];
        ShowSection(MainTag);
        ready = true;
        Loaded += (_, _) => { if (App.ViewModels.FocusAdvancedSettingRequested) FocusAdvancedSetting(); };
    }
    public void FocusAdvancedSetting()
    {
        if (!IsLoaded) return; // Loaded consumes the request after layout.
        App.ViewModels.FocusAdvancedSettingRequested = false;
        ShowSection("More");
        MoreSection.UpdateLayout(); // a section that was hidden cannot take focus before it has a layout
        DispatcherQueue.TryEnqueue(() =>
        {
            AdvancedModeCard.StartBringIntoView();
            AdvancedModeSwitch.Focus(FocusState.Programmatic);
        });
    }
    // Instance method: x:Bind calls it through the page.
    public string OnOff(bool on) => on ? "On" : "Off";

    /// <summary>Back to the first screen, e.g. when Settings is chosen again in the navigation.</summary>
    public void ShowMain() => ShowSection(MainTag);
    private void ShowSection(string tag)
    {
        current = tag;
        foreach (var section in sections)
            section.Panel.Visibility = section.Tag == tag ? Visibility.Visible : Visibility.Collapsed;
        Crumbs.ItemsSource = tag == MainTag ? new[] { "Settings" } : ["Settings", sections.Single(s => s.Tag == tag).Title];
        SearchBox.Visibility = tag == MainTag ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
    }
    private void Section_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not SettingsCard { Tag: string tag } card) return;
        ShowSection(tag);
        FocusFirst(sections.Single(s => s.Tag == tag).Panel, card.FocusState);
    }
    private void Crumbs_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0) GoBack();
    }
    private void Back_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (current == MainTag) return;
        args.Handled = true;
        GoBack();
    }
    private void GoBack()
    {
        string from = current;
        ShowSection(MainTag);
        var card = MainSection.Children.OfType<SettingsCard>().FirstOrDefault(c => c.Tag as string == from);
        if (card is null) return;
        // Return to the row the user came from, like Windows Settings.
        MainSection.UpdateLayout();
        card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        card.Focus(FocusState.Programmatic);
    }
    private static void FocusFirst(FrameworkElement element, FocusState state)
    {
        element.UpdateLayout();
        if (FocusManager.FindFirstFocusableElement(element) is Control control)
            control.Focus(state == FocusState.Keyboard ? state : FocusState.Programmatic);
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = SettingsSearch.Find(Entries(), sender.Text);
    }
    private void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var entry = args.ChosenSuggestion as SettingsEntry ?? SettingsSearch.Find(Entries(), args.QueryText).FirstOrDefault();
        if (entry?.Target is not FrameworkElement target) return;
        sender.Text = ""; sender.ItemsSource = null;
        if (target is SettingsCard { IsClickEnabled: true, Tag: string tag }) { ShowSection(tag); return; }
        var section = sections.Single(s => s.Title == entry.Section || (entry.Section.Length == 0 && s.Tag == MainTag));
        ShowSection(section.Tag);
        if (target.Tag is SettingsExpander parent) parent.IsExpanded = true;
        if (target is SettingsExpander own) own.IsExpanded = true;
        if (target is Expander rules) rules.IsExpanded = true;
        // Low priority: a section or expander that just opened has no layout yet.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsLoaded) return;
            // Some rows only show while their feature is on: go to the section's first row, the switch for it.
            var place = target.ActualHeight > 0 ? target : section.Panel;
            FocusFirst(place, FocusState.Programmatic);
            if (place == target) target.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2 });
        });
    }
    /// <summary>Read from the page itself, so a new setting is searchable without a second list to maintain.</summary>
    private IEnumerable<SettingsEntry> Entries() => sections.SelectMany(s =>
        Settings(s.Panel).Select(e => new SettingsEntry(e.Title, e.Description, s.Tag == MainTag ? "" : s.Title, e.Target)));
    private static IEnumerable<(string Title, string Description, FrameworkElement Target)> Settings(object? element)
    {
        switch (element)
        {
            case SettingsCard { Header: string title } card:
                yield return (title, card.Description as string ?? "", card);
                break;
            case SettingsExpander { Header: string title } expander:
                yield return (title, expander.Description as string ?? "", expander);
                foreach (var item in expander.Items.OfType<SettingsCard>())
                {
                    item.Tag ??= expander;
                    foreach (var inner in Settings(item)) yield return inner;
                }
                break;
            case PlacementRulesPanel panel:
                yield return ("App placement rules", "Send an app to the same spot on a monitor every time it opens.", panel.Rules);
                break;
            case UserControl { Content: { } content }:
                foreach (var inner in Settings(content)) yield return inner;
                break;
            case Panel panel:
                foreach (var child in panel.Children)
                    foreach (var inner in Settings(child)) yield return inner;
                break;
        }
    }
    private async void AdvancedMode_Toggled(object sender, RoutedEventArgs e)
    {
        if (!ready || changing) return;
        var focusState = AdvancedModeSwitch.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        changing = true;
        bool requested = AdvancedModeSwitch.IsOn;
        // Never publish the optimistic switch value to settings/navigation before agreement.
        AdvancedModeSwitch.IsOn = App.ViewModels.Advanced.Enabled;
        AdvancedModeSwitch.IsEnabled = false;
        try { await App.ViewModels.Advanced.RequestEnabledAsync(requested); }
        catch (Exception ex) { App.ViewModels.ShowStatus("Advanced mode could not be changed: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally
        {
            AdvancedModeSwitch.IsOn = App.ViewModels.Advanced.Enabled;
            AdvancedModeSwitch.IsEnabled = true; changing = false;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (IsLoaded && AdvancedModeSwitch.IsEnabled) AdvancedModeSwitch.Focus(focusState);
            });
        }
    }
    private async void AddCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen) return;
        dialogOpen = true;
        try { await EditCustomAsync(null); }
        catch (Exception ex) { App.ViewModels.ShowStatus("The custom command could not be added: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; }
    }
    private async void EditCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button { Tag: FlowDesk.Core.Palette.CustomCommandDefinition command }) return;
        dialogOpen = true;
        try { await EditCustomAsync(command); }
        catch (Exception ex) { App.ViewModels.ShowStatus("The custom command could not be edited: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; }
    }
    private async Task EditCustomAsync(FlowDesk.Core.Palette.CustomCommandDefinition? command)
    {
        var vm = App.ViewModels.Settings;
        var editor = new CustomCommandEditor(command, vm.CustomCommands.ToArray());
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = command is null ? "Add custom command" : "Edit custom command",
            Content = editor, PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!editor.Validate()) { args.Cancel = true; return; }
            if (!vm.SaveCustomCommand(editor.Value)) { editor.ShowError(vm.CustomCommandsError); args.Cancel = true; }
        };
        bool pickApp = false;
        editor.PickAppRequested += () => { pickApp = true; dialog.Hide(); };
        do
        {
            pickApp = false;
            await dialog.ShowAsync();
            if (pickApp)
            {
                var app = (await App.ViewModels.Ui.PickAppsAsync()).FirstOrDefault();
                if (app is not null) editor.SetApp(app);
            }
        } while (pickApp);
    }
    private async void DeleteCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button { Tag: FlowDesk.Core.Palette.CustomCommandDefinition command }) return;
        dialogOpen = true;
        try
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Delete custom command?", Content = command.Name,
                PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) App.ViewModels.Settings.DeleteCustomCommand(command.Id);
        }
        catch (Exception ex) { App.ViewModels.ShowStatus("The custom command could not be deleted: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; }
    }
    private async void TestCustomCommand_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button { Tag: FlowDesk.Core.Palette.CustomCommandDefinition command }) return;
        dialogOpen = true;
        try
        {
            var query = new TextBox { Header = "Query (optional)", PlaceholderText = "Text for {query}" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(query, "Test command query");
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Test " + command.Name, Content = query,
                PrimaryButtonText = "Run", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) await App.ViewModels.Settings.TestCustomCommandAsync(command, query.Text);
        }
        catch (Exception ex) { App.ViewModels.ShowStatus("The custom command could not be tested: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; }
    }
    private async void ExportTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button button || App.ViewModels.Settings.ExportTransfer is not { } export) return;
        dialogOpen = true;
        var returnFocus = new DialogFocusReturn(this, button);
        try { await export(); }
        catch (Exception ex) { App.ViewModels.ShowStatus("Settings could not be exported: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; returnFocus.RestoreAfterDialog(); }
    }
    private async void ImportTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button button || App.ViewModels.Settings.ImportTransfer is not { } import) return;
        dialogOpen = true;
        var returnFocus = new DialogFocusReturn(this, button);
        try { await import(); }
        catch (Exception ex) { App.ViewModels.ShowStatus("Settings could not be imported: " + ex.Message, ViewModels.StatusKind.Warning); }
        finally { dialogOpen = false; returnFocus.RestoreAfterDialog(); }
    }
}
