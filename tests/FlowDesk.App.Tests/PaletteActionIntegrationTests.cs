using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

/// <summary>
/// Source-level integration checks for the pieces of TASK-036A that live in App code and cannot be
/// hosted headlessly (the service owns a WinUI window). The behavioural pin/transfer rules are
/// covered by the Core palette tests; this file locks the wiring and the safe-rehydration boundary.
/// </summary>
public sealed class PaletteActionIntegrationTests
{
    private static string Source(string folder, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", folder, file));

    [Fact]
    public void ServiceWiresPersonalizationRunOutputAndRegistryAsync()
    {
        string service = Source("Services", "CommandPaletteService.cs");
        Assert.Contains("palette-personalization.json", service);
        Assert.Contains("personalizationStore.Load()", service);
        Assert.Contains("], usage, (_, ex) => Log(ex), personalization)", service);
        Assert.Contains("command => window is null ? Task.CompletedTask : window.ShowOutputAsync(command)", service);
        Assert.Contains("registrySource = new RegistryCommandSource(registry, registry, CopyAsync);", service);
        Assert.Contains("var slowSources = new List<IAsyncCommandSource> { registrySource };", service);
        Assert.Equal(1, service.Split("new RegistryCommandSource(", StringSplitOptions.None).Length - 1);
        int searchStart = service.IndexOf("var search = new CommandSearch", StringComparison.Ordinal);
        int syncEnd = service.IndexOf("], usage, (_, ex) => Log(ex), personalization)", searchStart, StringComparison.Ordinal);
        int registryConstruction = service.IndexOf("new RegistryCommandSource(", StringComparison.Ordinal);
        Assert.True(searchStart >= 0 && syncEnd > searchStart && registryConstruction >= 0 && registryConstruction < searchStart);
        Assert.Contains("PalettePrefixes.RegistryAvailable = static () => true", service);
        Assert.Contains("PalettePrefixes.RegistryAvailable = null", service);
    }

    [Fact]
    public void WindowPersonalizationCallbacksAreBoundByTheService()
    {
        string service = Source("Services", "CommandPaletteService.cs");
        Assert.Contains("window.TogglePin = TogglePinAsync;", service);
        Assert.Contains("window.SetAlias = SetAliasAsync;", service);
        Assert.Contains("window.IsPinned = IsPinned;", service);
        Assert.Contains("window.AliasFor = AliasFor;", service);
        Assert.Contains("window.PromoteResults = PromoteResults;", service);
        string window = Source("Views", "CommandPaletteWindow.Personalization.cs");
        Assert.Contains("public Func<CommandItem, Task>? TogglePin", window);
        Assert.Contains("public Func<CommandItem, string?, Task>? SetAlias", window);
    }

    [Fact]
    public void PinsRehydrateSafeDescriptorsAndInertRegistryRows()
    {
        string helper = Source("Services", "CommandPaletteService.Personalization.cs");
        Assert.Contains("private CommandItem? ResolvePin", helper);
        Assert.Contains("CommandKind.File => RehydrateFile", helper);
        Assert.Contains("CommandKind.Run => RehydrateRun", helper);
        Assert.Contains("CommandKind.Settings => RehydrateSetting", helper);
        Assert.Contains("CommandKind.Registry => RehydrateRegistry", helper);
        Assert.Contains("runSource.Query(line, PaletteMode.Run)", helper);
        Assert.Contains("files.Item(new PaletteFile(raw, isFolder))", helper);
        Assert.Contains("SettingsPageCatalog.All", helper);
        Assert.Contains("RegistryKeyPath.TryParseCanonical", helper);
        Assert.Contains("registry.OpenInRegeditAsync(canonical)", helper);
        Assert.Contains("customSource.Query(keyword)", helper);
        Assert.Contains("WithSavedId(item, pin)", helper);
        // File/folder pins render from a saved descriptor; no drive probe while searching.
        Assert.DoesNotContain("File.Exists", helper);
        Assert.DoesNotContain("Directory.Exists", helper);
        Assert.Contains("FolderDescriptorPrefix", helper);
        Assert.Contains("RehydratedFileIcon", helper);
        // No persisted callback/action is ever rebuilt from a pin.
        Assert.DoesNotContain("new PaletteAction(", helper);
        Assert.DoesNotContain("SystemCommand.", helper);
        Assert.DoesNotContain("Action.Invoke", helper);
    }

    [Fact]
    public void SessionPinsHoldLiveItemsOnlyAndWindowsHaveNoFallback()
    {
        string helper = Source("Services", "CommandPaletteService.Personalization.cs");
        string service = Source("Services", "CommandPaletteService.cs");
        Assert.Contains("private readonly PaletteSessionPins sessionPins = new();", service);
        Assert.Contains("PalettePin.IsEphemeral(pin.Kind)) return sessionPins.Find(pin.Id);", helper);
        Assert.Contains("if (pin.Kind == CommandKind.Window) return null;", helper);
        Assert.Contains("if (sessionPins.Find(id) is { } liveCustom) return liveCustom;", helper);
        Assert.Contains("if (!TryCurrentCustom(id, out var entry)) return null;", helper);
        Assert.Contains("private void RememberSession(CommandItem item)", helper);
        Assert.Contains("if (item.Kind == CommandKind.Window) return;", helper);
        Assert.Contains("private bool IsParameterizedCustom(CommandItem item)", helper);
        Assert.Contains("sessionPins.Remove(item.Id);", helper);
    }

    [Fact]
    public void ClipboardPrivacyClearsSessionPinsAndLiveClosures()
    {
        string service = Source("Services", "CommandPaletteService.cs");
        string helper = Source("Services", "CommandPaletteService.Personalization.cs");
        string clipboardSource = Source("Services", "CommandPaletteService.ClipboardV3.cs");
        Assert.Contains("window.ClearClipboard = ClearClipboardHistory;", service);
        Assert.Contains("vm.Settings.ClearClipboardHistory = ClearClipboardHistory;", service);
        Assert.Contains("ForgetClipboardEntry(entry.Id); clipboard.Delete(entry.Id);", clipboardSource);
        Assert.Contains("ForgetClipboardSession();", service);
        Assert.Contains("sessionPins.Clear();", service);
        Assert.Contains("private void ForgetClipboardSession()", helper);
        Assert.Contains("pin.Kind == CommandKind.Clipboard", helper);
        Assert.Contains("sessionPins.RemoveWhere", helper);
        Assert.Contains("private void ForgetClipboardEntry(long id)", helper);
        // History is still snapshotted on the UI thread, never inside the background matcher.
        int background = clipboardSource.IndexOf("Task.Run<IReadOnlyList<CommandMatch>>", StringComparison.Ordinal);
        int before = clipboardSource.IndexOf("clipboard.History.Snapshot()", StringComparison.Ordinal);
        Assert.True(before >= 0 && background > before);
    }

    [Fact]
    public void ServiceUsesOnlyTheV3ClipboardQuery()
    {
        string service = Source("Services", "CommandPaletteService.cs");
        Assert.DoesNotContain("QueryClipboard(", service);
        Assert.DoesNotContain("UseClipboardAsync", service);
    }

    [Fact]
    public void PinnedMutationsRequireIdleAndRollBackAFailedSave()
    {
        string helper = Source("Services", "CommandPaletteService.Personalization.cs");
        Assert.Contains("EnsureIdle();", helper);
        Assert.Contains("RestorePersonalization(before);", helper);
        Assert.Contains("private void RestorePersonalization(PalettePersonalizationData snapshot)", helper);
    }

    [Fact]
    public void PaletteImportUsesReplaceWithAPersistentRollbackSnapshot()
    {
        string flow = Source("", "SettingsTransferFlow.cs");
        Assert.Contains("palette: palette?.TransferPalette()", flow);
        Assert.Contains("SettingsTransfer.PrepareAsync(services.Data, services.Settings, preview, selection, paletteBefore)", flow);
        Assert.Contains("palette.ApplyTransferredPaletteAsync(plan.Palette)", flow);
        Assert.Contains("importPaletteBefore", flow);
        string helper = Source("Services", "CommandPaletteService.Personalization.cs");
        Assert.Contains("internal PalettePersonalizationData TransferPalette()", helper);
        Assert.Contains("internal async Task ApplyTransferredPaletteAsync", helper);
        Assert.Contains("personalizationStore.Replace(data);", helper);
        Assert.Contains("before = personalizationStore.Transferable();", helper);
        Assert.Contains("personalizationStore.Replace(before);", helper);
        // A failed replacement must surface to the transfer flow, not be swallowed.
        Assert.Contains("throw;", helper);
        // The old manual composition silently could not replace an alias with a new target.
        Assert.DoesNotContain("foreach (var pin in personalizationStore.Pins.ToArray())", helper);
        string dialogs = Source("Services", "SettingsTransferDialogs.cs");
        Assert.Contains("\"Pinned results and aliases\"", dialogs);
        Assert.Contains("Palette: Selected(\"palette\")", dialogs);
    }

    [Fact]
    public void RegistryHelpRowOnlyAppearsWhenTheAppRegistersTheSource()
    {
        try
        {
            PalettePrefixes.RegistryAvailable = null;
            Assert.Equal(7, PalettePrefixes.Help(m => m != PaletteMode.Web, _ => Task.CompletedTask).Count);
            PalettePrefixes.RegistryAvailable = static () => true;
            var rows = PalettePrefixes.Help(m => m != PaletteMode.Web, _ => Task.CompletedTask);
            Assert.Equal(8, rows.Count);
            Assert.Equal("help:registry", rows[^1].Item.Id);
            Assert.Contains("reg HKCU", rows[^1].Item.Subtitle);
        }
        finally { PalettePrefixes.RegistryAvailable = null; }
    }
}
