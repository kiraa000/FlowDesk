using FlowDesk.App.ViewModels;
using FlowDesk.App.Views;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Palette;
using Microsoft.UI.Dispatching;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService : IDisposable
{
    private readonly AppServices services;
    private readonly AppViewModels vm;
    private readonly Action showMain;
    private readonly Func<Task> quit;
    private readonly DispatcherQueue dispatcher;
    private readonly Func<bool> available;
    private readonly Action<string> notify;
    private readonly Action<PaletteNotice> notifyNotice;
    private readonly PaletteShellIndex index = new();
    private readonly PaletteUsageStore usage;
    private readonly PalettePersonalizationStore personalizationStore;
    private readonly PalettePersonalization personalization;
    private readonly PaletteSessionPins sessionPins = new();
    private readonly RunCommandSource runSource;
    private readonly CustomCommandSource customSource;
    private readonly RegistryPlatform registry;
    private readonly RegistryCommandSource registrySource;
    private readonly CommandPaletteWindow window;
    private readonly ClipboardHistoryService clipboard;
    private readonly PaletteWindowSwitcher switcher;
    private readonly IPaletteSystem system;
    private readonly PaletteFileSource files;
    private long fileDetectionEpoch;
    private CommandItem[] workspaces = [], actions = [];
    private CommandItem[] openWindows = [], systemCommands = [];
    private WebOptions web = new(true, true, WebEngine.Google, "");
    private CustomCommandSettings customCommands = new();
    private readonly Dictionary<string, (Func<bool> Read, Action<bool> Write)> settingToggles;
    private readonly CommandIndex bookmarks = new();
    private readonly PaletteBookmarkReader bookmarkReader = new();
    private BookmarkOptions bookmarkOptions = new();
    private readonly IAiCredentialStore aiCredentials = new AiCredentialStore();
    private AiAvailability ai = new(new(), false);
    private volatile bool calculatorEnabled = true;
    private volatile bool fileSearchEnabled = true;
    private long snapshotEpoch;
    private Task<CommandItem[]>? windowsRead, systemRead;
    private nint capturedTarget;
    private uint capturedProcess;
    private bool disposed;
    public CommandPaletteService(AppServices services, AppViewModels vm, DispatcherQueue dispatcher, Action showMain, Func<Task> quit, Action<PaletteNotice> notify, Func<bool> available)
    {
        this.services = services; this.vm = vm; this.dispatcher = dispatcher; this.showMain = showMain; this.quit = quit;
        this.available = available;
        notifyNotice = notify;
        this.notify = message => notify(new(message));
        settingToggles = BuildSettingToggleBindings();
        usage = new(Path.Combine(services.Store.Folder, "palette-usage.json"));
        personalizationStore = new(Path.Combine(services.Store.Folder, "palette-personalization.json"));
        personalization = new(personalizationStore) { ResolvePin = ResolvePin, ResolveCommand = ResolveCommand };
        runSource = new RunCommandSource(usage, CustomCommandExecutor.RunAsync, usage.SaveAsync, RefreshWindowResults,
            command => window is null ? Task.CompletedTask : window.ShowOutputAsync(command));
        customSource = new CustomCommandSource(() => Volatile.Read(ref customCommands), CustomCommandExecutor.RunAsync);
        registry = new RegistryPlatform();
        registrySource = new RegistryCommandSource(registry, registry, CopyAsync);
        PalettePrefixes.RegistryAvailable = static () => true;
        // RegistryCommandSource is registered as an async source: a cold key read must never hold
        // the fast synchronous batch that the palette publishes first.
        var search = new CommandSearch([
            new WorkspaceCommandSource(() => Volatile.Read(ref workspaces)), new ActionCommandSource(() => Volatile.Read(ref actions)),
              new AppCommandSource(index.Apps), new SettingsCommandSource(target => PaletteShellIndex.LaunchAsync(target, this.notify)),
              new SnapshotCommandSource("Recent files", () => fileSearchEnabled ? index.Recent.Snapshot : []),
              customSource,
              runSource,
              new SnapshotCommandSource("Bookmarks", BookmarkSnapshot, PaletteMode.Bookmarks),
              new AiCommandSource(() => Volatile.Read(ref ai), AskAiAsync),
             CreateContentSource(),
             CreateTimerSource(),
             new SnapshotCommandSource("Open windows", () => Volatile.Read(ref openWindows), PaletteMode.Windows),
             new SnapshotCommandSource("System commands", () => Volatile.Read(ref systemCommands)),
             new CalculatorCommandSource(() => calculatorEnabled, CopyAsync),
             new WebCommandSource(() => Volatile.Read(ref web), target => PaletteShellIndex.LaunchAsync(target, this.notify))
        ], usage, (_, ex) => Log(ex), personalization);
        var slowSources = new List<IAsyncCommandSource> { registrySource };
        window = new(new PaletteStreamingSearch(search, slowSources, (_, ex) => Log(ex), remembered: (query, mode) => usage.Remembered(mode, query)), usage, this.notify);
        // The window's personalization hooks exist on the UI side; the service is their only owner.
        window.TogglePin = TogglePinAsync;
        window.SetAlias = SetAliasAsync;
        window.IsPinned = IsPinned;
        window.AliasFor = AliasFor;
        window.PromoteResults = PromoteResults;
        clipboard = new(window.Handle, ClipboardChanged);
        files = new(usage, CopyAsync, path => clipboard.CopyFile(path), () =>
        { showMain(); vm.OpenAdvancedFromCalm(); return Task.CompletedTask; }, () => window.Handle, PreviewPathAsync, notify: this.notify, askFile: window.AttachPathAsync);
        window.ClosePreview = () => services.QuickLook?.ClosePathPreview(window.Handle) == true;
        window.CopyAnswerText = CopyAsync;
        window.PasteAnswerText = PasteAnswerAsync;
        window.AskAgain = AskAiAsync;
        window.OpenAiChat = () => PaletteShellIndex.LaunchAsync(AiRules.ChatUrl(Volatile.Read(ref ai).Options), this.notify);
        slowSources.Add(files);
        index.FileItem = files.Item;
        switcher = new(services, CopyAsync, this.notify, window.HidePalette);
        system = new PaletteWindowsSystem(services, this.notify);
        index.CopyPath = CopyAsync;
        index.Notify = this.notify;
        window.ModeEnabled = ModeEnabled;
        window.ClipboardEnabled = () => clipboard.History.Enabled;
        window.ClipboardQuery = QueryClipboardV3;
        window.KeysQuery = QueryShortcutSheet;
        window.ClearClipboard = ClearClipboardHistory;
        vm.Settings.ApplyClipboardHistory = SetClipboardAsync;
        vm.Settings.ClearClipboardHistory = ClearClipboardHistory;
        vm.Settings.PaletteSourcesChanged = SourcesChanged;
        vm.Settings.ClearRunHistory = async () =>
        {
            usage.ClearRunHistory();
            try { await Task.Run(usage.SaveAsync); window.RefreshResults(); }
            catch (Exception) { this.notify("Run history could not be saved. Try again."); }
        };
        vm.Settings.ClearSearchMemory = async () =>
        {
            usage.ClearPicks();
            try { await Task.Run(usage.SaveAsync); window.RefreshResults(); }
            catch (Exception) { this.notify("Search memory could not be saved. Try again."); }
        };
        vm.Settings.AiSettingsChanged = RefreshAiSettings;
        RefreshAiSettings();
        index.Apps.Changed += IndexChanged; index.Recent.Changed += IndexChanged;
        bookmarks.Changed += IndexChanged;
        InitializeContent();
        InitializeClipboardV3();
        InitializeConversationHistory();
    }
    /// <summary>
    /// Every palette toggle routes to the Settings/hotkeys view-model property, never the raw
    /// store: those setters own validation, apply and persistence. Ids come from
    /// <see cref="PaletteSettingToggleCatalog"/>; a missing binding simply hides the row.
    /// </summary>
    private Dictionary<string, (Func<bool> Read, Action<bool> Write)> BuildSettingToggleBindings() => new(StringComparer.Ordinal)
    {
        ["quick-look"] = (() => vm.Settings.QuickLook, value => vm.Settings.QuickLook = value),
        ["clipboard-history"] = (() => vm.Settings.ClipboardHistory, value => vm.Settings.ClipboardHistory = value),
        ["hot-corners"] = (() => vm.Settings.HotCorners, value => vm.Settings.HotCorners = value),
        ["auto-game-mode"] = (() => vm.Hotkeys.AutoGameMode, value => vm.Hotkeys.AutoGameMode = value),
        ["lone-win-palette"] = (() => vm.Settings.PaletteWindowsKey, value => vm.Settings.PaletteWindowsKey = value),
        ["window-shortcuts"] = (() => vm.Settings.WindowShortcuts, value => vm.Settings.WindowShortcuts = value),
        ["minimize-previous"] = (() => vm.Settings.MinimizePrevious, value => vm.Settings.MinimizePrevious = value),
        ["resize-touching"] = (() => vm.Settings.ResizeTouchingWindowsTogether, value => vm.Settings.ResizeTouchingWindowsTogether = value),
        ["palette-windows"] = (() => vm.Settings.PaletteWindowsEnabled, value => vm.Settings.PaletteWindowsEnabled = value),
        ["palette-files"] = (() => vm.Settings.PaletteFilesEnabled, value => vm.Settings.PaletteFilesEnabled = value),
        ["palette-edge-bookmarks"] = (() => vm.Settings.PaletteEdgeBookmarks, value => vm.Settings.PaletteEdgeBookmarks = value),
        ["palette-chrome-bookmarks"] = (() => vm.Settings.PaletteChromeBookmarks, value => vm.Settings.PaletteChromeBookmarks = value),
        ["palette-firefox-bookmarks"] = (() => vm.Settings.PaletteFirefoxBookmarks, value => vm.Settings.PaletteFirefoxBookmarks = value),
        ["palette-calculator"] = (() => vm.Settings.PaletteCalculatorEnabled, value => vm.Settings.PaletteCalculatorEnabled = value),
        ["palette-system"] = (() => vm.Settings.PaletteSystemEnabled, value => vm.Settings.PaletteSystemEnabled = value),
        ["palette-web"] = (() => vm.Settings.PaletteWebEnabled, value => vm.Settings.PaletteWebEnabled = value)
    };
    private void IndexChanged() => dispatcher.TryEnqueue(() => { if (!disposed && window.IsOpen) window.RefreshResults(); });
    private void RefreshWindowResults() => dispatcher.TryEnqueue(() => { if (!disposed) window.RefreshResults(); });
    private Task PreviewPathAsync(string path)
    {
        if (services.QuickLook?.Enabled != true) notify("Turn on Quick Look in Settings > More settings to preview files.");
        else if (!services.QuickLook.ShowPath(path, window.Handle)) notify("That file could not be previewed. Try again.");
        return Task.CompletedTask;
    }
    private Task AskAiAsync(string question)
    {
        var configuration = Volatile.Read(ref ai);
        // Only ordinary answers may use the provider's web search; it can take longer than a plain reply.
        return window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials,
            machineContext: MachineContext, webSearch: true, agentInstructions: AgentInstructions()), question);
    }
    /// <summary>A new chat reads the agent file once; its follow-ups reuse that copy.</summary>
    private AiAgentInstructionSnapshot AgentInstructions() => AiAgentInstructionSnapshot.ForFile(services.Store.Folder);
    private void RefreshAiSettings()
    {
        var options = services.Settings.Ai ?? new(); bool saved;
        try { saved = !string.IsNullOrEmpty(aiCredentials.Read(options.Provider)); }
        catch (Exception) { saved = false; }
        Volatile.Write(ref ai, new(options, saved));
        conversationStore?.Configure(options.SaveConversations);
        if (window.IsOpen) window.RefreshResults();
    }
    public async Task InitializeAsync()
    {
        await Task.Run(() => { usage.Load(); personalizationStore.Load(); });
        await services.Hotkeys.SetPaletteAsync(() =>
        {
            // Capture the foreground before dispatch, not after the palette has activated.
            nint target = CommandPaletteWindow.Foreground;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            dispatcher.TryEnqueue(() => Toggle(target, started));
        }, () =>
        {
            nint target = CommandPaletteWindow.Foreground;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            dispatcher.TryEnqueue(() => Toggle(target, started, mode: PaletteMode.Clipboard));
        });
        services.Hotkeys.AppCommand = RunAppShortcut;
        try { await services.Hotkeys.SetPaletteWindowsKeyAsync(services.Settings.PaletteWindowsKey); }
        catch (Exception ex) { Log(ex); notify("Windows-key option unavailable. The regular palette shortcut still works."); }
        if (services.Settings.ClipboardHistoryEnabled)
        {
            try { await SetClipboardAsync(true); }
            catch { services.Settings.ClipboardHistoryEnabled = false; notify("Clipboard history could not start. Turn it on in Settings to retry."); }
        }
    }
    private async Task SetClipboardAsync(bool enabled)
    {
        if (disposed) return;
        if (!enabled)
        {
            // Privacy takes precedence over registration failures: off clears immediately and is never rolled back.
            clipboard.SetEnabled(false); services.Settings.ClipboardHistoryEnabled = false;
            ForgetClipboardSession();
            window.SetMode(PaletteMode.Commands);
            services.Changed();
            await services.Hotkeys.SetDisabledShortcutsAsync(services.Settings.DisabledShortcuts, false);
            return;
        }
        clipboard.SetEnabled(true);
        try
        {
            await services.Hotkeys.SetDisabledShortcutsAsync(services.Settings.DisabledShortcuts, true);
            services.Settings.ClipboardHistoryEnabled = true;
        }
        catch { clipboard.SetEnabled(false); services.Settings.ClipboardHistoryEnabled = false; throw; }
    }
    /// <summary>Clears the live history and every pinned/held row that still carried its text.</summary>
    private void ClearClipboardHistory()
    {
        ForgetClipboardSession();
        clipboard.Clear();
    }
    private Task CopyAsync(string text)
    {
        try { clipboard.Copy(text); notifyNotice(PaletteNotice.Copied(pasteFallback: false)); }
        catch { notify("Clipboard is busy. Try again."); }
        return Task.CompletedTask;
    }
    public void Open() => Toggle(CommandPaletteWindow.Foreground, System.Diagnostics.Stopwatch.GetTimestamp(), onlyOpen: true);
    private void Toggle(nint target, long started, bool onlyOpen = false, PaletteMode mode = PaletteMode.Commands)
    {
        if (disposed || !available()) return;
        if (mode == PaletteMode.Clipboard && !clipboard.History.Enabled) return;
        if (window.IsOpen)
        {
            if (mode is PaletteMode.Clipboard or PaletteMode.Keys && window.Mode != mode) window.SetMode(mode);
            else if (!onlyOpen) window.HidePalette();
            return;
        }
        capturedTarget = target; capturedProcess = CommandPaletteWindow.ProcessOf(target);
        capturedFocus = UiaSelectionReader.CaptureFocusWindow(target);
        window.PreviousAppName = TargetAppName(target, capturedProcess);
        StartFileDetection();
        StartSourceSnapshots(mode);
        Snapshot(capturedTarget, capturedProcess);
        window.Open(target, services.Settings.Theme, started, mode, services.Settings.PaletteMonitor);
    }
    /// <summary>Hotkey-thread entry for app shortcuts. Captures the foreground before dispatch, like the palette.</summary>
    private void RunAppShortcut(string id)
    {
        nint target = CommandPaletteWindow.Foreground;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (id == HotkeyCatalog.ShortcutSheetId) { dispatcher.TryEnqueue(() => Toggle(target, started, onlyOpen: true, mode: PaletteMode.Keys)); return; }
        int slot = HotkeyCatalog.WorkspaceSlot(id);
        if (slot > 0) dispatcher.TryEnqueue(() => _ = OpenWorkspaceSlotAsync(slot));
    }
    private async Task OpenWorkspaceSlotAsync(int slot)
    {
        try
        {
            if (disposed || !available()) return;
            if (vm.IsBusy) { notify("FlowDesk is busy. Try again when the current operation finishes."); return; }
            if (slot > vm.WorkspacesCollection.Count)
            {
                notify(vm.WorkspacesCollection.Count == 0 ? "No workspaces yet. Create one on the Workspaces page."
                    : $"There is no workspace {slot}. You have {FlowDesk.Core.CountText.Format(vm.WorkspacesCollection.Count, "workspace")}.");
                return;
            }
            await vm.OpenAsync(vm.WorkspacesCollection[slot - 1]);
            NotifyProblem();
        }
        catch (Exception ex) { Log(ex); notify("The workspace could not be opened. Try again."); }
    }
    private IReadOnlyList<CommandMatch> QueryShortcutSheet(string text)
    {
        var settings = services.Settings;
        var disabled = new HashSet<string>(settings.DisabledShortcuts, StringComparer.Ordinal);
        bool Enabled(string id) => !disabled.Contains(id) && (id == HotkeyCatalog.GameModeToggleId || id == HotkeyCatalog.PaletteId ||
            (id == HotkeyCatalog.ClipboardId ? settings.ClipboardHistoryEnabled : settings.WindowShortcutsEnabled));
        var rows = ShortcutSheet.Rows(ShortcutRebinding.Effective(settings.ShortcutOverrides), Enabled, text);
        Func<Task> openHotkeys = () => { EnsureIdle(); showMain(); vm.Navigate(vm.IsHotkeysVisible ? AppPage.Hotkeys : AppPage.Settings); return Task.CompletedTask; };
        return rows.Select((row, index) => new CommandMatch(new CommandItem("shortcut:" + row.Id, row.Title,
            row.Enabled ? $"{row.Shortcut} · {row.Group}" : $"{row.Shortcut} · {row.Group} · Off",
            CommandKind.Help, "", openHotkeys, ActionHint: "Change in FlowDesk", RecordUsage: false), 1000 - index, [])).ToArray();
    }
    private bool ModeEnabled(PaletteMode mode) => mode switch
    {
        PaletteMode.Windows => services.Settings.PaletteWindowsEnabled,
        PaletteMode.Calculator => services.Settings.PaletteCalculatorEnabled,
        PaletteMode.Web => services.Settings.PaletteWebEnabled,
        PaletteMode.Files => services.Settings.PaletteFilesEnabled,
        PaletteMode.Bookmarks => services.Settings.PaletteEdgeBookmarks || services.Settings.PaletteChromeBookmarks || services.Settings.PaletteFirefoxBookmarks,
        PaletteMode.Ai => true, // Saved chats remain readable even when no provider key is configured.
        _ => true
    };
    private void SourcesChanged()
    {
        StartFileDetection();
        StartSourceSnapshots(window.IsOpen ? PaletteMode.Commands : PaletteMode.Clipboard);
        if (!window.IsOpen) return;
        if (!ModeEnabled(window.Mode)) window.SetMode(PaletteMode.Commands);
        else window.RefreshResults();
    }
    private void StartFileDetection()
    {
        long epoch = ++fileDetectionEpoch;
        bool enabled = services.Settings.PaletteFilesEnabled;
        fileSearchEnabled = enabled;
        var detected = files.BeginOpen(enabled);
        vm.Settings.PaletteFileBackendStatus = enabled ? "Checking file search…" : "Off";
        _ = PublishFileStatusAsync(detected, epoch, enabled);
    }
    private async Task PublishFileStatusAsync(Task<IPaletteFileBackend?> detected, long epoch, bool enabled)
    {
        IPaletteFileBackend? backend;
        try { backend = await detected.ConfigureAwait(false); }
        catch (Exception) { backend = null; }
        dispatcher.TryEnqueue(() =>
        {
            if (!disposed && epoch == fileDetectionEpoch)
                vm.Settings.PaletteFileBackendStatus = !enabled ? "Off" : backend?.Name ?? "File search needs Everything or Windows Search";
        });
    }
    private void StartSourceSnapshots(PaletteMode mode)
    {
        var settings = services.Settings;
        var options = new BookmarkOptions(settings.PaletteEdgeBookmarks, settings.PaletteChromeBookmarks, settings.PaletteFirefoxBookmarks);
        Volatile.Write(ref bookmarkOptions, options);
        calculatorEnabled = settings.PaletteCalculatorEnabled;
        var custom = settings.CustomCommands ?? new();
        Volatile.Write(ref customCommands, new() { Version = custom.Version, Entries = [.. (custom.Entries ?? []).Where(c => c is not null)] });
        Volatile.Write(ref web, new(settings.PaletteWebEnabled, settings.PaletteWebFallback, settings.PaletteWebEngine, settings.PaletteWebTemplate ?? ""));
        Volatile.Write(ref openWindows, []);
        Volatile.Write(ref systemCommands, []);
        long epoch = ++snapshotEpoch;
        if (mode == PaletteMode.Clipboard && !window.IsOpen) return;
        _ = RefreshBookmarksAsync(options);
        if (settings.PaletteWindowsEnabled)
        {
            if (windowsRead is not { IsCompleted: false }) windowsRead = Task.Run(() => switcher.Snapshot(index.Apps.Snapshot));
            _ = PublishAsync(windowsRead, isWindows: true, epoch);
        }
        if (settings.PaletteSystemEnabled)
        {
            if (systemRead is not { IsCompleted: false }) systemRead = Task.Run(async () => SystemCommands.Create(system, await system.ReadAsync()).ToArray());
            _ = PublishAsync(systemRead, isWindows: false, epoch);
        }
    }
    private IReadOnlyList<CommandItem> BookmarkSnapshot()
    {
        var options = Volatile.Read(ref bookmarkOptions);
        return bookmarks.Snapshot.Where(item => Enum.GetValues<BookmarkBrowser>().Any(browser => options.Enabled(browser) && item.Id.StartsWith("bookmark:" + browser + ":", StringComparison.Ordinal))).ToArray();
    }
    private async Task RefreshBookmarksAsync(BookmarkOptions options)
    {
        try { await bookmarks.RefreshAsync(() => Task.Run<IReadOnlyList<CommandItem>>(() => bookmarkReader.Read(options).Select(BookmarkItem).ToArray())); }
        catch (Exception) { /* An inaccessible browser profile must not erase the last usable snapshot. */ }
    }
    private CommandItem BookmarkItem(BookmarkEntry bookmark)
    {
        Func<Task> open = () => CustomCommandExecutor.RunAsync(new(bookmark.Profile.Executable,
            bookmark.Profile.Arguments + " " + CustomCommandRules.Quote(bookmark.Url), false));
        return new(bookmark.Id, bookmark.Title, bookmark.Subtitle, CommandKind.Bookmark, bookmark.Profile.Executable, open,
            Synonyms: bookmark.Url, NamedActions: [new("Open in " + bookmark.Profile.Browser + " · " + bookmark.Profile.Name, open, "\uE774", "Enter"),
                new("Open in default browser", () => PaletteShellIndex.LaunchAsync(bookmark.Url, notify), "\uE774", "Ctrl+Enter"),
                new("Copy URL", () => CopyAsync(bookmark.Url), "\uE8C8")]);
    }
    private async Task PublishAsync(Task<CommandItem[]> load, bool isWindows, long epoch)
    {
        try
        {
            var items = await load.ConfigureAwait(false);
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || !window.IsOpen || epoch != snapshotEpoch) return;
                if (isWindows) Volatile.Write(ref openWindows, items);
                else Volatile.Write(ref systemCommands, items);
                if (window.Mode == PaletteMode.Commands || (isWindows && window.Mode == PaletteMode.Windows)) window.RefreshResults();
            });
        }
        catch (Exception ex) { Log(ex); }
    }
    private void Snapshot(nint target, uint targetProcess)
    {
        bool hasTarget = PaletteTargetRules.IsAppTarget(targetProcess, (uint)services.Windows.OwnProcessId, CommandPaletteWindow.ClassOf(target)) && CommandPaletteWindow.ProcessOf(target) == targetProcess;
        // UI-owned VMs are read once, then only immutable arrays are searched on background threads.
        CommandItem[] workspaceItems = vm.IsBusy ? [] : vm.WorkspacesCollection.Select(w => new CommandItem("workspace:" + w.Model.Id,
            "Switch to " + w.Name, $"Workspace · {FlowDesk.Core.CountText.Format(w.Model.Items.Count, "item")}", CommandKind.Workspace, "\uE8A1",
            async () => { EnsureIdle(); await vm.OpenAsync(w); NotifyProblem(); },
            () => { EnsureIdle(); showMain(); vm.Edit(w); return Task.CompletedTask; }, w.Name)).ToArray();
        Volatile.Write(ref workspaces, workspaceItems);
        var list = new List<CommandItem>();
        if (clipboard.History.Enabled)
            list.Add(new("action:clipboard-history", "Clipboard history", "Search text copied during this session", CommandKind.Action, "\uE8A5",
                () => { window.SetMode(PaletteMode.Clipboard); return Task.CompletedTask; }, ActionHint: "Open", KeepsPaletteOpen: true));
        var state = new PaletteActionState(vm.IsBusy, vm.Focus.IsRunning, vm.Focus.CanStart, services.Settings.WindowShortcutsEnabled, hasTarget);
        void Add(string id, string title, Func<Task> run, string glyph = "\uE8A7", string hint = "Run") =>
            list.Add(new("action:" + id, title, "FlowDesk action", CommandKind.Action, glyph, run, ActionHint: hint));
        foreach (var page in new[] { AppPage.Workspaces, AppPage.Focus, AppPage.Calm, AppPage.Hotkeys, AppPage.Advanced, AppPage.Settings })
        {
            if (page == AppPage.Hotkeys && !vm.IsHotkeysVisible) continue;
            if (page == AppPage.Advanced && !vm.IsAdvancedVisible) continue;
            Add("page-" + page, "Open FlowDesk · " + (page == AppPage.Calm ? "Calm Windows" : page.ToString()),
                () => { EnsureIdle(); showMain(); vm.Navigate(page); return Task.CompletedTask; }, "\uE80F", "Open");
        }
        foreach (var tool in FlowDesk.Core.Advanced.AdvancedTools.PaletteTools(vm.IsAdvancedVisible,
            vm.Advanced.Tools.Where(t => t.Installed).Select(t => t.Tool.Id)))
        {
            var card = vm.Advanced.Tools.Single(t => t.Tool.Id == tool.Id);
            string title = tool.Id == "Microsoft.PowerToys" ? "PowerToys" : tool.Name;
            Add("advanced-" + tool.Id, "Open " + title, async () =>
            {
                EnsureIdle();
                if (!vm.IsAdvancedVisible) return; // Snapshot may outlive the setting.
                await vm.Advanced.OpenAsync(card);
                if (card.Message is { } message) notify(message);
            }, "\uE90F", "Open");
        }
        if (!vm.IsBusy)
        {
            Add("arrange-windows", "Arrange open windows", async () =>
            { EnsureIdle(); showMain(); await vm.Workspaces.ArrangeWindowsCommand.ExecuteAsync(null); }, "\uE8A9");
            Add("calm-check", "Run check-up", async () => { EnsureIdle(); showMain(); vm.Navigate(AppPage.Calm); await vm.Calm.RunCheckCommand.ExecuteAsync(null); }, "\uE8BE");
            Task OpenFocusSetup()
            {
                EnsureIdle(); showMain(); vm.Navigate(AppPage.Focus); return Task.CompletedTask;
            }
            list.AddRange(PaletteFocusCommands.Create(state, async duration =>
            {
                EnsureIdle();
                if (!vm.Focus.CanStart) { await OpenFocusSetup(); return; }
                vm.Focus.Duration = duration; await vm.Focus.StartCommand.ExecuteAsync(null);
                if (!vm.Focus.IsRunning) notify("Focus could not start. Open the Focus page to check your session.");
            }, OpenFocusSetup, async () => { EnsureIdle(); showMain(); await vm.Focus.EndSessionAsync(); }));
            Add("save-workspace", "Save open windows as workspace", async () =>
            { EnsureIdle(); showMain(); await vm.Workspaces.NewFromWindowsCommand.ExecuteAsync(null); }, "\uE74E", "Save");
            Add("export-settings", "Export FlowDesk settings", async () =>
            {
                EnsureIdle();
                if (vm.Settings.ExportTransfer is not { } export) return;
                showMain();
                await export();
            }, "\uE896", "Export");
            Add("import-settings", "Import FlowDesk settings", async () =>
            {
                EnsureIdle();
                if (vm.Settings.ImportTransfer is not { } import) return;
                showMain();
                await import();
            }, "\uE8E5", "Import");
            if (PaletteActionRules.Applies("layout", state))
                foreach (var layout in vm.Layouts.Presets)
                    Add("layout-" + layout.Preset, "Apply layout " + layout.Name, async () =>
                    {
                        EnsureIdle();
                        await vm.ExecuteAsync(async () =>
                        {
                            var results = await Task.Run(() =>
                            {
                                var active = services.Windows.Get((long)target);
                                if (active is null || CommandPaletteWindow.ProcessOf(target) != targetProcess ||
                                    !PaletteTargetRules.IsAppTarget(targetProcess, (uint)services.Windows.OwnProcessId, active.ClassName))
                                    throw new InvalidOperationException("The previous window is no longer available.");
                                return services.Layouts.Apply(layout.Preset, [active], active.MonitorDevice);
                            });
                            int placed = results.Count(r => r.Outcome == FlowDesk.Core.Windows.PlaceOutcome.Ok);
                            vm.ShowStatus($"Placed {placed} of {FlowDesk.Core.CountText.Format(results.Count, "window") }.", placed == results.Count ? StatusKind.Success : StatusKind.Warning);
                        });
                        NotifyProblem();
                    }, "\uECA5", "Apply");
            if (PaletteActionRules.Applies("pause-shortcuts", state))
                Add("pause-shortcuts", services.Hotkeys.ShortcutRuntime.Paused ? "Resume window shortcuts" : "Pause window shortcuts",
                    () => { services.Hotkeys.TogglePause(); return Task.CompletedTask; }, "\uE769");
            Add("game-mode", services.Hotkeys.GameMode ? "Turn off game mode" : "Turn on game mode",
                async () => { EnsureIdle(); await services.Hotkeys.ToggleGameModeAsync(); }, "\uE7FC");
            list.AddRange(PaletteSettingToggleCommands.Create(PaletteSettingToggleCatalog.All,
                id => settingToggles.TryGetValue(id, out var binding) && binding.Read(),
                (id, value) => { EnsureIdle(); if (settingToggles.TryGetValue(id, out var binding)) binding.Write(value); },
                id => settingToggles.ContainsKey(id)));
            list.AddRange(PaletteWorkspaceCommands.Create(
                vm.WorkspacesCollection.Select(w => new PaletteWorkspaceTarget(w.Model.Id, w.Name)).ToArray(),
                RenameWorkspaceAsync, DeleteWorkspaceAsync));
            Add("quit", "Quit FlowDesk", async () => { EnsureIdle(); showMain(); await quit(); }, "\uE7E8", "Quit");
        }
        Volatile.Write(ref actions, list.ToArray());
    }
    /// <summary>
    /// The palette has no inline text input yet, so rename opens the existing workspace editor
    /// (the name field lives there). The workspace is resolved by id when the row runs.
    /// </summary>
    private Task RenameWorkspaceAsync(string id)
    {
        EnsureIdle();
        if (vm.WorkspacesCollection.FirstOrDefault(w => w.Model.Id == id) is not { } workspace)
        { notify("That workspace is no longer available."); return Task.CompletedTask; }
        showMain(); vm.Edit(workspace);
        return Task.CompletedTask;
    }
    /// <summary>Delete runs the existing view-model flow, including its confirmation and undo offer.</summary>
    private Task DeleteWorkspaceAsync(string id)
    {
        EnsureIdle();
        if (vm.WorkspacesCollection.FirstOrDefault(w => w.Model.Id == id) is not { } workspace)
        { notify("That workspace is no longer available."); return Task.CompletedTask; }
        showMain();
        return vm.DeleteAsync(workspace);
    }
    private void EnsureIdle() { if (disposed || !available() || vm.IsBusy) throw new InvalidOperationException("FlowDesk is busy. Try again when the current operation finishes."); }
    private void NotifyProblem()
    {
        // Existing workspace/layout commands report failures inline rather than throwing. Surface those
        // through the same notification path when the palette ran them with the main window hidden.
        if (vm.StatusKind is StatusKind.Warning or StatusKind.Error) notify(vm.StatusMessage);
    }
    private static void Log(Exception ex) => new CrashLog().TryWrite(CrashSource.Activation, ex);
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        // Drop every clipboard-derived title/closure and all session-only result delegates before the
        // window and history teardown; nothing here is persisted.
        ForgetClipboardSession();
        sessionPins.Clear();
        PalettePrefixes.RegistryAvailable = null;
        index.Apps.Changed -= IndexChanged; index.Recent.Changed -= IndexChanged;
        bookmarks.Changed -= IndexChanged;
        vm.Settings.ApplyClipboardHistory = null; vm.Settings.ClearClipboardHistory = null; vm.Settings.PaletteSourcesChanged = null;
        vm.Settings.ClearRunHistory = null;
        vm.Settings.ClearSearchMemory = null;
        vm.Settings.AiSettingsChanged = null;
        vm.Settings.ClearAiConversations = null;
        DisposeClipboardV3(); DisposeContent(); DisposeTimers();
        clipboard.Dispose(); window.Shutdown(); index.Dispose();
    }
}
