using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Docking;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Storage;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.Services;

// UI owns mutable state. Save workers receive immutable snapshots; a single writer orders writes.
public sealed class AppServices : ObservableObject, IDisposable
{
    // One desktop backend for the whole app: capture/restore and the optional window shortcuts borrow it.
    // Its DLL stays unloaded until LoadAsync reloads it, so startup never depends on the backend.
    public VirtualDesktopService Desktops { get; } = new();
    public Win32WindowSystem Windows { get; }
    public SessionTracker Tracker { get; } = new();
    public WorkspaceCapture Capture { get; }
    public WorkspaceRestorer Restorer { get; }
    public RoamingWindows Roaming { get; }
    public WorkspaceSwitcher Switcher { get; }
    public LayoutApplier Layouts { get; }
    public FocusWatcher Focus { get; }
    public FlowDesk.Core.Contexts.IAudioOutput AudioOutput { get; }
    public FlowDesk.Core.Contexts.IDoNotDisturb DoNotDisturb { get; }
    public JsonStore Store { get; } = new();
    public FocusStatsStore FocusStatsStore { get; }
    public FocusStatsData Stats { get; private set; } = new();
    public HotkeyService Hotkeys { get; }
    public QuickLookService? QuickLook { get; set; }
    public HotCornerService? HotCorners { get; set; }
    public PaletteTimerService PaletteTimers { get; }
    public DockingAutoRestore Docking { get; }
    public PlacementService Placement { get; }
    public FlowDeskData Data { get; private set; } = new();
    public AppSettings Settings { get; private set; } = new();
    public string? RecoveryMessage { get; private set; }
    public event Action<string>? SaveFailed;
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly object statsGate = new();
    private Task statsWrite = Task.CompletedTask;
    private CancellationTokenSource? debounce;
    private Task<bool> pending = Task.FromResult(true);
    public bool LastSaveSucceeded { get; private set; } = true;
    private bool settingsWereSaved = true;
    private string SettingsPath => Path.Combine(Store.Folder, "app-settings.json");
    private bool disposed;
    private bool transferring;
    private RecoverableJsonFile? settingsRecovery;
    private readonly ImportUndoState<ImportUndo> importUndoState = new();
    public event Action? ImportUndoInvalidated { add => importUndoState.Invalidated += value; remove => importUndoState.Invalidated -= value; }
    public event Action? StateChanged;
    public event Action? SettingsReplaced;
    private void InvalidateImportUndo() { importUndoState.Invalidate(); StateChanged?.Invoke(); }
    internal void ArmImportUndo(ImportUndo undo) => importUndoState.Arm(undo);

    public AppServices()
    {
        Windows = new(Desktops);
        FocusStatsStore = new(Store.Folder);
        PaletteTimers = new(Store.Folder);
        Hotkeys = new(Store.Folder, Desktops);
        Hotkeys.TerminalProgram = () => Settings.TerminalProgram;
        Capture = new(Windows, Tracker);
        var focusSites = new FocusSiteAccess(Windows);
        Focus = new(Windows, onError: LogContextFailure, foreground: focusSites, tabs: focusSites, input: focusSites,
            siteDiagnostic: FocusSiteDiagnostics.Enabled ? FocusSiteDiagnostics.Write : null);
        Roaming = new(Windows, Desktops, new SingleWindowMemory(Path.Combine(Store.Folder, "single-window-apps.json")),
            () => Hotkeys.GameMode, Focus.BlocksRoaming,
            pinnedWindows: new PinnedWindowRegistry(Path.Combine(Store.Folder, "pinned-windows.json")),
            diagnostic: Hotkeys.RecordRoaming);
        Restorer = new(Windows, new ShellLauncher(), Tracker, desktops: Desktops, roaming: Roaming);
        Switcher = new(Windows, Tracker, Capture, Restorer);
        Layouts = new(Windows);
        AudioOutput = new AudioOutputService(LogContextFailure);
        DoNotDisturb = new DoNotDisturbService(LogContextFailure);
        Docking = new DockingAutoRestore(Windows, () => Data.Workspaces, () => Settings,
            () => Switcher.ActiveWorkspaceId,
            () => Focus.State is { Paused: false, Strictness: FocusStrictness.Strict } state && state.EndsAt > DateTimeOffset.UtcNow,
            () => Hotkeys.GameMode,
            message => AppendServiceLog("monitors.log", message));
        Placement = new PlacementService(Windows, Tracker, () => Data.Workspaces, Focus,
            message => AppendServiceLog("placement.log", message));
    }

