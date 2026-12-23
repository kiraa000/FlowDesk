using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowDesk.App.Autosave;
using FlowDesk.App.Services;
using FlowDesk.Core;
using FlowDesk.Core.Docking;
using FlowDesk.Core.Model;

namespace FlowDesk.App.ViewModels;

public partial class WorkspaceViewModel : ObservableObject
{
    internal Workspace Model { get; }
    private readonly AppViewModels owner;
    private bool initializing = true;
    private bool syncingSettings;
    private AutoSaveStatus? autosave;
    public ContextEditorViewModel ContextEditor { get; }
    public string ContextSummary => FlowDesk.Core.Contexts.ContextPlanner.Summary(Model.Context);
    public bool HasContext => !Model.Context.IsEmpty;
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string Description { get; set; }
    [ObservableProperty] public partial string Color { get; set; }
    [ObservableProperty] public partial string Glyph { get; set; }
    [ObservableProperty] public partial bool IsOpening { get; set; }
    [ObservableProperty] public partial string OpeningText { get; set; } = "";
    [ObservableProperty] public partial bool AutosaveEnabled { get; set; }
    [ObservableProperty] public partial bool AlwaysAddNewWindows { get; set; }
    [ObservableProperty] public partial bool AskNewWindows { get; set; }
    [ObservableProperty] public partial bool OpenOnMonitors { get; set; }
    public string MonitorSetCaption => owner.Services.Docking.CurrentSignature.DisplayText;
    public string MonitorSetNote
    {
        get
        {
            string key = owner.Services.Docking.CurrentSignature.MatchKey;
            if (key.Length == 0) return "";
            string? otherId = DockingSignatureOwnership.OwnerOf(
                owner.Services.Settings.WorkspaceMonitorSignatures, key, Model.Id);
            if (otherId is null) return "";
            string name = owner.WorkspacesCollection.FirstOrDefault(w => w.Model.Id == otherId)?.Name ?? "Another workspace";
            return OpenOnMonitors ? $"\"{name}\" was moved here."
                : $"\"{name}\" opens on these monitors. Turning this on moves that here.";
        }
    }
    public bool HasMonitorSetNote => MonitorSetNote.Length > 0;
    public ObservableCollection<ItemViewModel> Items { get; } = [];
    public bool IsActive => owner.Services.Switcher.ActiveWorkspaceId == Model.Id;
    /// <summary>The open button of the active workspace puts drifted windows back into the layout.</summary>
    public string OpenLabel => IsActive ? "Put windows back" : "Open workspace";
    public string OpenShortLabel => IsActive ? "Put back" : "Open";
    public bool HasDuplicateName => UxDecisions.DuplicateWorkspaceName(Name,
        owner.WorkspacesCollection.Where(w => !ReferenceEquals(w, this)).Select(w => w.Name));
    internal void RefreshDuplicateName() => OnPropertyChanged(nameof(HasDuplicateName));
    public string Summary
    {
        get
        {
            var age = DateTimeOffset.Now - Model.LastUsed;
            string used = age is null ? "Never opened" : age.Value.TotalMinutes < 1 ? "Last used just now"
                : age.Value.TotalHours < 1 ? $"Last used {(int)age.Value.TotalMinutes} min ago"
                : age.Value.TotalDays < 1 ? $"Last used {CountText.Format((int)age.Value.TotalHours, "hour")} ago"
                : $"Last used {CountText.Format((int)age.Value.TotalDays, "day")} ago";
            return $"{CountText.Format(Items.Count, "item")} · {used}";
        }
    }
    public bool IsEmpty => Items.Count == 0;
    /// <summary>Automation name for the card's visible layout-editor button.</summary>
    public string EditLayoutAutomationName => "Edit layout for " + Name;
    public string AutosaveText { get; private set; } = "";
    /// <summary>Every row carries an autosave state, including inactive workspaces.</summary>
    public bool AutosaveVisible => true;
    public bool AutosaveFailed => autosave?.State == AutoSaveState.Failed;

