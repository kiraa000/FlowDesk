using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowDesk.App.Services;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.ViewModels;

public partial class WorkspacesViewModel(AppViewModels owner) : ObservableObject
{
    internal Func<Task>? ArrangeWindows { get; set; }
    [RelayCommand] private Task ArrangeWindowsAsync() => ArrangeWindows?.Invoke() ?? Task.CompletedTask;
    public PlacementRulesViewModel Placement { get; } = new(owner);
    public ObservableCollection<WorkspaceViewModel> Workspaces => owner.WorkspacesCollection;
    public bool IsEmpty => Workspaces.Count == 0;
    public bool HasWorkspaces => !IsEmpty;
    private readonly WorkspaceDeleteUndo deleteUndo = new();
    [ObservableProperty] public partial bool DeleteUndoOpen { get; set; }
    [ObservableProperty] public partial string DeleteUndoMessage { get; set; } = "";
    partial void OnDeleteUndoOpenChanged(bool value) { if (!value) deleteUndo.Invalidate(); }
    internal void InvalidateDeleteUndo()
    {
        deleteUndo.Invalidate();
        owner.Ui.Enqueue(() => { if (!deleteUndo.HasValue) DeleteUndoOpen = false; });
    }
    internal void OfferDeleteUndo(Workspace workspace, int index)
    {
        var snapshot = deleteUndo.Arm(workspace, index, DateTimeOffset.UtcNow);
        DeleteUndoMessage = $"Deleted \"{workspace.Name}\"."; DeleteUndoOpen = true;
        _ = ExpireDeleteUndoAsync(snapshot);
    }
    private async Task ExpireDeleteUndoAsync(WorkspaceDeleteUndo.Snapshot snapshot)
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        if (deleteUndo.Expire(snapshot)) owner.Ui.Enqueue(() => { if (!deleteUndo.HasValue) DeleteUndoOpen = false; });
    }
    [RelayCommand] private async Task UndoDeleteAsync() => await owner.ExecuteAsync(() =>
    {
        var snapshot = deleteUndo.Take(DateTimeOffset.UtcNow); DeleteUndoOpen = false;
        if (snapshot is not null) owner.RestoreDeletedWorkspace(snapshot.Workspace, snapshot.Index);
        return Task.CompletedTask;
    });
    internal void UpdateEmpty() { OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(HasWorkspaces)); }
    [RelayCommand]
    private async Task NewFromWindowsAsync()
    {
        owner.Capture.Name = owner.NextWorkspaceName();
        owner.Navigate(AppPage.Capture); await owner.Capture.RefreshCommand.ExecuteAsync(null);
    }
    [RelayCommand]
    private void NewEmpty() => owner.Edit(owner.Add(new Workspace { Name = owner.NextWorkspaceName() }));
}

public partial class WorkspaceDetailsViewModel(AppViewModels owner) : ObservableObject
{
    internal AppViewModels Owner => owner;
    [ObservableProperty] public partial WorkspaceViewModel? Workspace { get; set; }
    public string[] Breadcrumbs => ["Workspaces", Workspace?.Name ?? "Workspace"];
    public ColorOption[] ColorOptions { get; } =
    [
        new("Blue", "blue"), new("Green", "green"), new("Orange", "orange"), new("Red", "red")
    ];
    public GlyphOption[] GlyphOptions { get; } =
    [
        new("Workspace", "\uE8A1"), new("Study", "\uE82D"), new("Work", "\uE821"), new("Code", "\uE943")
    ];
    partial void OnWorkspaceChanged(WorkspaceViewModel? oldValue, WorkspaceViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= WorkspaceChanged;
        if (newValue is not null) newValue.PropertyChanged += WorkspaceChanged;
        owner.Services.Docking.RefreshCurrentSignature();
        owner.RefreshMonitorSettings();
        OnPropertyChanged(nameof(Breadcrumbs));
        owner.RefreshBrowserNotice(newValue);
    }
    private void WorkspaceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceViewModel.Name)) OnPropertyChanged(nameof(Breadcrumbs));
    }
    [RelayCommand] private void Back() { Workspace?.CommitName(); owner.Navigate(AppPage.Workspaces); }
    [RelayCommand] private async Task AddAppAsync() => await owner.ExecuteAsync(async () =>
    {
        if (Workspace is not { } workspace) return;
        foreach (var item in await owner.Ui.PickAppsAsync()) workspace.Model.Items.Add(item);
        workspace.ReloadItems(); owner.Services.Changed(); owner.RefreshBrowserNotice(workspace);
    });
    [RelayCommand] private Task AddFileAsync() => AddPathAsync(ItemKind.File);
    [RelayCommand] private Task AddFolderAsync() => AddPathAsync(ItemKind.Folder);
    private async Task AddPathAsync(ItemKind kind) => await owner.ExecuteAsync(async () =>
    {
        if (Workspace is not { } workspace) return;
        var path = await owner.Ui.PickPathAsync(kind);
        if (path is null) return;
        var item = new WorkspaceItem { Kind = kind, Name = Path.GetFileName(path.TrimEnd('\\')) };
        item.Path = path;
        workspace.Model.Items.Add(item); workspace.ReloadItems(); owner.Services.Changed();
        owner.RefreshBrowserNotice(workspace);
    });
    [RelayCommand]
    private async Task AddWebsiteAsync() => await owner.ExecuteAsync(async () =>
    {
        if (Workspace is not { } workspace) return;
        var item = await owner.Ui.NewWebsiteAsync();
        if (item is null) return;
        workspace.Model.Items.Add(item); workspace.ReloadItems(); owner.Services.Changed();
        owner.RefreshBrowserNotice(workspace);
    });
    [RelayCommand]
    private Task AddRunningAsync() => AddAppAsync();
}

