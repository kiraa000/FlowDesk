using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>
/// Pins, aliases, safe pin rehydration and the settings-transfer hooks for the palette.
/// The palette window binds the public callbacks later; these methods never enlarge the
/// security surface of a persisted pin beyond curated descriptors or the live indexes.
/// </summary>
internal sealed partial class CommandPaletteService
{
    private readonly SemaphoreSlim personalizationWriter = new(1, 1);

    /// <summary>Only curated Settings pages can be rebuilt from a pin; never a persisted URI.</summary>
    private CommandItem[]? settingsItems;
    private CommandItem[] SettingsItems => settingsItems ??= SettingsPageCatalog.All.Select(page => SettingsItem(page)).ToArray();

    private const string FileDescriptorPrefix = "file|";
    private const string FolderDescriptorPrefix = "folder|";

    private CommandItem SettingsItem(SettingsPageLink page) => new("settings:" + page.Id, page.Title,
        "Settings page", CommandKind.Settings, "\uE713", () => PaletteShellIndex.LaunchAsync(page.Uri, notify), Synonyms: page.Synonyms);

    private IReadOnlyList<CommandItem>? LiveItems(CommandKind kind) => kind switch
    {
        CommandKind.App => index.Apps.Snapshot,
        CommandKind.Workspace => Volatile.Read(ref workspaces),
        CommandKind.Action => Volatile.Read(ref actions),
        CommandKind.Settings => SettingsItems,
        CommandKind.Bookmark => bookmarks.Snapshot,
        CommandKind.System => Volatile.Read(ref systemCommands),
        CommandKind.Window => Volatile.Read(ref openWindows),
        _ => null
    };

    /// <summary>
    /// Resolves a pin against immutable live snapshots first. A persistent pin that is gone from the
    /// index is rebuilt only for a file, a command line, a registry key or a curated Settings page;
    /// removed apps, bookmarks, workspaces, actions and system commands simply stop resolving.
    /// Ephemeral kinds (except windows) use the session-only live result holder so their original
    /// action delegates survive for this session; windows always come from the refreshed live array.
    /// </summary>
    private CommandItem? ResolvePin(PalettePin pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if (LiveItems(pin.Kind) is { } live)
            foreach (var item in live)
                if (string.Equals(item.Id, pin.Id, StringComparison.Ordinal)) return item;

        // A window that closed is gone for good: never fall back to a stale handle.
        if (pin.Kind == CommandKind.Window) return null;

        if (pin.Id.StartsWith("custom:", StringComparison.Ordinal))
            return RehydrateCustom(pin.Id);

        if (pin.Id.StartsWith("snippet:", StringComparison.Ordinal))
            return SnippetItem(pin.Id) is { } snippet ? WithSavedId(snippet, pin) : null;

        if (pin.Id.StartsWith("ai-command:", StringComparison.Ordinal)) return AiTemplateItem(pin.Id);

        if (PalettePin.IsEphemeral(pin.Kind)) return sessionPins.Find(pin.Id);
        if (!pin.IsPersistent) return null;
        return pin.Kind switch
        {
            CommandKind.File => RehydrateFile(pin),
            CommandKind.Run => RehydrateRun(pin),
            CommandKind.Settings => RehydrateSetting(pin),
            CommandKind.Registry => RehydrateRegistry(pin),
            _ => null
        };    }

    /// <summary>Alias targets use the same live/safe rules as pins; an unknown id never runs anything.</summary>
    private CommandItem? ResolveCommand(string id)
    {
        id = (id ?? "").Trim();
        if (id.Length == 0 || id.Length > PalettePin.MaxIdLength) return null;
        if (id.StartsWith("app:", StringComparison.Ordinal)) return Find(index.Apps.Snapshot, id);
        if (id.StartsWith("workspace:", StringComparison.Ordinal)) return Find(Volatile.Read(ref workspaces), id);
        if (id.StartsWith("action:", StringComparison.Ordinal)) return Find(Volatile.Read(ref actions), id);
        if (id.StartsWith("settings:", StringComparison.Ordinal)) return Find(SettingsItems, id);
        if (id.StartsWith("bookmark:", StringComparison.Ordinal)) return Find(bookmarks.Snapshot, id);
        if (id.StartsWith("system:", StringComparison.Ordinal)) return Find(Volatile.Read(ref systemCommands), id);
        if (id.StartsWith("window:", StringComparison.Ordinal)) return Find(Volatile.Read(ref openWindows), id);
        if (id.StartsWith("custom:", StringComparison.Ordinal))
            return sessionPins.Find(id) ?? RehydrateCustom(id);
        if (id.StartsWith("registry:", StringComparison.Ordinal)) return RehydrateRegistry(id);
        if (id.StartsWith("file:", StringComparison.Ordinal)) return RehydrateFile(id["file:".Length..]);
        if (id.StartsWith("run:", StringComparison.Ordinal)) return RehydrateRun(id["run:".Length..]);
        if (id.StartsWith("snippet:", StringComparison.Ordinal)) return SnippetItem(id);
        if (id.StartsWith("ai-command:", StringComparison.Ordinal)) return AiTemplateItem(id);
        return null;
    }

