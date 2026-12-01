using FlowDesk.App.Services;
using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Windows.System;

namespace FlowDesk.App.Views;

/// <summary>Reusable picker surface: hosted in a dialog, or swapped into an existing dialog (no nested dialogs).</summary>
public sealed partial class AppPicker : UserControl
{
    private readonly AppPickerState state;
    private readonly Func<Task<IReadOnlyList<AppChoice>>> openNow;
    private readonly Func<Task<string?>> browse;
    private readonly bool multiple;
    private int generation;
    private bool active;
    private bool updating;
    private static readonly object diagnosticGate = new();
    public event Action? SelectionUpdated;
    public event Action? Accepted;
    public IReadOnlyList<WorkspaceItem> Selected => state.Selected.Select(c => c.CreateItem()).ToArray();
    public void FocusSearch() => SearchBox.Focus(FocusState.Programmatic);

    public AppPicker(bool multiple, Func<Task<IReadOnlyList<AppChoice>>> openNow, Func<Task<string?>> browse)
    {
        state = new(multiple); this.openNow = openNow; this.browse = browse;
        this.multiple = multiple;
        InitializeComponent();
        Sources.SelectedItem = InstalledSource;
        Apps.SelectionMode = multiple ? ListViewSelectionMode.Multiple : ListViewSelectionMode.Single;
        Loaded += async (_, _) =>
        {
            active = true;
            SearchBox.Focus(FocusState.Programmatic);
            string? source = Sources.SelectedItem?.Tag as string;
            TraceSource("loaded", source);
            await LoadAsync(source);
        };
        // ContentDialog raises Unloaded right after Loaded while it re-hosts its content (live trace 2026-11-30),
        // and Loaded does not fire again. Deactivating here ignored every later tab click, so the owner calls
        // Close() when the dialog really closes.
        Unloaded += (_, _) => TraceSource("unloaded", null);
    }
    /// <summary>Called by the dialog owner once the dialog has closed: stale loads stop updating the list.</summary>
    public void Close() { active = false; generation++; TraceSource("closed", null); }
    private async void SourceChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        // WinUI raises this after SelectedItem changes (including before Loaded in the constructor).
        // Snapshot before Filter/SelectionUpdated can cause focus changes and re-enter selection code.
        string? source = sender.SelectedItem?.Tag as string;
        TraceSource("selection", source);
        if (active) await LoadAsync(source);
    }
    private async Task LoadAsync(string? source)
    {
        int current = ++generation;
        TraceSource("load", source, current);
        state.SetChoices([]); Filter();
        LoadingBar.Visibility = Visibility.Visible; Notice.Text = "Loading apps…";
        try
        {
            var choices = await AppPickerSources.LoadAsync(source, PaletteShellIndex.InstalledAppsAsync, openNow)
                .WaitAsync(TimeSpan.FromSeconds(15));
            if (!active || current != generation) { TraceSource("stale", source, current); return; }
            state.SetChoices(choices); Filter();
            TraceSource("applied", source, current, choices.Count);
        }
        catch (Exception ex)
        {
            TraceSource("failed", source, current);
            if (active && current == generation) Notice.Text = "Apps could not be loaded. Try the other list or browse for a program.";
            new CrashLog().TryWrite(CrashSource.Activation, ex);
        }
        finally { if (active && current == generation) LoadingBar.Visibility = Visibility.Collapsed; }
    }
    private void TraceSource(string stage, string? source, int request = 0, int count = 0)
    {
        string? path = Environment.GetEnvironmentVariable("FLOWDESK_PICKER_DIAGNOSTICS_LOG");
        if (string.IsNullOrWhiteSpace(path)) return;
        // Only fixed stage/source labels, counters and lifecycle state: never app titles, paths or search text.
        string label = source is "installed" or "open" ? source : "unknown";
        string line = $"{DateTimeOffset.UtcNow:O} picker {stage} source={label} active={active} generation={generation} request={request} count={count}{Environment.NewLine}";
        try { lock (diagnosticGate) File.AppendAllText(path, line); } catch (Exception) { }
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (Apps is not null) Filter(); }
    private void Filter()
    {
        state.Search(SearchBox.Text);
        var selected = state.Selected;
        updating = true;
        Apps.ItemsSource = state.Visible;
        foreach (var choice in selected)
            if (Apps.SelectionMode == ListViewSelectionMode.Single) Apps.SelectedItem = choice;
            else Apps.SelectedItems.Add(choice);
        updating = false;
        Notice.Text = state.Visible.Count == 0 ? "No apps found. Try the other list or browse for a program."
            : "Choose an app to add.";
        SelectionUpdated?.Invoke();
    }
    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        state.Select(Apps.SelectedItems.Cast<AppChoice>()); SelectionUpdated?.Invoke();
    }
    private void AppContainerChanged(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is AppChoice choice)
            AutomationProperties.SetName(args.ItemContainer, choice.ToString());
    }
    private void SearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down && Apps.Items.Count > 0)
        {
            int index = AppPickerKeys.DownSelection(multiple, Apps.Items.Count);
            if (index >= 0) Apps.SelectedIndex = index;
            FocusFirstApp();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter && state.Visible.Count > 0)
        {
            if (state.Selected.Count == 0) Apps.SelectedIndex = 0;
            Accepted?.Invoke(); e.Handled = true;
        }
    }
    private void FocusFirstApp()
    {
        // Multiple mode: focus the first row so Up/Down keeps navigating, without selecting it.
        if (Apps.ContainerFromIndex(0) is Control container) container.Focus(FocusState.Keyboard);
        else Apps.Focus(FocusState.Keyboard);
    }
    private async void BrowseClicked(object sender, RoutedEventArgs e)
    {
        Browse.IsEnabled = false;
        try
        {
            if (await browse() is not { } path || !active) return;
            generation++;
            LoadingBar.Visibility = Visibility.Collapsed;
            var app = FlowDesk.Core.Restore.ShellLauncher.StableApp(new AppRef { ExePath = path });
            IReadOnlyList<AppChoice> choices = [new("browse:" + path, new WorkspaceItem { Kind = ItemKind.App,
                Name = Path.GetFileNameWithoutExtension(path), App = app, ReopenLastTabs = false }, path)];
            state.SetChoices(choices); SearchBox.Text = ""; Filter();
            if (choices.Count > 0) { Apps.SelectedIndex = 0; Accepted?.Invoke(); }
        }
        catch (Exception ex) { Notice.Text = "The program could not be selected. Try again."; new CrashLog().TryWrite(CrashSource.Activation, ex); }
        finally { Browse.IsEnabled = true; }
    }
}