public sealed record GlyphOption(string Label, string Glyph);

public sealed record ColorOption(string Label, string Value)
{
    /// <summary>The colour list uses an item template, so Narrator reads this text.</summary>
    public override string ToString() => Label;
}

public partial class SaveOpenWindowsViewModel(AppViewModels owner) : ObservableObject
{
    [ObservableProperty] public partial string Name { get; set; } = "Workspace 1";
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string Error { get; set; } = "";
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool IsEmpty => !IsLoading && Candidates.Count == 0;
    public ObservableCollection<CandidateViewModel> Candidates { get; } = [];
    public bool CanSave => !IsLoading && UxDecisions.CanSaveWindows(Candidates.Select(c => (c.Selected, c.CanSelect)));
    public string SaveDisabledReason => CanSave ? "" : IsLoading ? "Wait for windows to finish loading." : "Select at least one window to save.";
    private void UpdateSelection()
    {
        OnPropertyChanged(nameof(CanSave)); OnPropertyChanged(nameof(SaveDisabledReason));
        SaveCommand.NotifyCanExecuteChanged();
    }
    partial void OnNameChanged(string value) => UpdateSelection();
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value) { OnPropertyChanged(nameof(IsEmpty)); UpdateSelection(); }
    [RelayCommand]
    private async Task RefreshAsync() => await owner.ExecuteAsync(async () =>
    {
        IsLoading = true; Error = "";
        try
        {
            var captured = await Task.Run(() => owner.Services.Capture.CaptureOpenWindows());
            // Windows on the current desktop may lack their own number; use the one any of them knows
            // so every current-desktop row reads "Desktop N (current)".
            int? currentDesktop = DesktopLabels.CurrentDesktopIndex(captured.Select(c => c.Window));
            foreach (var old in Candidates) old.PropertyChanged -= CandidateChanged;
            Candidates.Clear();
            // Current desktop first, then each desktop in order; stable inside a desktop.
            foreach (var candidate in captured.OrderBy(c => DesktopLabels.SortKey(c.Window)))
            {
                var row = new CandidateViewModel(candidate, currentDesktop, owner.Services.Windows.DisplayNames.For(candidate.Window.MonitorDevice));
                row.PropertyChanged += CandidateChanged;
                Candidates.Add(row);
            }
            owner.RefreshBrowserNotice();
        }
        finally { IsLoading = false; }
    });
    private void CandidateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CandidateViewModel.Selected)) { UpdateSelection(); owner.RefreshBrowserNotice(); }
    }
    [RelayCommand] private void SelectAll() => Select(true);
    [RelayCommand] private void SelectNone() => Select(false);
    private void Select(bool all)
    {
        foreach (var row in Candidates) row.Selected = UxDecisions.SelectWindow(all, row.CanSelect);
        UpdateSelection();
    }
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        Error = "";
        if (string.IsNullOrWhiteSpace(Name)) { Error = "Enter a workspace name."; return; }
        var selected = Candidates.Where(c => c.Selected && c.CanSelect).ToArray();
        if (selected.Length == 0) { Error = "Select at least one window, or create an empty workspace from Workspaces."; return; }
        List<WorkspaceItem> items = [];
        List<(WorkspaceItem Item, WindowInfo Window)> saved = [];
        foreach (var candidate in selected)
        {
            var item = candidate.Source.Item.Clone();
            if (candidate.IsBrowser && !string.IsNullOrWhiteSpace(candidate.Links))
            {
                if (!LinkValidation.TryParse(candidate.Links, out var urls))
                { Error = "Use a complete http or https link on each line."; return; }
                item.Kind = ItemKind.Website; item.Urls = urls;
            }
            items.Add(item); saved.Add((item, candidate.Source.Window));
        }
        var workspace = SaveCaptured(Name.Trim(), items, saved, Candidates.Select(c => c.Source.Item.Window));
        owner.Edit(workspace);
    }
    internal WorkspaceViewModel SaveCaptured(string name, List<WorkspaceItem> items,
        List<(WorkspaceItem Item, WindowInfo Window)> saved, IEnumerable<SavedWindow?> placements)
    {
        var model = new Workspace { Name = name, Items = items };
        FlowDesk.Core.Layout.WorkspacePlanEditor.FitCaptured(model, placements
            .Where(w => w is not null).Select(w => new MonitorInfo(w!.MonitorDevice, w.MonitorBounds,
                w.MonitorWorkArea, false, 96, w.MonitorName, w.MonitorStableId)).DistinctBy(m => m.Device).ToList());
        var workspace = owner.Add(model);
        // The workspace now owns these exact windows: the first Open reuses them instead of matching
        // identical titles against windows that belong to another workspace.
        SaveOpenWindowsBinding.Bind(owner.Services.Tracker, workspace.Model, saved);
        return workspace;
    }
    [RelayCommand] private void Cancel() => owner.Navigate(AppPage.Workspaces);
}