    public WorkspaceViewModel(Workspace model, AppViewModels owner)
    {
        Model = model; this.owner = owner;
        ContextEditor = new(model, owner.Services.AudioOutput, owner.Services.DoNotDisturb, () => owner.Services.Data.Focus, () =>
        {
            OnPropertyChanged(nameof(ContextSummary)); OnPropertyChanged(nameof(HasContext)); owner.Services.Changed();
        });
        Name = model.Name; Description = model.Description; Color = model.Color;
        try { Glyph = char.ConvertFromUtf32(Convert.ToInt32(model.Glyph, 16)); }
        catch { Glyph = "\uE8A1"; }
        AutosaveEnabled = owner.Services.Settings.IsAutosaveEnabled(model.Id);
        AlwaysAddNewWindows = owner.Services.Settings.AlwaysAddsNewWindows(model.Id);
        AskNewWindows = owner.Services.Settings.AsksAboutNewWindows(model.Id);
        OpenOnMonitors = owner.Services.Settings.WorkspaceMonitorSignatures.ContainsKey(model.Id);
        ReloadItems(); initializing = false;
        RefreshAutosaveText();
    }
    partial void OnNameChanged(string value)
    {
        if (!initializing && !string.IsNullOrWhiteSpace(value)) { Model.Name = value.Trim(); owner.Services.Changed(); }
        if (!initializing) owner.RefreshDuplicateNames();
        OnPropertyChanged(nameof(EditLayoutAutomationName));
    }
    public void CommitName() { if (string.IsNullOrWhiteSpace(Name)) Name = Model.Name; }
    partial void OnDescriptionChanged(string value)
    {
        if (initializing) return;
        Model.Description = value; owner.Services.Changed();
    }
    partial void OnColorChanged(string value)
    {
        if (initializing) return;
        Model.Color = value; owner.Services.Changed();
        RefreshSummary();
    }
    partial void OnGlyphChanged(string value)
    {
        if (initializing) return;
        if (!string.IsNullOrEmpty(value)) Model.Glyph = char.ConvertToUtf32(value, 0).ToString("X");
        owner.Services.Changed();
    }
    partial void OnAutosaveEnabledChanged(bool value)
    {
        if (!initializing && !syncingSettings) owner.SetAutosaveEnabled(this, value);
        // A stale Off/Failed status from the disabled period must not win over the current flag.
        if (value) autosave = null;
        RefreshAutosaveText();
    }
    partial void OnAlwaysAddNewWindowsChanged(bool value)
    {
        if (!initializing && !syncingSettings) owner.SetAlwaysAddNewWindows(this, value);
    }
    partial void OnAskNewWindowsChanged(bool value)
    {
        if (!initializing && !syncingSettings) owner.SetAskNewWindows(this, value);
    }
    internal void SetAskNewWindowsFromSettings(bool value)
    {
        if (AskNewWindows == value) return;
        syncingSettings = true;
        AskNewWindows = value;
        syncingSettings = false;
    }
    partial void OnOpenOnMonitorsChanged(bool value)
    {
        if (!initializing && !syncingSettings) owner.SetOpenOnMonitors(this, value);
    }
    internal void SetOpenOnMonitorsFromSettings(bool value)
    {
        if (OpenOnMonitors == value) return;
        syncingSettings = true;
        OpenOnMonitors = value;
        syncingSettings = false;
    }
    internal void RefreshMonitorSettings()
    {
        SetOpenOnMonitorsFromSettings(owner.Services.Settings.WorkspaceMonitorSignatures.ContainsKey(Model.Id));
        OnPropertyChanged(nameof(MonitorSetCaption));
        OnPropertyChanged(nameof(MonitorSetNote));
        OnPropertyChanged(nameof(HasMonitorSetNote));
    }
    internal void SetAutosaveEnabledFromSettings(bool value)
    {
        if (AutosaveEnabled == value) return;
        syncingSettings = true;
        AutosaveEnabled = value;
        syncingSettings = false;
    }
    internal void SetAlwaysAddFromSettings(bool value)
    {
        if (AlwaysAddNewWindows == value) return;
        syncingSettings = true;
        AlwaysAddNewWindows = value;
        syncingSettings = false;
    }
    internal void RefreshSummary() { OnPropertyChanged(nameof(Summary)); OnPropertyChanged(nameof(IsActive)); OnPropertyChanged(nameof(OpenLabel)); OnPropertyChanged(nameof(OpenShortLabel)); RefreshAutosaveText(); }
    internal void ReloadItems()
    {
        Items.Clear();
        foreach (var item in Model.Items) Items.Add(new(item, this, owner));
        RefreshSummary(); OnPropertyChanged(nameof(IsEmpty));
        ContextEditor.RefreshCaution();
    }
    internal void RefreshPositions()
    {
        foreach (var item in Items) item.RefreshPosition();
    }
    internal void SetAutosave(AutoSaveStatus? status)
    {
        autosave = status;
        OnPropertyChanged(nameof(AutosaveFailed));
        RefreshAutosaveText();
    }
    internal void RefreshAutosaveText()
    {
        string text = AutoSaveText.For(AutosaveEnabled, autosave, Model.LayoutSavedAt, DateTimeOffset.Now, IsActive);
        if (text == AutosaveText) return;
        AutosaveText = text;
        OnPropertyChanged(nameof(AutosaveText));
    }
    [RelayCommand] private Task OpenAsync() => owner.OpenAsync(this);
    [RelayCommand] private void Edit() { CommitName(); owner.Edit(this); }
    [RelayCommand] private Task SavePositionsAsync() => owner.SavePositionsAsync(this);
    [RelayCommand] private async Task ResetAsync()
    {
        owner.Services.Switcher.ResetSession(Model.Id);
        // Active: put the windows back now. Otherwise the next open uses the saved layout.
        if (IsActive) await owner.OpenAsync(this);
        else owner.ShowStatus("The next open will use the saved layout instead of the session positions.");
    }
    [RelayCommand] private void Duplicate()
    {
        CommitName(); var copy = Model.Clone(); copy.Id = WorkspaceItem.NewId(); copy.Name += " copy";
        copy.LastUsed = null; copy.CreatedAt = DateTimeOffset.Now;
        foreach (var item in copy.Items) item.Id = WorkspaceItem.NewId();
        owner.Add(copy);
    }
    [RelayCommand] private Task DeleteAsync() => owner.DeleteAsync(this);
}

