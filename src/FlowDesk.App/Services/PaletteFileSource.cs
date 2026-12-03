using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>A detected installation is not a searchable backend until its app is running.</summary>
internal sealed class InstalledFileBackend(Func<Task> start) : IPaletteFileBackend
{
    public string Name => "Everything is installed but not running";
    public Task StartAsync() => start();
    public Task<IReadOnlyList<PaletteFile>> SearchAsync(string query, int limit, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<PaletteFile>>([]);
}

/// <summary>AI file find results. TextSearched is false when content terms could only be matched against names.
/// Note says how a scan without an index went, for the line above the results.</summary>
internal sealed record AiFileFindResult(IReadOnlyList<CommandMatch> Matches, bool TextSearched, string? Note = null);

internal sealed class PaletteFileSource(PaletteUsageStore usage, Func<string, Task> copyPath,
    Action<string> copyFile, Func<Task> advanced, Func<nint> owner, Func<string, Task> preview,
    Func<Task<IPaletteFileBackend?>>? detect = null, Action<string>? notify = null, Func<string, Task>? askFile = null,
    Func<Task<IAiFileSearchBackend?>>? textSearch = null, Func<AiFileFilter, CancellationToken, Task<FileTextScanResult>>? textScan = null) : IAsyncCommandSource
{
    private Task<IPaletteFileBackend?> backend = Task.FromResult<IPaletteFileBackend?>(null);
    private volatile bool enabled;
    public string Name => "Files";
    internal const int TypoThreshold = 5;
    public bool Supports(PaletteMode mode) => enabled && mode is PaletteMode.Commands or PaletteMode.Files;
    public Task<IPaletteFileBackend?> BeginOpen(bool value)
    {
        enabled = value;
        var next = value ? Task.Run(detect ?? PaletteFileBackends.DetectAsync) : Task.FromResult<IPaletteFileBackend?>(null);
        Volatile.Write(ref backend, next);
        return next;
    }
    internal async Task<AiFileFindResult> FindAsync(AiFileFilter filter, CancellationToken token)
    {
        if (!enabled) throw new InvalidOperationException("File search is disabled.");
        var detected = await Volatile.Read(ref backend).WaitAsync(token).ConfigureAwait(false);
        var search = detected as IAiFileSearchBackend;
        // Text inside files needs the Windows Search index; Everything is detected first but only matches names.
        if (filter.ContentTerms.Count > 0 && search?.SearchesText != true)
        {
            if (await (textSearch ?? WindowsSearchFileBackend.TryCreateAsync)().WaitAsync(token).ConfigureAwait(false) is { } indexed) search = indexed;
            else if (FileTextScan.CanScan(filter))
            {
                // No text index: read the files now, only for this request. Nothing is cached or written.
                var scan = await (textScan ?? DefaultTextScan)(filter, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new(Rows(scan.Paths.Select(p => new PaletteFile(p, false))), true, ScanNote(scan));
            }
        }
        if (search is null) throw new InvalidOperationException("File search is unavailable.");
        var files = await search.SearchAsync(filter, 80, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return new(Rows(files), filter.ContentTerms.Count == 0 || search.SearchesText);
    }
    private CommandMatch[] Rows(IEnumerable<PaletteFile> files) =>
        files.Where(f => !f.IsFolder && !f.InRecycleBin).Select(f => new CommandMatch(Item(f) with { IsFileSearch = true }, 1, [])).ToArray();
    private static Task<FileTextScanResult> DefaultTextScan(AiFileFilter filter, CancellationToken token) =>
        Task.Run(() => FileTextScan.Scan(filter, FileTextScan.Roots(filter, PaletteFileBackends.KnownFolders()), FileTextScanLimits.Default, token), token);
    internal static string ScanNote(FileTextScanResult scan) => scan.StoppedEarly
        ? $"read {scan.FilesRead:N0} of {scan.Candidates:N0} files, stopped at the limit"
        : $"read {scan.FilesRead:N0} files; PDFs are not read";
    public async Task<IReadOnlyList<CommandMatch>> QueryAsync(string query, PaletteMode mode, CancellationToken token)
    {
        if (!Supports(mode)) return [];
        var detected = await Volatile.Read(ref backend).WaitAsync(token).ConfigureAwait(false);
        if (detected is InstalledFileBackend installed)
            return mode == PaletteMode.Files ? [new(new("file-search:start", installed.Name, "Start Everything", CommandKind.Help,
                "\uE8B7", installed.StartAsync, ActionHint: "Start Everything", RecordUsage: false), -500, [])] : [];
        if (detected is null) return mode == PaletteMode.Files ? [Hint("File search needs Everything or Windows Search")] : [];
        if (query.Trim().Length == 0) return [];
        try
        {
            int limit = mode == PaletteMode.Files ? 80 : 20;
            var files = (await detected.SearchAsync(query.Trim(), limit, token).ConfigureAwait(false)).Where(file => !file.InRecycleBin).ToList();
            token.ThrowIfCancellationRequested();
            var rows = files.Select(file => new CommandMatch(Item(file) with { IsFileSearch = true }, CommandMatcher.Match(file.Name, query, false).Score + usage.Boost(file.Id), [])).ToList();
            // Few exact hits: also show names one typo away ("dispaly" finds display.txt), ranked below every exact hit.
            if (files.Count < TypoThreshold && detected is ITypoFileSearchBackend typos)
            {
                var seen = files.Select(file => file.Id).ToHashSet(StringComparer.Ordinal);
                foreach (var file in await typos.SearchTyposAsync(query.Trim(), limit, token).ConfigureAwait(false))
                {
                    if (file.InRecycleBin || !seen.Add(file.Id)) continue;
                    double score = CommandMatcher.TypoMatch(file.Name, query).Score;
                    if (score > 0) rows.Add(new(Item(file) with { IsFileSearch = true }, score + usage.Boost(file.Id), []));
                }
                token.ThrowIfCancellationRequested();
            }
            return rows;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return mode == PaletteMode.Files ? [Hint("File search is unavailable · Open Advanced to check Everything")] : []; }
    }
    private CommandMatch Hint(string text) => new(new("file-search:setup", text, "Open Advanced", CommandKind.Help,
        "\uE8B7", advanced, ActionHint: "Open Advanced", RecordUsage: false), -500, []);
    public CommandItem Item(PaletteFile file)
    {
        string path = file.Path;
        Func<Task> open = () => PaletteShellIndex.LaunchAsync(path, notify);
        var actions = new List<PaletteAction> { new("Open", open, "\uE8E5", "Enter") };
        if (file.IsFolder) actions.Add(new("Open in Terminal", () => TerminalAsync(path), "\uE756", "Ctrl+Enter"));
        else
        {
            actions.Add(new("Show in Explorer", () => PaletteShellIndex.OpenLocationAsync(path), "\uE838", "Ctrl+Enter"));
            actions.Add(new("Open with…", () => OpenWithAsync(path), "\uE8A7"));
            actions.Add(new("Copy file", () => { copyFile(path); return Task.CompletedTask; }, "\uE8C8"));
            actions.Add(new("Quick Look", () => preview(path), "\uE890", "Ctrl+Y", KeepsPaletteOpen: true));
            if (askFile is not null) actions.Add(new("Ask AI about this file", () => askFile(path), "\uE945", KeepsPaletteOpen: true));
            if (FileSearchQuery.CanElevate(path)) actions.Add(new("Run as administrator", () => ElevateAsync(path), "\uEA18"));
        }
        actions.Add(new("Copy path", () => copyPath(path), "\uE8C8"));
        return new(file.Id, file.Name, FileSearchQuery.MiddleEllipsis(Path.GetDirectoryName(path) ?? path), CommandKind.File,
            path, open, Synonyms: path, NamedActions: actions.AsReadOnly());
    }
    private Task OpenWithAsync(string path)
    {
        var info = new OpenWithInfo { File = path, Flags = 4 }; // OAIF_EXEC only: no forced association change
        int hr = SHOpenWithDialog(owner(), ref info);
        if (hr < 0 && hr != unchecked((int)0x800704C7)) Marshal.ThrowExceptionForHR(hr);
        return Task.CompletedTask;
    }
    private static Task TerminalAsync(string path)
    {
        try
        {
            var start = new ProcessStartInfo("wt.exe") { UseShellExecute = true };
            start.ArgumentList.Add("-d"); start.ArgumentList.Add(path); Process.Start(start);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3)
        { Process.Start(new ProcessStartInfo("cmd.exe") { UseShellExecute = true, WorkingDirectory = path }); }
        return Task.CompletedTask;
    }
    private static Task ElevateAsync(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" }); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        return Task.CompletedTask;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct OpenWithInfo
    { public string File; public string? Class; public uint Flags; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHOpenWithDialog(nint owner, ref OpenWithInfo info);
}