    /// <summary>Fixed-schema service diagnostics: counts, decisions and rule indexes only; never names or paths.</summary>
    private void AppendServiceLog(string file, string message)
    {
        try
        {
            Directory.CreateDirectory(Store.Folder);
            File.AppendAllText(Path.Combine(Store.Folder, file),
                $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch (Exception) { /* diagnostics must never fail the feature */ }
    }

    internal void LogContextFailure(Exception ex)
    {
        // No device identifiers, profile contents or exception messages in diagnostics.
        try { Directory.CreateDirectory(Store.Folder); File.AppendAllText(Path.Combine(Store.Folder, "contexts.log"),
            $"{DateTimeOffset.UtcNow:O} {ex.GetType().Name} HRESULT=0x{ex.HResult:X8}{Environment.NewLine}"); }
        catch (Exception) { /* A context diagnostic must never fail the workspace switch. */ }
    }

    /// <summary>Loads the desktop backend off the UI thread before anything captures or restores windows.</summary>
    private Task ReloadDesktopsAsync() => Task.Run(() => Desktops.Reload(AppContext.BaseDirectory, Store.Folder));

    /// <summary>The window (and the app) owns the desktop backend; the borrowed shortcuts service does not.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Docking.Dispose();
        Placement.Dispose();
        Roaming.Dispose();
        Desktops.Dispose();
    }
    public async Task LoadAsync()
    {
        var loaded = await Task.Run(() =>
        {
            Windows.GetMonitors(); // Seed shared position-based names before any page builds rows.
            var data = Store.Load(out var recovered);
            AppSettings settings = new();
            string? warning;
            if (Store.SavedByNewerVersion)
                warning = JsonStore.NewerVersionMessage; // one notice; the file is kept untouched and reads are read-only
            else
                warning = recovered is null ? null
                    : "Your data file was damaged; the last good copy was loaded where available. Check your workspaces.";
            if (!Store.CanSave && !Store.SavedByNewerVersion)
                warning += " Saving is disabled because the unreadable data file could not be backed up.";
            settingsRecovery = new(SettingsPath);
            settings = settingsRecovery.Load(p => AppSettings.FromJson(File.ReadAllText(p)), () => new AppSettings(), out var settingsRecovered);
            if (settingsRecovered is not null)
                warning = (warning is null ? "" : warning + "\n") +
                    "Your app settings file was damaged; the last good copy was loaded where available. Check Settings.";
            if (!settingsRecovery.CanSave)
                warning += " Saving is disabled because the unreadable settings file could not be backed up.";
            var stats = FocusStatsStore.Load(out var statsRecovered);
            FocusStats.Trim(stats, FocusStats.DayOf(DateTimeOffset.Now));
            if (statsRecovered is not null)
                warning = (warning is null ? "" : warning + "\n") +
                    "Your focus history was damaged; a fresh history was started.";
            return (data, settings, stats, warning);
        });
        Data = loaded.data; Settings = loaded.settings; Stats = loaded.stats; RecoveryMessage = loaded.warning;
        settingsWereSaved = settingsRecovery?.CanSave ?? true;
        DockingSignatureOwnership.Prune(Settings.WorkspaceMonitorSignatures, Data.Workspaces.Select(w => w.Id));
        Placement.SetRules(Settings.PlacementRules);
        Hotkeys.SetResizeTouchingWindowsTogether(Settings.ResizeTouchingWindowsTogether);
        Hotkeys.SetDiagnostics(Settings.ShortcutDiagnostics);
        Settings.DisabledShortcuts = new FlowDesk.Core.Hotkeys.ShortcutPolicy(Settings.DisabledShortcuts).DisabledIds.ToList();
        Settings.ShortcutOverrides = FlowDesk.Core.Hotkeys.ShortcutRebinding.Normalize(Settings.ShortcutOverrides, message =>
        {
            try { File.AppendAllText(Path.Combine(Store.Folder, "shortcut-settings.log"), DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine); }
            catch (Exception) { /* diagnostics must never prevent startup */ }
        });
        await Hotkeys.SetBindingsAsync(Settings.DisabledShortcuts, Settings.ShortcutOverrides);
        // Load the shared backend before the first capture/restore. A missing or older DLL is not an
        // error: the service stays available for status text and capture falls back to the COM read.
        await ReloadDesktopsAsync();
        // A previous run may have crashed while windows were pinned and could not unpin them on exit.
        await Task.Run(() => Roaming.ReleasePreviousRunWindows());
        await Task.Run(() => MachineNotesService.Refresh(Store.Folder, Windows));
        if (File.Exists(Path.Combine(Store.Folder, "ai-settings-undo.json")))
            RecoveryMessage = (RecoveryMessage is null ? "" : RecoveryMessage + "\n") +
                "Previous AI settings changes can be undone. Search ‘Undo AI settings changes’ in the palette.";
    }
    /// <summary>Adds a finished session to the in-memory history and writes a snapshot off the UI thread.</summary>
    internal void RecordFocusSession(FocusSessionSummary session)
    {
        lock (statsGate)
        {
            // Publish a fresh snapshot so a UI refresh never enumerates a list another thread appends to.
            Stats = FocusStats.Record(FocusStats.Copy(Stats), session, FocusStats.DayOf(DateTimeOffset.Now));
            var snapshot = FocusStats.Copy(Stats);
            var previous = statsWrite;
            // Chain writes so two quickly finished sessions cannot land on disk in reverse order.
            statsWrite = Task.Run(async () =>
            {
                try { await previous; } catch (Exception) { /* an earlier failure must not block later writes */ }
                try { await FocusStatsStore.SaveAsync(snapshot); }
                catch (Exception) { /* the session stays usable when the history file cannot be written */ }
            });
        }
    }

    public void Changed(bool immediate = false)
    {
        if (transferring) return;
        Placement.SetRules(Settings.PlacementRules);
        Hotkeys.SetResizeTouchingWindowsTogether(Settings.ResizeTouchingWindowsTogether);
        Hotkeys.SetDiagnostics(Settings.ShortcutDiagnostics);
        InvalidateImportUndo();
        debounce?.Cancel(); debounce = new();
        pending = PersistAsync(SnapshotData(), JsonSerializer.Serialize(Settings, JsonStore.Options), immediate, debounce.Token);
    }

    /// <summary>
    /// Persists the current state now (no debounce) and reports whether it reached disk. Autosave uses this so
    /// the "saved" indicator only appears after a successful write; ordinary edits keep their short debounce.
    /// </summary>
    public Task<bool> SaveNowAsync()
    {
        if (transferring) return Task.FromResult(false);
        InvalidateImportUndo();
        // Drop a pending debounced write (its snapshot is older) but never cancel a save already in flight:
        // a later Changed write queues behind it on the same writer, so the newest snapshot still wins.
        debounce?.Cancel(); debounce = null;
        return PersistAsync(SnapshotData(), JsonSerializer.Serialize(Settings, JsonStore.Options), immediate: true, CancellationToken.None);
    }

    private FlowDeskData SnapshotData() =>
        JsonSerializer.Deserialize<FlowDeskData>(JsonSerializer.Serialize(Data, JsonStore.Options), JsonStore.Options)!;

    private async Task<bool> PersistAsync(FlowDeskData snapshot, string settings, bool immediate, CancellationToken token)
    {
        try
        {
            if (!immediate) await Task.Delay(500, token);
            await writer.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                // Workspace data and settings are independent: a settings file that cannot be written is
                // skipped and reported by name, without undoing the workspace save.
                var result = await Task.Run(() => AppStateWriter.SaveAsync(Store, snapshot, SettingsPath, settings, settingsRecovery));
                LastSaveSucceeded = result.DataSaved;
                if (!result.SettingsSaved && settingsWereSaved && result.SettingsError is { } settingsError)
                    SaveFailed?.Invoke(settingsError);
                settingsWereSaved = result.SettingsSaved;
                return result.DataSaved;
            }
            finally { writer.Release(); }
        }
        catch (OperationCanceledException) { LastSaveSucceeded = false; return false; }
        catch (Exception ex)
        {
            bool wasSucceeding = LastSaveSucceeded;
            LastSaveSucceeded = false;
            if (wasSucceeding)
                SaveFailed?.Invoke("Changes could not be saved. Check access to the data folder and try again. " + ex.Message);
            return false;
        }
    }
    public async Task FlushAsync() { Changed(true); await pending; }