public partial class ItemViewModel : ObservableObject
{
    private readonly WorkspaceItem model;
    private readonly WorkspaceViewModel workspace;
    private readonly AppViewModels owner;
    private readonly bool initializing = true;

    public ItemViewModel(WorkspaceItem model, WorkspaceViewModel workspace, AppViewModels owner)
    {
        this.model = model; this.workspace = workspace; this.owner = owner;
        ReopenLastTabs = model.ReopenLastTabs;
        initializing = false;
    }

    public string Name => model.Name;
    public string Detail => model.Kind == ItemKind.Website ? string.Join("\n", model.Urls)
        : model.Kind is ItemKind.File or ItemKind.Folder ? model.Path ?? "Path unavailable" : model.Name;
    public string ExePath => model.App?.ExePath ?? (model.Kind == ItemKind.File ? model.Path : null) ?? "";
    public string IconPath => model.App?.ExePath is { } exe && !string.IsNullOrWhiteSpace(exe) ? exe
        : model.Kind is ItemKind.File or ItemKind.Folder ? model.Path ?? "" : "";
    public string ExeName => model.App?.ExePath is { Length: > 0 } exe ? AppKeys.ExeName(exe) : "";
    public string Aumid => model.App?.Aumid ?? "";
    public string Glyph => ItemDisplay.Glyph(model.Kind);
    public string Position => ItemDisplay.Position(model, owner.Services.Windows.DisplayNames.For(
        model.Window?.MonitorDevice ?? "", model.Window?.MonitorStableId, model.Window?.MonitorName));
    public bool IsBrowser => BrowserRestoreHelp.IsBrowserItem(model);
    [ObservableProperty] public partial bool ReopenLastTabs { get; set; }
    partial void OnReopenLastTabsChanged(bool value)
    {
        if (initializing) return;
        model.ReopenLastTabs = value;
        owner.Services.Changed();
        owner.RefreshBrowserNotice(workspace);
    }
    internal void RefreshPosition() => OnPropertyChanged(nameof(Position));
    [RelayCommand]
    private async Task EditAsync() => await owner.ExecuteAsync(async () =>
    {
        var edited = await owner.Ui.EditItemAsync(model);
        if (edited is null) return;
        int index = workspace.Model.Items.IndexOf(model);
        if (index < 0) return;
        workspace.Model.Items[index] = edited;
        workspace.ReloadItems(); owner.Services.Changed(); owner.RefreshBrowserNotice(workspace);
    });
    [RelayCommand]
    private async Task RemoveAsync() => await owner.ExecuteAsync(async () =>
    {
        if (!await owner.Ui.ConfirmAsync("Remove item?",
            $"Remove {Name} from this workspace? The original will not be deleted.", "Remove item")) return;
        workspace.Model.Items.Remove(model); workspace.ReloadItems(); owner.Services.Changed();
        owner.RefreshBrowserNotice(workspace);
    });
}

internal static class ItemDisplay
{
    public static string Glyph(ItemKind kind) => kind switch
    {
        ItemKind.Website => "\uE774", ItemKind.Folder => "\uE8B7", ItemKind.File => "\uE8A5", _ => "\uE7C3"
    };
    public static string Position(WorkspaceItem item, string monitorName = "Display") => item.Window is { } w
        ? DesktopPrefix(w) + $"{monitorName} · {w.Show}"
            + (w.Show == WindowShow.Normal ? $" · {w.Rect.Width} × {w.Rect.Height}" : "")
        : "Position chosen by the app";

    /// <summary>The saved desktop is shown with the position; old data without one keeps the old line.</summary>
    private static string DesktopPrefix(SavedWindow w)
    {
        string desktop = DesktopLabels.For(w);
        return desktop.Length == 0 ? "" : desktop + " · ";
    }
}
