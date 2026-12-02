using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FlowDesk.App.Views;

/// <summary>
/// Pins and aliases UI: the service supplies the callbacks, this file only decorates results and
/// hosts the inline alias editor. Ephemeral results may be pinned for the session; aliases are
/// offered for stable commands only.
/// </summary>
internal sealed partial class CommandPaletteWindow
{
    private bool aliasEditorOpen;
    private bool aliasEditorBusy;
    private long aliasEditorVersion;
    private CommandItem? aliasEditorItem;
    private string? personalizationStatus;

    public Func<CommandItem, Task>? TogglePin { get; set; }
    public Func<CommandItem, string?, Task>? SetAlias { get; set; }
    public Func<string, bool>? IsPinned { get; set; }
    public Func<string, string?>? AliasFor { get; set; }
    public Func<IReadOnlyList<CommandMatch>, string, PaletteMode, IReadOnlyList<CommandMatch>>? PromoteResults { get; set; }

    /// <summary>
    /// Appends the Ctrl+K pin/alias actions to a result. Appending keeps every original action at its
    /// index and keeps its shortcut and confirmation prompt intact for the executor.
    /// </summary>
    private CommandMatch DecorateResult(CommandMatch match)
    {
        var item = match.Item;
        var extras = new List<PaletteAction>(2);
        if (TogglePin is not null)
        {
            bool pinned = IsPinned?.Invoke(item.Id) == true;
            extras.Add(new(pinned ? "Unpin result" : "Pin result", () => TogglePinAsync(item), "\uE718",
                Shortcut: "Ctrl+Shift+P", KeepsPaletteOpen: true));
        }
        if (SetAlias is not null && !PalettePin.IsEphemeral(item.Kind, item.Id))
            extras.Add(new("Set alias", () => { OpenAliasEditor(item); return Task.CompletedTask; }, "\uE8AC",
                KeepsPaletteOpen: true));
        if (extras.Count == 0) return match;
        return match with { Item = item with { NamedActions = [.. item.Actions, .. extras] } };
    }

    private async Task TogglePinAsync(CommandItem item)
    {
        if (TogglePin is null) { SetStatus("Pinning is unavailable."); return; }
        long epoch = openEpoch;
        bool? before = IsPinned?.Invoke(item.Id);
        try { await TogglePin(item); }
        catch { if (IsOpen && epoch == openEpoch) SetStatus("The pin could not be changed. Try again."); return; }
        if (!IsOpen || epoch != openEpoch) return;
        bool? after = IsPinned?.Invoke(item.Id);
        if (before is not null && after == before)
        {
            SetStatus("That pin could not be changed.");
            if (IsOpen) RefreshResults();
            return;
        }
        bool session = PalettePin.IsEphemeral(item.Kind, item.Id);
        personalizationStatus = after switch
        {
            true => (session ? "Pinned for this session · " : "Pinned · ") + item.Title,
            false => (session ? "Unpinned for this session · " : "Unpinned · ") + item.Title,
            null => "Pin updated · " + item.Title
        };
        SetStatus(personalizationStatus);
        if (IsOpen) RefreshResults();
    }

