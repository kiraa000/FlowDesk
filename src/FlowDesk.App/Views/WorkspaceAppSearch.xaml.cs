using FlowDesk.App.Services;
using FlowDesk.Core.Apps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace FlowDesk.App.Views;

/// <summary>
/// Persistent app panel beside the workspace layout: one searchable list of installed apps and open
/// windows. Uses the AppPicker's providers; drag or Enter adds a new item through the editor.
/// </summary>
public sealed partial class WorkspaceAppSearch : UserControl
{
    /// <summary>Data key for a new app dragged from the panel; existing items keep their own key.</summary>
    public const string NewAppDragKey = "FlowDesk.NewApp";

    private readonly EditorAppSearch state = new();
    private int generation;

    public event Action<AppChoice, FrameworkElement>? ZoneChoiceRequested;

    public WorkspaceAppSearch()
    {
        InitializeComponent();
        // ListViewItem handles Enter before it reaches the ListView's normal KeyDown; handledEventsToo
        // keeps the zone menu working from a focused row.
        Results.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(ResultsKeyDown), handledEventsToo: true);
        Unloaded += (_, _) => generation++;
    }

    internal void FocusSearch() => SearchBox.Focus(FocusState.Programmatic);
    public AppChoice? FindChoice(string id) => state.Find(id);
    internal void SetListHeight(double height) => Results.Height = Math.Max(0, height);

    /// <summary>Loads both providers and replaces the list; a newer load cancels an older one.</summary>
    internal async Task LoadAsync(Func<Task<AppSourceLists>> load)
    {
        int current = ++generation;
        LoadingBar.Visibility = Visibility.Visible;
        Notice.Text = "Loading apps…";
        Results.ItemsSource = null;
        try
        {
            var lists = await load().WaitAsync(TimeSpan.FromSeconds(15));
            if (current != generation) return;
            state.SetSources(lists);
            Filter();
        }
        catch (Exception ex)
        {
            if (current != generation) return;
            Notice.Text = "Apps could not be loaded. Use Add app to browse for a program.";
            new CrashLog().TryWrite(CrashSource.Activation, ex);
        }
        finally { if (current == generation) LoadingBar.Visibility = Visibility.Collapsed; }
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) { if (Results is not null) Filter(); }

    private void Filter()
    {
        var visible = state.Search(SearchBox.Text);
        Results.ItemsSource = visible;
        if (state.IsEmpty) Notice.Text = "No apps found. Use Add app to browse for a program.";
        else if (visible.Count == 0) Notice.Text = "No apps match your search.";
        else if (string.IsNullOrWhiteSpace(SearchBox.Text)) Notice.Text = "Drag an app onto a zone, or press Enter.";
        else Notice.Text = "";
    }

    private void ResultsDragStarting(object sender, DragItemsStartingEventArgs args)
    {
        if (args.Items.FirstOrDefault() is not AppSearchEntry entry) return;
        args.Data.Properties[NewAppDragKey] = entry.Choice.Id;
        args.Data.RequestedOperation = DataPackageOperation.Copy;
    }

    private void ResultContainerChanged(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not AppSearchEntry entry) return;
        AutomationProperties.SetName(args.ItemContainer, entry.IsOpen ? entry.Name + ", " + entry.Detail : entry.Name);
    }

    private void SearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Down || Results.Items.Count == 0) return;
        int index = AppPickerKeys.DownSelection(false, Results.Items.Count);
        if (index >= 0 && Results.SelectedIndex < 0) Results.SelectedIndex = index;
        FocusFirstResult();
        e.Handled = true;
    }

    private void ResultsKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (Results.SelectedItem is null && Results.Items.Count > 0) Results.SelectedIndex = 0;
        if (Results.SelectedItem is not AppSearchEntry entry) return;
        var anchor = Results.ContainerFromItem(entry) as FrameworkElement ?? Results;
        ZoneChoiceRequested?.Invoke(entry.Choice, anchor);
        e.Handled = true;
    }

    /// <summary>Puts keyboard focus back on a result after the zone menu closes.</summary>
    internal void FocusChoice(string id)
    {
        var entry = state.Entries.FirstOrDefault(e => e.Choice.Id == id);
        if (entry is not null && Results.ContainerFromItem(entry) is Control container)
            container.Focus(FocusState.Keyboard);
        else Results.Focus(FocusState.Keyboard);
    }

    private void FocusFirstResult()
    {
        if (Results.ContainerFromIndex(0) is Control container) container.Focus(FocusState.Keyboard);
        else Results.Focus(FocusState.Keyboard);
    }
}