public partial class CandidateViewModel : ObservableObject
{
    internal CaptureCandidate Source { get; }
    private readonly int? currentDesktopIndex;
    private readonly string monitorName;
    [ObservableProperty] public partial bool Selected { get; set; }
    [ObservableProperty] public partial string Links { get; set; } = "";
    public bool CanSelect => Source.Problem is null;
    public bool HasProblem => Source.Problem is not null;
    public bool HasNoProblem => Source.Problem is null;
    public string Name => Source.Item.Name;
    public string Title => Source.Window.Title;
    public string Position => DesktopLabels.Prefix(Source.Window,
        $"{monitorName} · {Source.Window.Show} · {Source.Window.NormalRect.Width} × {Source.Window.NormalRect.Height}",
        currentDesktopIndex);
    public string Problem => Source.Problem ?? "";
    /// <summary>
    /// Consistent title line; position and unavailable-window reason have their own lines.
    /// </summary>
    public string Secondary => Title.Trim();
    public bool IsBrowser => Source.IsBrowser;
    public string ExePath => Source.Window.ExePath;
    public string ExeName => Source.Window.ExeName;
    public string Aumid => Source.Window.Aumid ?? "";
    /// <summary>Stable id for the trusted real-app script: selects this exact window, not a same-name twin.</summary>
    public string AutomationId => "window-" + Source.Window.Handle.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Glyph => ItemDisplay.Glyph(Source.Item.Kind);
    public CandidateViewModel(CaptureCandidate candidate, int? currentDesktopIndex = null, string monitorName = "Display")
    {
        Source = candidate;
        this.currentDesktopIndex = currentDesktopIndex;
        this.monitorName = monitorName;
        Selected = UxDecisions.InitialWindowSelection;
    }
}