    /// <summary>Opens the small inline editor over the shared body; no dialog and no second window.</summary>
    private void OpenAliasEditor(CommandItem item)
    {
        if (!IsOpen || answer.Visible || outputVisible) return;
        if (PalettePin.IsEphemeral(item.Kind, item.Id)) { SetStatus("Aliases work with saved commands only."); return; }
        query?.Cancel(); generation++;
        aliasEditorVersion++; aliasEditorBusy = false;
        aliasEditorOpen = true; aliasEditorItem = item;
        AliasTitle.Text = "Alias for " + item.Title;
        string? existing = AliasFor?.Invoke(item.Id);
        AliasBox.Text = existing ?? "";
        SaveAliasButton.IsEnabled = SetAlias is not null;
        RemoveAliasButton.IsEnabled = !string.IsNullOrEmpty(existing);
        Results.Visibility = Visibility.Collapsed;
        AliasPane.Visibility = Visibility.Visible;
        SearchBox.IsReadOnly = true;
        SetStatus("Alias · " + item.Title);
        UpdateHint();
        // The empty-results shell is only 152 px tall; it cannot contain a title, input and buttons.
        AliasPane.Measure(new Windows.Foundation.Size(Math.Max(1, Root.ActualWidth - 32), double.PositiveInfinity));
        ResizeForHeight(PaletteAnswerLayout.Height(0, AliasPane.DesiredSize.Height, 0,
            SearchBox.ActualHeight, ActionsButton.ActualHeight));
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsOpen && aliasEditorOpen) { AliasBox.Focus(FocusState.Programmatic); AliasBox.SelectAll(); }
        });
    }

    /// <summary>Restores the results surface. Safe to call while hidden or already closed.</summary>
    private void CloseAliasEditor(bool focusSearch, string? status = null)
    {
        if (!aliasEditorOpen) return;
        aliasEditorVersion++; aliasEditorBusy = false;
        aliasEditorOpen = false; aliasEditorItem = null;
        AliasPane.Visibility = Visibility.Collapsed;
        AliasBox.Text = ""; AliasTitle.Text = "";
        SearchBox.IsReadOnly = answer.Visible;
        if (!IsOpen) { Results.Visibility = Visibility.Visible; return; }
        Results.Visibility = answer.Visible || outputVisible ? Visibility.Collapsed : Visibility.Visible;
        if (status is not null) SetStatus(status);
        if (focusSearch) SearchBox.Focus(FocusState.Programmatic);
        ResizeForResults(Results.Items.Count);
        UpdateHint();
    }

    /// <summary>Enter saves, Escape returns; all other keys stay native so the query never sees them.</summary>
    private void HandleAliasEditorKey(KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            // Enter on Remove/Cancel must activate that native button, never silently Save instead.
            if (FocusManager.GetFocusedElement(Root.XamlRoot) is Button) return;
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) _ = SaveAliasAsync();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) CloseAliasEditor(focusSearch: true);
        }
    }

    private void SaveAlias_Click(object sender, RoutedEventArgs e) => _ = SaveAliasAsync();
    private void RemoveAlias_Click(object sender, RoutedEventArgs e) => _ = RemoveAliasAsync();
    private void CancelAlias_Click(object sender, RoutedEventArgs e) => CloseAliasEditor(focusSearch: true);

    private async Task SaveAliasAsync()
    {
        if (!aliasEditorOpen || aliasEditorBusy || aliasEditorItem is not { } item || SetAlias is null) return;
        string alias = AliasBox.Text.Trim();
        if (alias.Length == 0) { SetStatus("Enter an alias."); AliasBox.Focus(FocusState.Programmatic); return; }
        if (!PaletteAlias.TryNormalize(alias, item.Id, out _, out string? error))
        { SetStatus(error ?? "Choose a different alias."); AliasBox.Focus(FocusState.Programmatic); return; }
        long version = aliasEditorVersion;
        SetAliasBusy(true);
        try { await SetAlias(item, alias); }
        catch { if (AliasLeaseCurrent(version, item)) { SetAliasBusy(false); SetStatus("The alias could not be saved. Try again."); } return; }
        if (!AliasLeaseCurrent(version, item)) return;
        if (AliasFor is not null && !string.Equals(AliasFor(item.Id), alias, StringComparison.OrdinalIgnoreCase))
        { SetAliasBusy(false); SetStatus("The alias could not be saved."); return; }
        personalizationStatus = "Alias saved · " + alias;
        CloseAliasEditor(focusSearch: true, status: personalizationStatus);
        if (IsOpen) RefreshResults();
    }

    private async Task RemoveAliasAsync()
    {
        if (!aliasEditorOpen || aliasEditorBusy || aliasEditorItem is not { } item || SetAlias is null) return;
        long version = aliasEditorVersion;
        SetAliasBusy(true);
        try { await SetAlias(item, null); }
        catch { if (AliasLeaseCurrent(version, item)) { SetAliasBusy(false); SetStatus("The alias could not be removed. Try again."); } return; }
        if (!AliasLeaseCurrent(version, item)) return;
        if (AliasFor is not null && AliasFor(item.Id) is { Length: > 0 })
        { SetAliasBusy(false); SetStatus("The alias could not be removed."); return; }
        personalizationStatus = "Alias removed · " + item.Title;
        CloseAliasEditor(focusSearch: true, status: personalizationStatus);
        if (IsOpen) RefreshResults();
    }

    private void SetAliasBusy(bool busy)
    {
        aliasEditorBusy = busy;
        SaveAliasButton.IsEnabled = !busy;
        RemoveAliasButton.IsEnabled = !busy && aliasEditorItem is { } item &&
            !string.IsNullOrEmpty(AliasFor?.Invoke(item.Id));
    }

    private bool AliasLeaseCurrent(long version, CommandItem item) => IsOpen && aliasEditorOpen &&
        version == aliasEditorVersion && aliasEditorItem?.Id == item.Id;
}