    /// <summary>A saved snippet's row by its stable id (rebuilt from Settings, so edits and deletes apply).</summary>
    private CommandItem? SnippetItem(string id)
    {
        if (snippetSource is null) return null;
        foreach (var match in snippetSource.Query(""))
            if (string.Equals(match.Item.Id, id, StringComparison.Ordinal)) return match.Item;
        return null;
    }

    private static CommandItem? Find(IReadOnlyList<CommandItem> items, string id)
    {
        foreach (var item in items) if (string.Equals(item.Id, id, StringComparison.Ordinal)) return item;
        return null;
    }

    /// <summary>
    /// Rebuilds a custom command from the current validated settings. The session holder is
    /// preferred while the command still exists, so a command typed with a query tail keeps that
    /// plan for this session. Persisted pins never carry a callback or a captured plan.
    /// </summary>
    private CommandItem? RehydrateCustom(string id)
    {
        try
        {
            if (!TryCurrentCustom(id, out var entry)) return null;
            if (sessionPins.Find(id) is { } liveCustom) return liveCustom;
            string keyword = CustomCommandRules.Keywords(entry.Keywords ?? "").FirstOrDefault() ?? entry.Name;
            if (string.IsNullOrWhiteSpace(keyword)) return null;
            foreach (var match in customSource.Query(keyword))
                if (string.Equals(match.Item.Id, id, StringComparison.Ordinal)) return match.Item;
        }
        catch (Exception) { /* a malformed live settings snapshot never resolves to a callback */ }
        return null;
    }

    private bool TryCurrentCustom(string id, out CustomCommandDefinition entry)
    {
        entry = null!;
        var current = Volatile.Read(ref customCommands);
        if (current is null || current.Version != 1) return false;
        var entries = current.Entries ?? [];
        var found = entries.FirstOrDefault(c => c is not null && string.Equals("custom:" + c.Id, id, StringComparison.Ordinal));
        if (found is null || CustomCommandRules.Validate(found, entries) is not null) return false;
        entry = found;
        return true;
    }

    /// <summary>Runs the parsing/query path of the Run source without running the process.</summary>
    private CommandItem? RehydrateRun(PalettePin pin)
    {
        string? line = pin.Target;
        if (string.IsNullOrWhiteSpace(line) && pin.Id.StartsWith("run:", StringComparison.Ordinal))
            line = pin.Id["run:".Length..];
        var item = RehydrateRun(line);
        return item is null ? null : WithSavedId(item, pin);
    }

    private CommandItem? RehydrateRun(string? line)
    {
        line = (line ?? "").Trim();
        if (line.Length == 0 || RunLineParser.Parse(line) is null) return null;
        try
        {
            foreach (var match in runSource.Query(line, PaletteMode.Run))
                if (match.Item.Kind == CommandKind.Run) return match.Item;
        }
        catch (Exception) { /* an unavailable run source must not break the result list */ }
        return null;
    }

    private CommandItem? RehydrateFile(PalettePin pin)
    {
        string? target = pin.Target;
        if (string.IsNullOrWhiteSpace(target) && pin.Id.StartsWith("file:", StringComparison.Ordinal))
            target = pin.Id["file:".Length..];
        var item = RehydrateFile(target, pin.Icon);
        return item is null ? null : WithSavedId(item, pin);
    }

    private CommandItem? RehydrateFile(string? target)
    {
        if (target is null) return null;
        var item = RehydrateFile(target, savedIcon: null);
        return item;
    }