    internal sealed record ImportUndo(ImportBackup Backup, FlowDeskData Data, AppSettings Settings);
    internal async Task<ImportUndo> ImportAsync(TransferPlan plan)
    {
        if (transferring) throw new InvalidOperationException("An import is already in progress.");
        // Quiesced caller owns UI state; drain earlier snapshots before capturing the backup.
        if (!await SaveNowAsync()) throw new IOException("Your current data could not be saved. Import was cancelled.");
        transferring = true; debounce?.Cancel();
        await writer.WaitAsync();
        try
        {
            var beforeData = SnapshotData(); var beforeSettings = AppSettings.FromJson(Settings.ToJson());
            var backup = await Task.Run(() => ImportBackup.Create(Store.Folder));
            try
            {
                await Task.Run(async () =>
                {
                    settingsRecovery?.EnsureCanSave();
                    await Store.SaveAsync(plan.Data);
                    ImportBackup.AtomicWrite(SettingsPath, System.Text.Encoding.UTF8.GetBytes(plan.Settings.ToJson()));
                });
            }
            catch
            {
                await Task.Run(backup.Restore);
                throw;
            }
            Data = plan.Data; Settings = plan.Settings;
            DockingSignatureOwnership.Prune(Settings.WorkspaceMonitorSignatures, Data.Workspaces.Select(w => w.Id));
            Placement.SetRules(Settings.PlacementRules);
            SettingsReplaced?.Invoke();
            Hotkeys.SetResizeTouchingWindowsTogether(Settings.ResizeTouchingWindowsTogether);
            return new(backup, beforeData, beforeSettings);
        }
        finally { writer.Release(); transferring = false; }
    }
    internal async Task UndoImportAsync(ImportUndo undo)
    {
        if (transferring) throw new InvalidOperationException("An import is already in progress.");
        if (!importUndoState.IsCurrent(undo)) throw new InvalidOperationException("Import undo expired after a later change.");
        transferring = true; debounce?.Cancel();
        await writer.WaitAsync();
        try
        {
            await Task.Run(undo.Backup.Restore);
            InvalidateImportUndo();
            Data = undo.Data; Settings = undo.Settings;
            DockingSignatureOwnership.Prune(Settings.WorkspaceMonitorSignatures, Data.Workspaces.Select(w => w.Id));
            Placement.SetRules(Settings.PlacementRules);
            SettingsReplaced?.Invoke();
            Hotkeys.SetResizeTouchingWindowsTogether(Settings.ResizeTouchingWindowsTogether);
        }
        finally { writer.Release(); transferring = false; }
    }

    // Snapshot on the UI thread; the shutdown writer must not need that dispatcher to finish.
    // Windows may terminate us after WM_ENDSESSION, so give atomic persistence a bounded opportunity.
    public void FlushForSessionEnd()
    {
        debounce?.Cancel();
        var data = SnapshotData();
        var settings = JsonSerializer.Serialize(Settings, JsonStore.Options);
        try { Task.Run(() => PersistAsync(data, settings, true, CancellationToken.None)).Wait(TimeSpan.FromSeconds(1)); }
        catch (Exception) { /* Never veto Windows shutdown for a storage failure. */ }
    }
}