public partial class SettingsViewModel(AppViewModels owner) : ObservableObject
{
    public string[] Themes { get; } = ["System", "Light", "Dark"];
    [ObservableProperty] public partial string Theme { get; set; } = "System";
    [ObservableProperty] public partial bool MinimizePrevious { get; set; } = true;
    [ObservableProperty] public partial double LaunchTimeout { get; set; } = AppSettings.DefaultLaunchTimeoutSeconds;
    [ObservableProperty] public partial bool StartWithWindows { get; set; }
    [ObservableProperty] public partial bool WindowShortcuts { get; set; }
    [ObservableProperty] public partial bool ResizeTouchingWindowsTogether { get; set; } = true;
    [ObservableProperty] public partial bool QuickLook { get; set; }
    [ObservableProperty] public partial string QuickLookConflict { get; set; } = "";
    public bool HasQuickLookConflict => QuickLookConflict.Length > 0;
    private long quickLookChange;
    [ObservableProperty] public partial string TerminalProgram { get; set; } = "";
    [ObservableProperty] public partial string WindowShortcutsStatus { get; set; } = "";
    [ObservableProperty] public partial bool WindowShortcutsDesktopUnavailable { get; set; }
    [ObservableProperty] public partial bool WindowShortcutsBusy { get; set; }
    [ObservableProperty] public partial bool AutoHotkeyRunning { get; set; }
    [ObservableProperty] public partial string ShortcutConflicts { get; set; } = "";
    public bool HasShortcutConflicts => ShortcutConflicts.Length > 0;
    /// <summary>False while a start/stop is pending, so the toggle cannot race its own transition.</summary>
    public bool WindowShortcutsCanToggle => !WindowShortcutsBusy;
    /// <summary>One line for the About card, read from the app assembly.</summary>
    public string VersionText { get; } = $"FlowDesk {AppVersion.Display}";
    /// <summary>Raised after the user turns update checks on or off; the update coordinator decides what to do.</summary>
    public event Action? UpdatePreferenceChanged;
    [ObservableProperty] public partial bool CheckForUpdates { get; set; } = true;
    private bool loading;
    internal void Load()
    {
        loading = true;
        Theme = owner.Services.Settings.Theme;
        MinimizePrevious = owner.Services.Settings.MinimizePrevious;
        LaunchTimeout = AppSettings.ClampLaunchTimeout(owner.Services.Settings.LaunchTimeoutSeconds);
        StartWithWindows = StartupRegistration.IsEnabled();
        WindowShortcuts = owner.Services.Settings.WindowShortcutsEnabled;
        ResizeTouchingWindowsTogether = owner.Services.Settings.ResizeTouchingWindowsTogether;
        QuickLook = owner.Services.Settings.QuickLookEnabled;
        CheckForUpdates = owner.Services.Settings.CheckForUpdates;
        RefreshPaletteSettings();
        LoadHotCornerSettings();
        TerminalProgram = owner.Services.Settings.TerminalProgram ?? "";
        RefreshWindowShortcutsState();
        loading = false; owner.ApplyTheme();
        _ = RefreshAutoHotkeyAsync();
    }

    partial void OnShortcutConflictsChanged(string value) => OnPropertyChanged(nameof(HasShortcutConflicts));
    partial void OnQuickLookConflictChanged(string value) => OnPropertyChanged(nameof(HasQuickLookConflict));
    partial void OnQuickLookChanged(bool value)
    {
        if (loading) return;
        owner.Services.Settings.QuickLookEnabled = value; owner.Services.Changed();
        owner.Hotkeys.RefreshOtherInput();
        _ = ApplyQuickLookAsync(value);
    }
    internal async Task ApplyQuickLookAsync(bool value)
    {
        long change = ++quickLookChange;
        try
        {
            if (owner.Services.QuickLook is { } service) await service.SetEnabledAsync(value);
            string conflict = value ? await Task.Run(QuickLookService.DetectConflicts) : "";
            if (value && owner.Services.Hotkeys.KeyboardHookWarning is { Length: > 0 } warning)
                conflict = string.IsNullOrEmpty(conflict) ? warning : conflict + " " + warning;
            if (change == quickLookChange) QuickLookConflict = conflict;
        }
        catch (Exception)
        {
            if (change != quickLookChange) return;
            loading = true; QuickLook = false; loading = false;
            owner.Services.Settings.QuickLookEnabled = false; owner.Services.Changed();
            owner.ShowStatus("Quick Look could not start. Turn it on again in Settings > More settings to retry.", StatusKind.Warning);
        }
        finally { owner.Hotkeys.RefreshOtherInput(); }
    }