    /// <summary>
    /// Rebuilds a file/folder row from a stable locator WITHOUT touching the filesystem. Sleeping,
    /// removable or mapped drives therefore cannot delay the empty-query list; stale targets only
    /// fail when the user explicitly opens them.
    /// </summary>
    private CommandItem? RehydrateFile(string? target, string? savedIcon)
    {
        string raw = (target ?? "").Trim();
        if (raw.Length == 0) return null;
        bool? folder = null;
        if (raw.StartsWith(FileDescriptorPrefix, StringComparison.OrdinalIgnoreCase))
        { folder = false; raw = raw[FileDescriptorPrefix.Length..].Trim(); }
        else if (raw.StartsWith(FolderDescriptorPrefix, StringComparison.OrdinalIgnoreCase))
        { folder = true; raw = raw[FolderDescriptorPrefix.Length..].Trim(); }
        if (!SafeLocalPath(raw)) return null;
        try
        {
            bool isFolder = folder ?? (raw.EndsWith('\\') || raw.EndsWith('/'));
            var item = files.Item(new PaletteFile(raw, isFolder));
            // The pinned icon is usually a path; use a glyph so rendering never probes a drive.
            return item with { Icon = RehydratedFileIcon(isFolder, savedIcon) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    private static string RehydratedFileIcon(bool folder, string? saved)
    {
        if (!string.IsNullOrEmpty(saved) && !saved.Contains('\\') && !saved.Contains('/') && !saved.Contains(':'))
            return saved;
        return folder ? "\uE8B7" : PalettePin.DefaultIcon;
    }

    private static bool SafeLocalPath(string path)
    {
        if (path.Length == 0 || path.Length > PalettePin.MaxTargetLength) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return false;
        try
        {
            if (!Path.IsPathFullyQualified(path)) return false;
            string? root = Path.GetPathRoot(path);
            return root is { Length: >= 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':';
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private CommandItem? RehydrateSetting(PalettePin pin)
    {
        var page = SettingsPageCatalog.All.FirstOrDefault(p => string.Equals("settings:" + p.Id, pin.Id, StringComparison.Ordinal));
        if (page is null && pin.Target is { } uri && uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            page = SettingsPageCatalog.All.FirstOrDefault(p => string.Equals(p.Uri, uri, StringComparison.OrdinalIgnoreCase));
        return page is null ? null : WithSavedId(SettingsItem(page), pin);
    }

    private CommandItem? RehydrateRegistry(PalettePin pin)
    {
        string raw = pin.Target ?? (pin.Id.StartsWith("registry:", StringComparison.Ordinal) ? pin.Id["registry:".Length..] : "");
        var item = RegistryRow(raw, pin.Title);
        return item is null ? null : WithSavedId(item, pin);
    }

    private CommandItem? RehydrateRegistry(string id)
    {
        string raw = id.StartsWith("registry:", StringComparison.Ordinal) ? id["registry:".Length..] : id;
        return RegistryRow(raw, savedTitle: null);
    }

    /// <summary>
    /// An inert Open + Copy row rebuilt from the validated canonical key path. Nothing is read,
    /// written or launched until the user explicitly invokes one of its actions.
    /// </summary>
    private CommandItem? RegistryRow(string? raw, string? savedTitle)
    {
        raw = (raw ?? "").Trim();
        if (!RegistryKeyPath.TryParseCanonical(raw, out var path, out _) || path is null) return null;
        string canonical = path.Canonical;
        Func<Task> open = () => registry.OpenInRegeditAsync(canonical);
        var actions = new List<PaletteAction>
        {
            new("Open in Regedit", open, "\uE8E5", "Enter"),
            new("Copy path", () => CopyAsync(canonical), "\uE8C8", "Ctrl+Enter")
        };
        string title = !string.IsNullOrWhiteSpace(savedTitle) ? savedTitle! : path.SubKey.Length == 0 ? path.HiveName :
            path.SubKey[(path.SubKey.LastIndexOf('\\') + 1)..];
        // A registry row never uses a saved/imported icon string (it could name a network path).
        string icon = "\uE8B7";
        return new("registry:" + canonical.ToUpperInvariant(), title, "Registry key · " + canonical,
            CommandKind.Registry, icon, open, RecordUsage: false, NamedActions: actions.AsReadOnly());
    }

    /// <summary>Stable locator saved with a pin; only fields that can be validated again later.</summary>
    private static string? StableTarget(CommandItem item) => item.Kind switch
    {
        CommandKind.File => FileStableTarget(item),
        CommandKind.Bookmark => item.Synonyms,
        CommandKind.Run => item.Title,
        CommandKind.Settings => SettingsPageCatalog.All.FirstOrDefault(p =>
            string.Equals("settings:" + p.Id, item.Id, StringComparison.Ordinal))?.Uri,
        CommandKind.Registry => RegistryStableTarget(item),
        _ => null
    };

    private static string? FileStableTarget(CommandItem item)
    {
        string path = (item.Synonyms ?? "").Trim();
        if (!SafeLocalPath(path)) return null;
        bool folder = item.Actions.Any(action => string.Equals(action.Title, "Open in Terminal", StringComparison.Ordinal));
        return (folder ? FolderDescriptorPrefix : FileDescriptorPrefix) + path;
    }

    private static string? RegistryStableTarget(CommandItem item)
    {
        string raw = item.Id.StartsWith("registry:", StringComparison.Ordinal) ? item.Id["registry:".Length..] : "";
        return RegistryKeyPath.TryParseCanonical(raw, out var path, out _) ? path!.Canonical : null;
    }

    /// <summary>Older pins keep their own saved id even when a rebuilt row canonicalizes it differently.</summary>
    private static CommandItem WithSavedId(CommandItem item, PalettePin pin)
    {
        if (string.Equals(item.Id, pin.Id, StringComparison.Ordinal)) return item;
        return pin.Id.Length is > 0 and <= PalettePin.MaxIdLength ? item with { Id = pin.Id } : item;
    }

    // ---- Window callbacks (bound by the service after the window is constructed) ----

    /// <summary>Pins/unpins a result and persists the sibling palette-personalization.json.</summary>
    internal async Task TogglePinAsync(CommandItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        EnsureIdle();
        bool pinned = IsPinned(item.Id);
        var before = personalizationStore.Snapshot();
        if (pinned) personalizationStore.Unpin(item.Id);
        else if (!personalizationStore.Pin(PalettePin.Capture(item, StableTarget(item)), out string? error))
        {
            notify(error ?? "That result could not be pinned.");
            return;
        }
        if (!await SavePersonalizationAsync())
        {
            // A failed write must not leave the in-memory list ahead of the file.
            RestorePersonalization(before);
            return;
        }
        if (pinned) sessionPins.Remove(item.Id);
        else RememberSession(item);
        RefreshWindowResults();
    }

    /// <summary>Sets an exact-typed alias; an empty alias removes the command's current alias.</summary>
    internal async Task SetAliasAsync(CommandItem item, string? alias)
    {
        ArgumentNullException.ThrowIfNull(item);
        EnsureIdle();
        string text = (alias ?? "").Trim();
        string? existing = AliasFor(item.Id);
        if (text.Length == 0 && existing is null) return;
        var before = personalizationStore.Snapshot();
        if (text.Length == 0)
        {
            personalizationStore.RemoveAlias(existing!);
        }
        else
        {
            if (!personalizationStore.SetAlias(text, item.Id, out string? error))
            {
                notify(error ?? "That alias could not be saved.");
                return;
            }
            // One alias per command: a rename replaces the old alias after the new one is accepted.
            if (existing is not null && !string.Equals(existing, text, StringComparison.OrdinalIgnoreCase))
                personalizationStore.RemoveAlias(existing);
        }
        if (!await SavePersonalizationAsync())
        {
            RestorePersonalization(before);
            return;
        }
        RefreshWindowResults();
    }

    internal bool IsPinned(string id) =>
        personalizationStore.Pins.Any(pin => string.Equals(pin.Id, id, StringComparison.Ordinal));

    internal string? AliasFor(string commandId) =>
        personalizationStore.Aliases.FirstOrDefault(alias => string.Equals(alias.CommandId, commandId, StringComparison.Ordinal))?.Alias;

    /// <summary>Re-applies pin/alias promotion after a streaming merge.</summary>
    internal IReadOnlyList<CommandMatch> PromoteResults(IReadOnlyList<CommandMatch> matches, string query, PaletteMode mode) =>
        personalization.Promote(matches, query, mode);

    private async Task<bool> SavePersonalizationAsync()
    {
        try { await personalizationStore.SaveAsync(); return true; }
        catch (Exception ex) { Log(ex); notify("Pins and aliases could not be saved. Try again."); return false; }
    }

    /// <summary>Restores persistent data with the session pins that existed alongside it.</summary>
    private void RestorePersonalization(PalettePersonalizationData snapshot)
    {
        var persistent = new PalettePersonalizationData
        {
            Version = snapshot.Version,
            Pins = snapshot.Pins.Where(pin => pin.IsPersistent).ToList(),
            Aliases = [.. snapshot.Aliases]
        };
        personalizationStore.Replace(persistent);
        foreach (var pin in snapshot.Pins.Where(pin => !pin.IsPersistent)) personalizationStore.Pin(pin, out _);
    }

    /// <summary>
    /// Only payloads that cannot be rebuilt from a stable locator need session memory. For custom
    /// commands only a result carrying a typed query tail differs from a fresh resolution.
    /// </summary>
    private void RememberSession(CommandItem item)
    {
        if (item.Kind == CommandKind.Window) return;
        if (item.Id.StartsWith("custom:", StringComparison.Ordinal))
        {
            if (IsParameterizedCustom(item)) sessionPins.Remember(item);
            return;
        }
        if (PalettePin.IsEphemeral(item.Kind)) sessionPins.Remember(item);
    }

    /// <summary>True when a custom result's plan differs from a fresh unparameterized resolution.</summary>
    private bool IsParameterizedCustom(CommandItem item)
    {
        try
        {
            if (!TryCurrentCustom(item.Id, out var entry)) return false;
            string keyword = CustomCommandRules.Keywords(entry.Keywords ?? "").FirstOrDefault() ?? entry.Name;
            if (string.IsNullOrWhiteSpace(keyword)) return false;
            var fresh = customSource.Query(keyword).FirstOrDefault(match => match.Item.Id == item.Id)?.Item;
            return fresh is null || !string.Equals(fresh.Subtitle, item.Subtitle, StringComparison.Ordinal);
        }
        catch (Exception) { return true; }
    }

    // ---- Clipboard privacy ----

    /// <summary>Removes every clipboard title/closure after switching history off or clearing it.</summary>
    private void ForgetClipboardSession()
    {
        foreach (var pin in personalizationStore.Pins)
            if (pin.Kind == CommandKind.Clipboard) personalizationStore.Unpin(pin.Id);
        sessionPins.RemoveWhere(item => item.Kind == CommandKind.Clipboard ||
            item.Id.StartsWith("clipboard:", StringComparison.Ordinal));
    }

    /// <summary>Removes one deleted history item from the session pin store and live holder.</summary>
    private void ForgetClipboardEntry(long id)
    {
        string key = "clipboard:" + id;
        personalizationStore.Unpin(key);
        sessionPins.Remove(key);
    }

    // ---- Settings transfer ----

    /// <summary>Persistent pins/aliases only; session pins never leave this machine.</summary>
    internal PalettePersonalizationData TransferPalette() => personalizationStore.Transferable();

    /// <summary>
    /// Replaces the stored palette with the merged import result through the store's atomic Replace.
    /// Serialized with other palette writes; if the following Save fails the original persistent data
    /// (and the session pins that existed before) are restored in memory and the error is rethrown.
    /// Import transactions/rollback across other data remain owned by SettingsTransferFlow.
    /// </summary>
    internal async Task ApplyTransferredPaletteAsync(PalettePersonalizationData? data)
    {
        await personalizationWriter.WaitAsync().ConfigureAwait(false);
        PalettePersonalizationData? before = null;
        PalettePin[] session = [];
        try
        {
            session = personalizationStore.Pins.Where(pin => !pin.IsPersistent).ToArray();
            before = personalizationStore.Transferable();
            // Replace sanitizes to persistent data only; re-add this session's pins afterwards.
            personalizationStore.Replace(data);
            foreach (var pin in session) personalizationStore.Pin(pin, out _);
            await personalizationStore.SaveAsync().ConfigureAwait(false);
            SyncSessionHolder();
        }
        catch
        {
            if (before is not null)
            {
                personalizationStore.Replace(before);
                foreach (var pin in session) personalizationStore.Pin(pin, out _);
                SyncSessionHolder();
            }
            throw;
        }
        finally { personalizationWriter.Release(); }
        RefreshWindowResults();
    }

    /// <summary>Forgets holder entries whose pin no longer exists after an import replacement.</summary>
    private void SyncSessionHolder()
    {
        var pinned = new HashSet<string>(personalizationStore.Pins.Select(pin => pin.Id), StringComparer.Ordinal);
        sessionPins.RemoveWhere(item => !pinned.Contains(item.Id));
    }
}
