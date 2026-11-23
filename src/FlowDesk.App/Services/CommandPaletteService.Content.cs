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

    private ICommandSource CreateContentSource()
    {
        var source = new PaletteContentSource([
            new AiTextCommandSource(ShowAiTextPreviewAsync),
            new AiSafeActionCommandSource(request => { PlanSafeActions(request); return Task.CompletedTask; }),
            new PaletteSnippetSource(
                () => (services.Settings.Snippets ?? []).Where(snippet => snippet is not null).ToArray(),
                PasteTextAsync,
                CopyAsync),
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
        safeExecutor = new AiSafeActionExecutor(services, vm, index.Apps, system,
            () => capturedTarget, () => capturedProcess, ReportSafeAction);
        window.HandleAiSafeRequest = InterceptAiSafeRequestAsync;
        window.ContentPreviewClosed = OnContentPreviewClosed;
        vm.Settings.ContentSettingsChanged += OnContentSettingsChanged;
        RefreshEmojiSnapshots();
    }

    private void DisposeContent()
    {
        planRequest?.Cancel(); planRequest?.Dispose(); planRequest = null;
        planRun?.Cancel(); planRun?.Dispose(); planRun = null;
        currentPlan?.Cancel(); currentPlan = null;
        safeExecutor = null;
        window.HandleAiSafeRequest = null; window.ContentPreviewClosed = null;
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
        await window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials), submission.Prompt);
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
        return window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials), submission.Prompt);
    }

    private Task<bool> InterceptAiSafeRequestAsync(string question)
    {
        string trimmed = question.TrimStart();
        if (trimmed.StartsWith("safe actions ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["safe actions ".Length..];
        else if (trimmed.StartsWith("do ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[3..];
        else if (trimmed.StartsWith("actions ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[8..];
        else return Task.FromResult(false);
        string request = trimmed.Trim();
        if (request.Length == 0) return Task.FromResult(false);
        PlanSafeActions(request);
        return Task.FromResult(true);
    }

    private void PlanSafeActions(string request)
    {
        if (disposed || !window.IsOpen || string.IsNullOrWhiteSpace(request)) return;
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
            var plan = await AiActionPlan.CreateAsync(new PaletteAiProvider(options, aiCredentials), request, catalogue, token);
            token.ThrowIfCancellationRequested();
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || token.IsCancellationRequested || !window.IsContentPreview(version)) return;
                ShowSafePlan(plan, request, version);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (disposed || token.IsCancellationRequested || !window.IsContentPreview(version)) return;
                window.UpdateContentPreview(version, new("Safe action plan",
                    "The plan could not be created. Check AI settings and try again.",
                    "No action ran.", "Esc · Close", null));
            });
        }
    }

    private void ShowSafePlan(AiActionPlan plan, string request, long version)
    {
        currentPlan?.Cancel();
        currentPlan = plan;
        int allowed = plan.Decisions.Count(decision => decision.Allowed);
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
            allowed == 0 ? "No allowed actions." : "Review every row. Enter runs the plan once.",
            safePlanBody, run is null ? "Esc · Close" : "Enter · Run plan   Esc · Cancel", run));
    }

    private async Task RunSafePlanAsync(AiActionPlan plan, long version)
    {
        if (disposed || !window.IsContentPreview(version)) return;
        // A local CTS keeps a newer run from being disposed by an older run's cleanup.
        var run = new CancellationTokenSource();
        planRun?.Cancel();
        planRun = run;
        safePlanReported = false;
        try
        {
            var outcomes = await plan.ConfirmAsync(safeExecutor!, BuildAiCatalogue, run.Token);
            if (disposed || !window.IsContentPreview(version)) return;
            window.CloseContentPreview();
            window.HidePalette();
            bool failed = outcomes.Any(outcome => outcome.Status == AiActionStatus.Failed);
            if (failed && !safePlanReported) notify("One safe action could not finish. The rest of the plan continued.");
            if (!failed && !safePlanReported) notify("Safe actions finished.");
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // Static status only: an executor exception may contain window titles or paths.
            if (window.IsContentPreview(version))
                window.UpdateContentPreview(version, new("Safe action plan", "Stopped. An action could not finish.",
                    safePlanBody, "Esc · Close", null));
        }
        finally
        {
            if (ReferenceEquals(planRun, run)) planRun = null;
            run.Dispose();
        }
    }

    private AiActionCatalog BuildAiCatalogue() => new(
        Unique(index.Apps.Snapshot.Select(item => item.Title)),
        Unique(SettingsPageCatalog.All.Select(page => page.Title)),
        Unique(vm.WorkspacesCollection.Select(workspace => workspace.Name)),
        Unique(vm.Layouts.Presets.Select(preset => preset.Name)));

    private static IReadOnlyList<string> Unique(IEnumerable<string> names) => names
        .Where(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 200 && !name.Any(char.IsControl))
        .GroupBy(name => name, StringComparer.Ordinal)
        .Where(group => group.Count() == 1)
        .Select(group => group.Key)
        .ToArray();
}