    partial void OnTerminalProgramChanged(string value)
    {
        if (loading) return;
        owner.Services.Settings.TerminalProgram = value;
        owner.Services.Changed();
    }

    [RelayCommand]
    private void UseDefaultTerminal() => TerminalProgram = "";

    partial void OnWindowShortcutsBusyChanged(bool value) { OnPropertyChanged(nameof(WindowShortcutsCanToggle)); owner.Hotkeys.RefreshStatus(); }
    [RelayCommand] private void ManageShortcuts() => owner.Navigate(AppPage.Hotkeys);

    partial void OnWindowShortcutsChanged(bool value)
    {
        if (loading) return;
        if (WindowShortcutsBusy)
        {
            loading = true;
            WindowShortcuts = !value;
            loading = false;
            return;
        }
        owner.Services.Settings.WindowShortcutsEnabled = value;
        owner.RefreshInputPages();
        owner.Services.Changed();
        _ = ApplyWindowShortcutsAsync(value);
    }

    partial void OnResizeTouchingWindowsTogetherChanged(bool value)
    {
        if (loading) return;
        owner.Services.Settings.ResizeTouchingWindowsTogether = value;
        owner.Services.Changed();
    }

    /// <summary>Refreshes the lines under the toggle from the live host and backend.</summary>
    internal void RefreshWindowShortcutsState()
    {
        var hotkeys = owner.Services.Hotkeys;
        string status = hotkeys.DesktopStatus;
        if (hotkeys.IsRunning && !hotkeys.WheelAvailable)
            status += " Wheel shortcuts (Win+Wheel, Win+Shift+Wheel, Win+Alt+Wheel and Alt+Shift+Wheel) are not available: the mouse hook could not be installed.";
        else if (hotkeys.IsRunning && !hotkeys.WinWheelAvailable)
            status += " Win+Wheel, Win+Shift+Wheel and Win+Alt+Wheel are not available. Alt+Shift+Wheel resize remains available.";
        if (hotkeys.KeyboardHookWarning.Length > 0) status += " " + hotkeys.KeyboardHookWarning;
        WindowShortcutsStatus = status;
        WindowShortcutsDesktopUnavailable = !hotkeys.DesktopsAvailable;
        var conflicts = hotkeys.Conflicts;
        ShortcutConflicts = conflicts.Count == 0 ? "" : "In use by another app: " + string.Join(", ", conflicts);
        owner.Hotkeys.RefreshStatus();
    }

    private async Task ApplyWindowShortcutsAsync(bool enabled)
    {
        if (WindowShortcutsBusy) return;
        WindowShortcutsBusy = true;
        try
        {
            if (enabled) await owner.Services.Hotkeys.StartAsync();
            else await owner.Services.Hotkeys.StopAsync();
        }
        catch (Exception ex)
        {
            // Keep the toggle and the saved setting in step with what actually runs.
            loading = true;
            WindowShortcuts = false;
            loading = false;
            owner.Services.Settings.WindowShortcutsEnabled = false;
            owner.RefreshInputPages();
            owner.Services.Changed();
            owner.ShowStatus("Window shortcuts could not start. " + ex.Message, StatusKind.Warning);
        }
        finally
        {
            WindowShortcutsBusy = false;
            RefreshWindowShortcutsState();
            await RefreshAutoHotkeyAsync();
        }
    }

