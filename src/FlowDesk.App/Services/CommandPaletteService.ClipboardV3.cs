using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private EncryptedClipboardStore? clipboardStore;
    private bool? persistenceConfigured;
    private long persistenceEpoch;
    private long clipboardMutation;
    private bool persistenceLoading;
    private SnippetExpansionService? expansion;
    private void InitializeClipboardV3()
    {
        clipboardStore = new(services.Store.Folder);
        window.BeforeQuery += window.SuppressQueryDuringContentPreview;
        window.ContentPreviewClosed += RefreshAfterContentPreview;
        vm.Settings.ContentSettingsChanged += ConfigureClipboardPersistence;
        expansion = new() { RuntimeAllows = () => !services.Hotkeys.GameMode, Notify = ReportExpansionFailure };
        services.Hotkeys.GameModeChanged += ExpansionGameModeChanged;
        vm.Settings.ContentSettingsChanged += ConfigureExpansion;
        ConfigureExpansion();
        if (!services.Settings.ClipboardHistoryEnabled) ConfigureClipboardPersistence();
    }
    private void ConfigureExpansion()
    {
        if (disposed || expansion is null) return;
        expansion.Configure(services.Settings.TextExpansionEnabled, services.Settings.Snippets ?? []);
        services.Hotkeys.SetTextExpansion(services.Settings.TextExpansionEnabled ? expansion.Buffer : null);
    }
    private void ExpansionGameModeChanged(bool enabled) => expansion?.Buffer.Reset();
    // Expansion reads run on a background worker; notices belong on the UI dispatcher.
    private void ReportExpansionFailure(string message) => dispatcher.TryEnqueue(() =>
    {
        if (!disposed) notify(message);
    });
    private void RefreshAfterContentPreview() { if (!disposed && window.IsOpen) window.RefreshResults(); }
    private void DisposeClipboardV3()
    {
        vm.Settings.ContentSettingsChanged -= ConfigureClipboardPersistence;
        vm.Settings.ContentSettingsChanged -= ConfigureExpansion;
        window.BeforeQuery -= window.SuppressQueryDuringContentPreview;
        window.ContentPreviewClosed -= RefreshAfterContentPreview;
        services.Hotkeys.GameModeChanged -= ExpansionGameModeChanged;
        services.Hotkeys.SetTextExpansion(null); expansion?.Dispose();
    }
    private Task<IReadOnlyList<CommandMatch>> QueryClipboardV3(string query, CancellationToken token)
    {
        var entries = clipboard.History.Enabled ? clipboard.History.Snapshot() : [];
        return Task.Run<IReadOnlyList<CommandMatch>>(() =>
        {
            var matches = new List<CommandMatch>();
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (!ClipboardHistory.Matches(entry, query)) continue;
                string title = entry.Display.Length > 512 ? entry.Display[..512] + "…" : entry.Display;
                var actions = new List<PaletteAction>
                {
                    new("Paste", () => UseClipboardV3Async(entry, true), "\uE77F", "Enter"),
                    new("Copy", () => UseClipboardV3Async(entry, false), "\uE8C8", "Ctrl+Enter"),
                    new(entry.Pinned ? "Unpin" : "Pin", () => { clipboard.TogglePin(entry.Id); return Task.CompletedTask; }, "\uE718", KeepsPaletteOpen: true),
                    new("Delete from history", () => { ForgetClipboardEntry(entry.Id); clipboard.Delete(entry.Id); return Task.CompletedTask; }, "\uE74D", KeepsPaletteOpen: true)
                };
                if (entry.Kind == ClipboardContentKind.Text) actions.AddRange(CreateAiTextActions(entry));
                else
                {
                    actions.Add(new("Preview", () => window.ShowClipboardPreviewAsync(entry), "\uE890", KeepsPaletteOpen: true));
                    actions.Add(new("Ask AI about this file", () => window.AttachClipboardEntryAsync(entry), "\uE945", KeepsPaletteOpen: true));
                }
                var item = new CommandItem("clipboard:" + entry.Id, title, entry.Subtitle(DateTimeOffset.UtcNow), CommandKind.Clipboard, "\uE8A5",
                    () => UseClipboardV3Async(entry, true), ActionHint: "Paste", RecordUsage: false, NamedActions: actions);
                matches.Add(new(item, entry.Pinned ? 2 : 1, CommandMatcher.Match(title, query, allowFuzzy: false).Highlights));
            }
            return matches;
        }, token);
    }
    private async Task UseClipboardV3Async(ClipboardEntry entry, bool paste)
    {
        if (disposed || !clipboard.History.Enabled || !clipboard.History.Snapshot().Any(e => e.Id == entry.Id)) return;
        nint target = capturedTarget; uint process = capturedProcess;
        try { clipboard.CopyEntry(entry); }
        catch { notify("Clipboard is busy. Try again."); return; }
        if (!paste) { notifyNotice(PaletteNotice.Copied(pasteFallback: false)); return; }
        if (!await ClipboardPaste.TryPasteAsync(target, process, window.Handle)) notifyNotice(PaletteNotice.Copied(pasteFallback: true));
    }
    private async void ConfigureClipboardPersistence()
    {
        bool enabled = services.Settings.ClipboardPersistenceEnabled && clipboard.History.Enabled;
        if (clipboardStore is null || enabled == persistenceConfigured) return;
        persistenceConfigured = enabled;
        long expected = ++persistenceEpoch;
        long mutation = clipboardMutation;
        persistenceLoading = enabled;
        try
        {
            var saved = await clipboardStore.ConfigureAsync(enabled);
            if (disposed || expected != persistenceEpoch || !enabled || !clipboard.History.Enabled) return;
            // A clear/delete/capture during the async read wins over older disk history.
            if (mutation == clipboardMutation) clipboard.History.Restore(saved);
            persistenceLoading = false; window.RefreshResults();
            _ = SaveClipboardSafelyAsync();
        }
        catch (Exception)
        {
            if (expected == persistenceEpoch) { persistenceLoading = false; persistenceConfigured = null; }
            if (!disposed) notify(enabled ? "Clipboard history could not be saved securely. History stays in memory." :
                "Saved clipboard history could not be removed. Close other programs using its file and turn this option off again.");
        }
    }
    private void ClipboardChanged()
    {
        if (disposed) return;
        clipboardMutation++;
        window.RefreshResults();
        ConfigureClipboardPersistence();
        if (persistenceConfigured == true && !persistenceLoading && clipboardStore is not null) _ = SaveClipboardSafelyAsync();
    }
    private async Task SaveClipboardSafelyAsync()
    {
        try { if (clipboardStore is not null) await clipboardStore.SaveAsync(clipboard.History.Snapshot()); }
        catch (Exception) { if (!disposed) notify("Clipboard history could not be saved securely. History stays in memory."); }
    }
}
