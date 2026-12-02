using System.Globalization;
using System.Text;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private AiSafeActionExecutor? safeExecutor;
    private CancellationTokenSource? planRequest;
    private CancellationTokenSource? planRun;
    private AiActionPlan? currentPlan;
    private string safePlanBody = "";
    private string[] emojiRecent = [], emojiPinned = [];
    private bool safePlanReported;
    private AiSettingsTransaction? settingsTransaction;
    private readonly IAiWindowsSettingsBackend windowsSettings = new WindowsAiSettingsBackend();
    private IReadOnlyList<AiSettingChange> preparedSettings = [];
    private bool settingsBatchApplied;

    private PaletteSnippetSource? snippetSource;

    private ICommandSource CreateContentSource()
    {
        snippetSource = new PaletteSnippetSource(
            () => (services.Settings.Snippets ?? []).Where(snippet => snippet is not null).ToArray(),
            PasteTextAsync,
            CopyAsync,
            message => notify(message));
        var source = new PaletteContentSource([
            new AiTextCommandSource(ShowAiTextPreviewAsync),
            new AiSelectionCommandSource(ShowSelectionPreviewAsync),
            new AiTemplateCommandSource(() => services.Settings.AiCommands.Entries.ToArray(), PreviewAiCommandAsync),
            new AiSafeActionCommandSource(request => { PlanSafeActions(request); return Task.CompletedTask; }),
            new AiFileFindCommandSource(words => window.PreviewAiFindAsync(words)),
            new SnapshotCommandSource("AI settings undo", () => settingsTransaction?.HasUndo == true
                ? [new CommandItem("action:undo-ai-settings", "Undo AI settings changes", "Restore the previous Windows settings, including after a restart",
                    CommandKind.Action, "\uE7A7", UndoAiSettingsAsync, Synonyms: "undo restore mouse keyboard settings", KeepsPaletteOpen: true, RecordUsage: false)] : []),
            snippetSource,
            new OfflineContentSource(new OfflineContentCallbacks(
                CopyAsync,
                PasteTextAsync,
                () => EmojiIdsWithUsage(() => Volatile.Read(ref emojiRecent)),
                () => EmojiIdsWithUsage(() => Volatile.Read(ref emojiPinned)),
                RecordEmojiRecentAsync,
                ToggleEmojiPinnedAsync))
        ], ShowColorPreviewAsync);
        return source;
    }

    private void InitializeContent()
    {
        settingsTransaction = new(windowsSettings, Path.Combine(services.Store.Folder, "ai-settings-undo.json"));
        safeExecutor = new AiSafeActionExecutor(services, vm, index.Apps, system,
            () => capturedTarget, () => capturedProcess, ReportSafeAction,
            action => settingsBatchApplied && (action.Kind == AiSafeActionKind.Theme
                ? preparedSettings.Any(c => c.Id is "app_theme" or "windows_theme")
                : preparedSettings.Any(c => c.Id == action.Setting)));
        window.HandleAiSafeRequest = InterceptAiSafeRequestAsync;
        window.FileFindProvider = () =>
        {
            var configuration = Volatile.Read(ref ai);
            // No PC context, catalogues, history or web-search tools in file-finder requests.
            return (configuration.Configured ? new PaletteAiProvider(configuration.Options, aiCredentials) : null, configuration.Options.Model);
        };
        window.FindLocalFiles = (filter, token) => fileSearchEnabled ? files.FindAsync(filter, token) : throw new InvalidOperationException("Files are disabled.");
        window.ContentPreviewClosed = OnContentPreviewClosed;
        vm.Settings.ContentSettingsChanged += OnContentSettingsChanged;
        RefreshEmojiSnapshots();
    }

    private void DisposeContent()
    {
        selectionRead?.Cancel();
        planRequest?.Cancel(); planRequest?.Dispose(); planRequest = null;
        planRun?.Cancel(); planRun?.Dispose(); planRun = null;
        currentPlan?.Cancel(); currentPlan = null;
        safeExecutor = null;
        window.HandleAiSafeRequest = null; window.ContentPreviewClosed = null;
        window.FileFindProvider = null; window.FindLocalFiles = null;
        vm.Settings.ContentSettingsChanged -= OnContentSettingsChanged;
    }

    private void OnContentSettingsChanged()
    {
        RefreshEmojiSnapshots();
        if (!disposed && window.IsOpen) window.RefreshResults();
    }

    private void RefreshEmojiSnapshots()
    {
        Volatile.Write(ref emojiRecent, (services.Settings.EmojiRecent ?? []).ToArray());
        Volatile.Write(ref emojiPinned, (services.Settings.EmojiPinned ?? []).ToArray());
    }

    /// <summary>
    /// The Recent rule in CommandSearch hides RecordUsage rows until their id has usage. Stored emoji
    /// ids are seeded lazily here (after usage.Load in the main service) so old recents/pins stay
    /// visible. Only the safe emoji id is written to the local usage store; no content and no I/O.
    /// </summary>
    private IReadOnlyList<string> EmojiIdsWithUsage(Func<string[]> snapshot)
    {
        string[] ids = snapshot();
        if (!disposed)
            foreach (string id in ids) SeedEmojiUsage(id);
        return ids;
    }

    private void SeedEmojiUsage(string id)
    {
        if (!ValidEmojiId(id) || usage.Get(id).Count > 0) return;
        usage.Record(id, DateTimeOffset.UtcNow);
    }

    private void RecordEmojiUsage(string id)
    {
        usage.Record(id, DateTimeOffset.UtcNow);
        _ = SaveUsageSafelyAsync();
    }

    private async Task SaveUsageSafelyAsync()
    {
        try { await usage.SaveAsync(); } catch (Exception) { }
    }

    private bool ValidEmojiId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > AppSettings.MaxEmojiIdLength || !id.StartsWith("emoji:", StringComparison.Ordinal))
            return false;
        try { return EmojiCatalog.Shared.Find(id) is not null; }
        catch (Exception) { return false; }
    }

    private Task RecordEmojiRecentAsync(string id)
    {
        if (disposed || !ValidEmojiId(id)) return Task.CompletedTask;
        RecordEmojiUsage(id);
        dispatcher.TryEnqueue(() =>
        {
            if (disposed) return;
            var list = (services.Settings.EmojiRecent ?? []).Where(item => item != id).ToList();
            list.Insert(0, id);
            if (list.Count > AppSettings.MaxEmojiRecent) list.RemoveRange(AppSettings.MaxEmojiRecent, list.Count - AppSettings.MaxEmojiRecent);
            services.Settings.EmojiRecent = list;
            services.Changed(); RefreshEmojiSnapshots();
        });
        return Task.CompletedTask;
    }

    private Task ToggleEmojiPinnedAsync(string id)
    {
        if (disposed || !ValidEmojiId(id)) return Task.CompletedTask;
        dispatcher.TryEnqueue(() =>
        {
            if (disposed) return;
            var list = (services.Settings.EmojiPinned ?? []).ToList();
            bool added = !list.Remove(id);
            if (added)
            {
                list.Insert(0, id);
                if (list.Count > AppSettings.MaxEmojiPinned) list.RemoveRange(AppSettings.MaxEmojiPinned, list.Count - AppSettings.MaxEmojiPinned);
                RecordEmojiUsage(id);
            }
            services.Settings.EmojiPinned = list;
            services.Changed(); RefreshEmojiSnapshots();
            if (window.IsOpen) window.RefreshResults();
        });
        return Task.CompletedTask;
    }

    private void OnContentPreviewClosed()
    {
        selectionRead?.Cancel();
        planRequest?.Cancel();
        planRun?.Cancel();
        currentPlan?.Cancel(); currentPlan = null;
    }

    private void ReportSafeAction(string message)
    {
        safePlanReported = true;
        notify(message);
    }

    private async Task PasteTextAsync(string text)
    {
        if (disposed) return;
        nint target = capturedTarget;
        uint process = capturedProcess;
        try { clipboard.Copy(text); }
        catch { notify("Clipboard is busy. Try again."); return; }
        // Hide first: pasting belongs to the app the palette was opened from, never to the palette.
        window.HidePalette();
        if (!await ClipboardPaste.TryPasteAsync(target, process, window.Handle))
            notifyNotice(PaletteNotice.Copied(pasteFallback: true));
    }

    /// <summary>AI text actions for one clipboard history row. The lead's clipboard source attaches these.</summary>
    public IReadOnlyList<PaletteAction> CreateAiTextActions(ClipboardEntry entry)
    {
        if (entry.Kind != ClipboardContentKind.Text || string.IsNullOrWhiteSpace(entry.Text)) return [];
        return
        [
            AiAction("Summarise", AiTextOperation.Summarise, ""),
            AiAction("Rewrite", AiTextOperation.Rewrite, ""),
            AiAction("Explain", AiTextOperation.Explain, ""),
            AiAction("Translate to…", AiTextOperation.Translate, "English")
        ];

        PaletteAction AiAction(string title, AiTextOperation operation, string language) =>
            new(title + " with AI", () => ShowAiTextPreviewAsync(new(operation, entry.Text, language)), "\uE945",
                KeepsPaletteOpen: true);
    }

    private Task ShowColorPreviewAsync(ColorFormats formats)
    {
        if (disposed || !window.IsOpen) return Task.CompletedTask;
        string body = formats.Hex + "\n" + formats.Rgb + "\n" + formats.Hsl + "\nAlpha " + formats.Color.A;
        window.ShowContentPreview(new("Colour " + formats.Hex, "Preview only. Nothing was copied.", body,
            "Esc · Close", null, formats.Hex));
        return Task.CompletedTask;
    }

    private Task ShowAiTextPreviewAsync(AiTextSubmission submission)
    {
        if (disposed || !window.IsOpen) return Task.CompletedTask;
        bool translate = submission.Operation == AiTextOperation.Translate;
        string language = string.IsNullOrWhiteSpace(submission.Language) ? "English" : submission.Language;
        string title = submission.Operation switch
        {
            AiTextOperation.Summarise => "Summarise clipboard",
            AiTextOperation.Rewrite => "Rewrite clipboard",
            AiTextOperation.Explain => "Explain clipboard",
            _ => "Translate clipboard to " + language
        };
        if (submission.Error is { } error)
        {
            window.ShowContentPreview(new(title, error, "Nothing was sent. Copy the text and try again.", "Esc · Close", null));
            return Task.CompletedTask;
        }
        var configuration = Volatile.Read(ref ai);
        string body = submission.Preview + "\n\nPrompt: " +
            submission.Prompt.Length.ToString("N0", CultureInfo.CurrentCulture) + " characters" +
            (configuration.Configured ? " · Model " + configuration.Options.Model : "");
        string status = configuration.Configured
            ? "Press Enter to send. Nothing has been sent yet."
            : "Add an AI key in Settings to send. Nothing has been sent.";
        Func<Task>? send = configuration.Configured && !translate ? () => SendAiTextAsync(submission) : null;
        long version = 0;
        Func<string, Task>? submitLanguage = configuration.Configured && translate
            ? chosen => SendAiTextWithLanguageAsync(submission, version, chosen) : null;
        version = window.ShowContentPreview(new(title, status, body,
            send is null && submitLanguage is null ? "Esc · Close" : "Enter · Send   Esc · Cancel", send,
            null, translate && configuration.Configured ? language : null, submitLanguage));
        return Task.CompletedTask;
    }

    private async Task SendAiTextAsync(AiTextSubmission submission)
    {
        if (disposed || submission.Error is not null) return;
        var configuration = Volatile.Read(ref ai);
        if (!configuration.Configured) { notify("Add an AI key in Settings to send."); return; }
        window.CloseContentPreview();
        // The immutable submission was captured on the first Enter; only this explicit Enter sends it.
        await window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials, machineContext: MachineContext),
            submission.Prompt, AiQuestionDisplay.Label(submission.Title, submission.Text));
    }

    /// <summary>The source text stays exactly as previewed; only the language chosen in the preview changes.</summary>
    private Task SendAiTextWithLanguageAsync(AiTextSubmission source, long version, string chosenLanguage)
    {
        if (disposed || !window.IsContentPreview(version)) return Task.CompletedTask;
        var submission = source with { Language = (chosenLanguage ?? "").Trim() };
        if (submission.Error is { } error)
        {
            window.SetContentPreviewStatus(version, error);
            return Task.CompletedTask;
        }
        var configuration = Volatile.Read(ref ai);
        if (!configuration.Configured)
        {
            window.SetContentPreviewStatus(version, "Add an AI key in Settings to send.");
            return Task.CompletedTask;
        }
        window.CloseContentPreview();
        return window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials, machineContext: MachineContext),
            submission.Prompt, AiQuestionDisplay.Label(submission.Title, submission.Text));
    }

    private Task<bool> InterceptAiSafeRequestAsync(string question)
    {
        if (AiFileFinder.PrefixRequest(question) is { } words)
        {
            _ = window.PreviewAiFindAsync(words);
            return Task.FromResult(true);
        }
        if (AiSafeActions.SafeActionRequest(question) is not { } request) return Task.FromResult(false);
        PlanSafeActions(request);
        return Task.FromResult(true);
    }

    private void PlanSafeActions(string request)
    {
        if (disposed || !window.IsOpen || string.IsNullOrWhiteSpace(request)) return;
        if (planRun is not null) { notify("Wait for the current plan to finish."); return; }
        planRequest?.Cancel(); planRequest?.Dispose(); planRequest = new();
        var token = planRequest.Token;
        planRun?.Cancel(); // a running confirmed plan must stop before a new one is planned
        currentPlan?.Cancel(); currentPlan = null;
        var configuration = Volatile.Read(ref ai);
        if (!configuration.Configured)
        {
            window.ShowContentPreview(new("Safe action plan", "AI is not configured. Add a key in Settings.",
                "No plan was created and nothing ran.", "Esc · Close", null));
            return;
        }
        var catalogue = BuildAiCatalogue();
        long version = window.ShowContentPreview(new("Safe action plan", "Planning…",
            "Checking the request against allowed actions.\nNothing runs until you press Enter again.",
            "Esc · Cancel", null));
        if (version == 0) return;
        _ = CreatePlanAsync(request, configuration.Options, catalogue, version, token);
    }

    private async Task CreatePlanAsync(string request, AiOptions options, AiActionCatalog catalogue, long version,
        CancellationToken token)
    {
        try
        {
            await RefreshAiDesktopCatalogueAsync(token);
            catalogue = BuildAiCatalogue();
            var plan = await AiActionPlan.CreateAsync(new PaletteAiProvider(options, aiCredentials, machineContext: MachineContext), request, catalogue, token);
            var changes = await Task.Run(() => settingsTransaction!.Prepare(plan.Decisions.Where(d => d.Allowed).Select(d => d.Action!)), token);
            token.ThrowIfCancellationRequested();
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || token.IsCancellationRequested || !window.IsContentPreview(version)) return;
                preparedSettings = changes;
                ShowSafePlan(plan, request, version);
            });
        }
        catch (OperationCanceledException) { }
        catch (AiSettingRefusedException ex)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || token.IsCancellationRequested || !window.IsContentPreview(version)) return;
                window.UpdateContentPreview(version, new("Safe action plan", ex.Message, "No action ran.", "Esc · Close", null));
            });
        }
        catch (Exception)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || token.IsCancellationRequested || !window.IsContentPreview(version)) return;
                window.UpdateContentPreview(version, new("Safe action plan",
                    "The plan could not be created or a current setting cannot be safely restored. Try a smaller request.",
                    "No action ran.", "Esc · Close", null));
            });
        }
    }

    private void ShowSafePlan(AiActionPlan plan, string request, long version)
    {
        bool hadAllowedActions = plan.Decisions.Any(d => d.Allowed);
        plan = new AiActionPlan(AiWindowsSettings.Preview(plan.Decisions, preparedSettings));
        currentPlan?.Cancel();
        currentPlan = plan;
        int allowed = plan.Decisions.Count(decision => decision.Allowed);
        if (plan.Decisions.Count == 0 && hadAllowedActions)
        {
            window.UpdateContentPreview(version, new("Safe action plan", "Already set as requested. Nothing to change.",
                "", "Esc · Close", null));
            return;
        }
        var body = new StringBuilder();
        body.Append("Request: ").Append(request).Append('\n');
        for (int index = 0; index < plan.Decisions.Count; index++)
        {
            var decision = plan.Decisions[index];
            body.Append('\n').Append(index + 1).Append(". ")
                .Append(decision.Allowed ? decision.Display : "Not allowed — " + (decision.Error ?? "Unknown action"));
        }
        body.Append(allowed == 0
            ? "\n\nNothing can run for this request."
            : "\n\nNothing runs until you press Enter again.");
        safePlanBody = body.ToString();
        Func<Task>? run = allowed == 0 ? null : () => RunSafePlanAsync(plan, version);
        window.UpdateContentPreview(version, new("Safe action plan",
            allowed == 0 ? "No allowed actions." : "Review every row. Enter applies the plan once.",
            safePlanBody, run is null ? "Esc · Close" : "Enter · Apply   Esc · Cancel", run));
    }

    private async Task RunSafePlanAsync(AiActionPlan plan, long version)
    {
        if (disposed || !window.IsContentPreview(version)) return;
        if (planRun is not null) return;
        // A local CTS keeps a newer run from being disposed by an older run's cleanup.
        var run = new CancellationTokenSource();
        planRun?.Cancel();
        planRun = run;
        safePlanReported = false;
        settingsBatchApplied = false;
        var changes = preparedSettings;
        bool hasGuides = plan.Decisions.Any(d => d.Allowed && d.Action?.Kind == AiSafeActionKind.Guide);
        bool hasWindows = plan.Decisions.Any(d => d.Allowed && d.Action is { } a && AiDesktopActions.Handles(a.Kind));
        try
        {
            if (hasWindows)
                window.UpdateContentPreview(version, new("Safe action plan", "Applying…", safePlanBody, "Esc · Cancel", null, KeepVisibleOnDeactivation: true));
            if (hasGuides)
                window.UpdateContentPreview(version, new("Safe action plan", "Opening the settings page. The steps will stay here.",
                    safePlanBody, "Esc · Close", null, KeepVisibleOnDeactivation: true));
            if (changes.Count > 0)
            {
                // A started write-ahead batch cannot be interrupted: finish it and always report the result.
                await Task.Run(() => settingsTransaction!.Apply(changes), run.Token);
                settingsBatchApplied = true;
            }
            IReadOnlyList<AiActionOutcome> outcomes;
            if (run.Token.IsCancellationRequested)
            {
                // Esc cancelled the preview before or during later actions, but an applied batch must not be silent.
                if (changes.Count == 0) return;
                outcomes = AppliedSettingsOutcomes(plan, changes);
            }
            else
            {
                try { outcomes = await plan.ConfirmAsync(safeExecutor!, async token =>
                {
                    await RefreshAiDesktopCatalogueAsync(token);
                    return BuildAiCatalogue();
                }, run.Token); }
                catch (OperationCanceledException) when (changes.Count > 0)
                {
                    outcomes = AppliedSettingsOutcomes(plan, changes);
                }
            }
            if (disposed) return;
            foreach (var outcome in outcomes.Where(o => o.Error == "Failed: needs administrator" ||
                (o.Status == AiActionStatus.Failed && o.Decision.Action is { } a && AiTimerActions.Handles(a.Kind))))
                ReportSafeAction(outcome.Decision.Display + " — " + outcome.Error);
            string guidance = AiGuidance.Display(outcomes);
            if (changes.Count > 0)
            {
                var summary = AiSafeActions.Summarize(outcomes);
                if (window.IsContentPreview(version))
                {
                    window.UpdateContentPreview(version, new("Settings changed", summary.Text,
                        safePlanBody + "\n\nUndo restores the settings from before your AI settings changes. It is also available in the palette after a restart." +
                            (guidance.Length == 0 ? "" : "\n\n" + guidance),
                        "Enter · Undo   Esc · Close", UndoAiSettingsAsync, KeepVisibleOnDeactivation: hasGuides));
                }
                else
                {
                    // Escape closed the preview while the batch finished; name the undo in the main window instead.
                    notifyNotice(new PaletteNotice("Settings changed. " + summary.Text +
                        " Use Undo AI settings changes in the palette to restore the previous Windows settings.",
                        Kind: summary.Warning ? NoticeKind.Warning : NoticeKind.Success));
                }
                return;
            }
            if (!window.IsContentPreview(version)) return;
            if (guidance.Length > 0)
            {
                window.UpdateContentPreview(version, new("Steps in Windows Settings", "Make these changes yourself. No setting was changed by this guide.",
                    guidance, "Esc · Close", null, KeepVisibleOnDeactivation: true));
                return;
            }
            window.CloseContentPreview();
            window.HidePalette();
            if (!safePlanReported)
            {
                var summary = AiSafeActions.Summarize(outcomes);
                notifyNotice(new PaletteNotice(summary.Text, Kind: summary.Warning ? NoticeKind.Warning : NoticeKind.Success));
            }
        }
        catch (OperationCanceledException) { }
        catch (AiSettingRefusedException ex)
        {
            if (window.IsContentPreview(version))
                window.UpdateContentPreview(version, new("Safe action plan", ex.Message,
                    safePlanBody, "Esc · Close", null));
        }
        catch (Exception)
        {
            // Static status only: an executor exception may contain window titles or paths.
            if (window.IsContentPreview(version))
                window.UpdateContentPreview(version, new("Safe action plan", "Stopped. A setting changed, Undo is pending, or Windows could not apply it.",
                    safePlanBody + "\n\nSearch ‘Undo AI settings changes’ to restore a saved batch before trying again.", "Esc · Close", null));
            else if (changes.Count > 0)
                notifyNotice(new PaletteNotice("Settings could not be applied. If a change remains, use Undo AI settings changes in the palette.",
                    Kind: NoticeKind.Warning));
        }
        finally
        {
            if (ReferenceEquals(planRun, run)) planRun = null;
            run.Dispose();
        }
    }

    /// <summary>Outcomes for the journaled batch that already finished; later actions did not run after Esc.</summary>
    private static IReadOnlyList<AiActionOutcome> AppliedSettingsOutcomes(AiActionPlan plan, IReadOnlyList<AiSettingChange> changes) =>
        plan.Decisions.Where(d => d.Allowed && d.Action is { Kind: AiSafeActionKind.SetSetting or AiSafeActionKind.Theme } &&
                (d.Action.Kind == AiSafeActionKind.Theme
                    ? changes.Any(c => c.Id is "app_theme" or "windows_theme")
                    : changes.Any(c => c.Id == d.Action.Setting)))
            .Select(d => new AiActionOutcome(d, AiActionStatus.Succeeded)).ToArray();

    private string MachineContext() => AiMachineNotes.ReadContext(services.Store.Folder, services.Settings.Ai?.SharePcInfo ?? true);

    private async Task UndoAiSettingsAsync()
    {
        long version = window.ShowContentPreview(new("Undo settings changes", "Restoring settings…",
            "", "Esc · Close", null));
        try
        {
            await Task.Run(() => settingsTransaction!.Undo());
            if (!disposed)
                window.UpdateContentPreview(version, new("Settings restored.", "Previous Windows settings restored.",
                    "", "Esc · Close", null));
        }
        catch (Exception)
        {
            if (disposed) return;
            window.UpdateContentPreview(version, new("Undo settings changes", "Some settings could not be restored.",
                "Try Undo AI settings changes again.", "Esc · Close", null));
            notify("Some settings could not be restored. Try Undo AI settings changes again.");
        }
    }

    private IReadOnlyDictionary<string, int> CurrentWindowsSettings()
    {
        var values = new Dictionary<string, int>();
        foreach (var entry in AiWindowsSettings.All)
            // Wallpaper COM is not a cheap prompt read, especially while a guide opens another app.
            if (entry.Id != "background_colour")
            try { values[entry.Id] = windowsSettings.Read(entry.Id); } catch (Exception) { }
        return values;
    }

    private AiActionCatalog BuildAiCatalogue() => new(
        Unique(index.Apps.Snapshot.Select(item => item.Title)),
        Unique(SettingsPageCatalog.Targets.Select(page => page.Title)),
        vm.WorkspacesCollection.Select(workspace => workspace.Name).ToArray(),
        Unique(vm.Layouts.Presets.Select(preset => preset.Name)), CurrentWindowsSettings(), aiRunningApps, aiMonitors, DateTimeOffset.Now);

    private static IReadOnlyList<string> Unique(IEnumerable<string> names) => names
        .Where(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Any(char.IsControl))
        .GroupBy(name => name, StringComparer.Ordinal)
        .Where(group => group.Count() == 1)
        .Select(group => group.Key)
        .ToArray();
}