    [RelayCommand]
    private async Task ChooseShortcutsDllAsync()
    {
        if (WindowShortcutsBusy) return;
        WindowShortcutsBusy = true;
        try
        {
            var source = await owner.Ui.PickFileAsync(".dll");
            if (string.IsNullOrEmpty(source)) return;
            string nativeFolder = Path.Combine(owner.Services.Store.Folder, "native");
            string target = Path.Combine(nativeFolder, FlowDesk.Core.Desktops.VirtualDesktopAccessor.DllName);
            if (File.Exists(target) && !await owner.Ui.ConfirmAsync(
                "Replace VirtualDesktopAccessor.dll?",
                "A desktop shortcut file already exists in the FlowDesk data folder. Replace it with the one you chose?",
                "Replace"))
            {
                return;
            }
            await Task.Run(() =>
            {
                Directory.CreateDirectory(nativeFolder);
                string temporary = target + ".tmp";
                try
                {
                    File.Copy(source, temporary, overwrite: true);
                    File.Move(temporary, target, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            });
            await owner.Services.Hotkeys.ReloadBackendAsync();
            RefreshWindowShortcutsState();
            if (!owner.Services.Hotkeys.DesktopsAvailable)
                owner.ShowStatus(owner.Services.Hotkeys.DesktopStatus, StatusKind.Warning);
        }
        catch (Exception ex)
        {
            owner.ShowStatus("The desktop shortcut file could not be installed. " + ex.Message, StatusKind.Error);
        }
        finally
        {
            WindowShortcutsBusy = false;
        }
    }

    /// <summary>AutoHotkey wins over RegisterHotKey, so it is worth telling the user when it runs.</summary>
    private async Task RefreshAutoHotkeyAsync()
    {
        bool running = false;
        try
        {
            running = await Task.Run(() =>
            {
                bool found = false;
                foreach (var process in Process.GetProcesses())
                {
                    try
                    {
                        if (process.ProcessName.StartsWith("AutoHotkey", StringComparison.OrdinalIgnoreCase)) found = true;
                    }
                    catch (Exception) { /* the process may exit while its name is read */ }
                    finally { process.Dispose(); } // dispose every wrapper, including after a match
                }
                return found;
            });
        }
        catch (Exception) { /* process enumeration is best effort */ }
        AutoHotkeyRunning = running;
    }
    partial void OnThemeChanged(string value)
    {
        owner.Services.Settings.Theme = value; owner.ApplyTheme();
        if (!loading) owner.Services.Changed();
    }
    partial void OnCheckForUpdatesChanged(bool value)
    {
        if (loading) return;
        owner.Services.Settings.CheckForUpdates = value;
        owner.Services.Changed();
        UpdatePreferenceChanged?.Invoke();
    }
    partial void OnMinimizePreviousChanged(bool value)
    {
        owner.Services.Settings.MinimizePrevious = value;
        if (!loading) owner.Services.Changed();
    }
    partial void OnLaunchTimeoutChanged(double value)
    {
        // NumberBox can hand over NaN (cleared box), infinity, out-of-range or fractional values.
        // Fall back to the last valid setting, then snap the box to the supported range.
        int seconds = LaunchTimeoutValue.Normalize(value, owner.Services.Settings.LaunchTimeoutSeconds);
        bool wasLoading = loading;
        if (!double.IsFinite(value) || Math.Abs(value - seconds) > 0.001)
        {
            loading = true; LaunchTimeout = seconds; loading = wasLoading;
        }
        owner.Services.Settings.LaunchTimeoutSeconds = seconds;
        if (!wasLoading) owner.Services.Changed();
    }
    partial void OnStartWithWindowsChanged(bool value)
    {
        if (loading) return;
        if (StartupRegistration.SetEnabled(value)) return;
        loading = true; StartWithWindows = !value; loading = false;
        owner.ShowStatus("FlowDesk could not change the Windows startup setting. Check access to your user registry.",
            StatusKind.Error);
    }
    internal void RefreshStartupState()
    {
        bool previous = loading;
        loading = true;
        try { StartWithWindows = StartupRegistration.IsEnabled(); }
        finally { loading = previous; }
    }
    [RelayCommand] private void ReplayTour() => owner.RequestTour();
    [RelayCommand]
    private void OpenReleaseNotes()
    {
        try { AdvancedToolService.OpenLink(AppLinks.Releases); }
        catch (Exception)
        {
            owner.ShowStatus("Release notes could not be opened. Try again from your browser at " + AppLinks.Releases,
                StatusKind.Error);
        }
    }
    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(owner.Services.Store.Folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{owner.Services.Store.Folder}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            owner.ShowStatus("The data folder could not be opened. " + ex.Message, StatusKind.Error);
        }
    }
    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(CrashLog.DefaultDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{CrashLog.DefaultDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            owner.ShowStatus("The log folder could not be opened. " + ex.Message, StatusKind.Error);
        }
    }
}

public static class LinkValidation
{
    public static bool TryParse(string input, out List<string> urls)
    {
        urls = input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct().ToList();
        return urls.Count > 0 && urls.All(s => Uri.TryCreate(s, UriKind.Absolute, out var uri)
            && (uri.Scheme == "https" || uri.Scheme == "http") && !string.IsNullOrWhiteSpace(uri.Host));
    }
}
