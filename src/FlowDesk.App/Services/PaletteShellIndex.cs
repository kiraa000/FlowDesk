using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Model;
using FlowDesk.Core.Apps;

namespace FlowDesk.App.Services;

/// <summary>All Shell RCWs live and die on one background STA. Refresh is coalesced, never awaited by search.
/// A hung Shell extension keeps one lease, not an ever-growing collection of replacement threads.</summary>
internal sealed class PaletteShellIndex : IDisposable
{
    public CommandIndex Apps { get; } = new();
    public CommandIndex Recent { get; } = new();
    public Func<string, Task>? CopyPath { get; set; }
    public Func<PaletteFile, CommandItem>? FileItem { get; set; }
    public Action<string>? Notify { get; set; }
    private static readonly CrashLog launchLog = new();
    private readonly BlockingCollection<Action> queue = new(2);
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly Timer timer;
    private readonly CoalescedRefresh apps, recent;
    /// <summary>Catches what no Start-menu change announces, such as some Store app installs.</summary>
    private static readonly TimeSpan FullRefreshInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(1);
    private static readonly CrashLog log = new();
    private static readonly SingleFlightCache<IReadOnlyList<AppChoice>> installedApps = new(ReadInstalledApps);
    internal static Task<IReadOnlyList<AppChoice>> InstalledAppsAsync() => installedApps.Get();
    internal static bool ShouldRebuildAfterRead(int count, bool appsFolderUnavailable) =>
        count == 0 || appsFolderUnavailable;
    private static Task<IReadOnlyList<AppChoice>> ReadInstalledApps()
    {
        var done = new TaskCompletionSource<IReadOnlyList<AppChoice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = done.Task;
        var thread = new Thread(() =>
        {
            OleInitialize(0);
            bool rebuild = false;
            try
            {
                var source = new ShellInstalledAppSource();
                var result = AppCatalog.Read(source);
                // Rebuild on the next picker open when the eager scan found nothing or Explorer was still starting.
                rebuild = ShouldRebuildAfterRead(result.Count, source.AppsFolderUnavailable);
                done.TrySetResult(result);
            }
            catch (Exception ex) { rebuild = true; done.TrySetException(ex); }
            finally
            {
                OleUninitialize();
                if (rebuild) installedApps.InvalidateIf(task);
            }
        }) { IsBackground = true, Name = "FlowDesk editor apps" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return task;
    }
    private int disposed;
    public PaletteShellIndex()
    {
        _ = InstalledAppsAsync();
        var thread = new Thread(Run) { IsBackground = true, Name = "FlowDesk palette Shell index" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        apps = new(RefreshAppsAsync, () => Task.Delay(SettleDelay));
        recent = new(() => RefreshSafeAsync(Recent, ReadRecent), () => Task.Delay(SettleDelay));
        timer = new Timer(_ => { Refresh(apps); Refresh(recent); }, null, TimeSpan.Zero, FullRefreshInterval);
        // Opening a document only changes Recent, so it must not rescan every installed app.
        Watch(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), apps);
        Watch(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), apps);
        Watch(Environment.GetFolderPath(Environment.SpecialFolder.Recent), recent);
    }
    private void Watch(string folder, CoalescedRefresh refresh)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName };
            watcher.Changed += (_, _) => Refresh(refresh); watcher.Created += (_, _) => Refresh(refresh);
            watcher.Deleted += (_, _) => Refresh(refresh); watcher.Renamed += (_, _) => Refresh(refresh);
            watcher.Error += (_, _) => Refresh(refresh); // events were lost: read once more
            watcher.EnableRaisingEvents = true; watchers.Add(watcher);
        }
        catch (Exception ex) { Log(ex); }
    }
    private void Refresh(CoalescedRefresh refresh)
    {
        if (Volatile.Read(ref disposed) == 0) refresh.Request();
    }
    private Task RefreshAppsAsync()
    {
        // A new or removed Start-menu shortcut also changes the installed-app list the picker builds.
        installedApps.Invalidate();
        return RefreshSafeAsync(Apps, ReadApps);
    }
    private async Task RefreshSafeAsync(CommandIndex index, Func<IReadOnlyList<CommandItem>> read)
    {
        try
        {
            await index.RefreshAsync(() =>
            {
                var done = new TaskCompletionSource<IReadOnlyList<CommandItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (Volatile.Read(ref disposed) != 0 || !queue.TryAdd(() =>
                {
                    if (Volatile.Read(ref disposed) != 0) { done.TrySetCanceled(); return; }
                    try { done.TrySetResult(read()); } catch (Exception ex) { done.TrySetException(ex); }
                })) done.TrySetException(new InvalidOperationException("Shell index unavailable."));
                return done.Task;
            });
        }
        catch (Exception ex) { Log(ex); }
    }
    private void Run()
    {
        OleInitialize(0);
        try { foreach (var work in queue.GetConsumingEnumerable()) work(); }
        finally { OleUninitialize(); }
    }
    private IReadOnlyList<CommandItem> ReadApps() => ReadApps(Notify, CopyPath);
    private static IReadOnlyList<CommandItem> ReadApps(Action<string>? notify, Func<string, Task>? copyPath)
    {
        object? shell = null, folder = null, entries = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null) throw new InvalidOperationException("AppsFolder unavailable.");
            entries = ((dynamic)folder).Items();
            var result = new List<CommandItem>();
            int count = ((dynamic)entries).Count;
            for (int i = 0; i < count; i++)
            {
                object? entry = null;
                try
                {
                    entry = ((dynamic)entries).Item(i);
                    string name = ((dynamic)entry).Name;
                    string? path = ((dynamic)entry).Path as string;
                    string? aumid = Property(entry, "System.AppUserModel.ID");
                    string id = !string.IsNullOrWhiteSpace(aumid) ? aumid : path ?? "";
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                    string identity = !string.IsNullOrWhiteSpace(aumid) ? "shell:AppsFolder\\" + aumid :
                        Path.IsPathFullyQualified(id) || id.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? id : "shell:AppsFolder\\" + id;
                    string? target = Property(entry, "System.Link.TargetParsingPath");
                    if (string.IsNullOrWhiteSpace(target) && Path.IsPathFullyQualified(id)) target = id;
                    // Packaged apps need not expose an accessible executable. Do not label the virtual
                    // AppsFolder root as a file location: secondary exists only for real file targets.
                    bool hasPath = !string.IsNullOrWhiteSpace(target) && Path.IsPathFullyQualified(target);
                    Func<Task> open = () => LaunchAsync(identity, notify), elevate = () => ElevateAsync(hasPath ? target! : identity);
                    var actions = new List<PaletteAction> { new("Open", open, "\uE8E5", "Enter"), new("Run as administrator", elevate, "\uEA18", "Ctrl+Enter") };
                    if (hasPath)
                    {
                        actions.Add(new("Open file location", () => OpenLocationAsync(target!), "\uE838"));
                        actions.Add(new("Copy path", () => copyPath?.Invoke(target!) ?? Task.CompletedTask, "\uE8C8"));
                    }
                    var focusRule = hasPath && string.Equals(Path.GetExtension(target), ".exe", StringComparison.OrdinalIgnoreCase)
                        ? new FlowDesk.Core.Model.FocusAppRule { Name = name, ExeName = Path.GetFileNameWithoutExtension(target!).ToLowerInvariant() }
                        : id.Contains('!') ? new FlowDesk.Core.Model.FocusAppRule { Name = name, Aumid = id } : null;
                    result.Add(new("app:" + id, name, "App", CommandKind.App, identity, open, elevate, NamedActions: actions.AsReadOnly(), FocusApp: focusRule));
                }
                catch (Exception ex) { Log(ex); }
                finally { Release(entry); }
            }
            return result;
        }
        finally { Release(entries); Release(folder); Release(shell); }
    }
    private IReadOnlyList<CommandItem> ReadRecent()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        return RecentFileCommandSource.Resolve(Directory.EnumerateFiles(folder, "*.lnk").Take(512), ShellLinkTarget.Read,
            p => File.Exists(p) || Directory.Exists(p), target => LaunchAsync(target, Notify), OpenLocationAsync, Log, p => CopyPath?.Invoke(p) ?? Task.CompletedTask)
            .Select(i => FileItem?.Invoke(new(i.Synonyms, Directory.Exists(i.Synonyms))) ?? i).ToArray();
    }
    public static Task LaunchAsync(string target, Action<string>? notify = null)
    {
        TryLaunch(target, notify);
        return Task.CompletedTask;
    }
    internal static bool TryLaunch(string target, Action<string>? notify = null) =>
        TryStart(() => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }), notify,
            ex => launchLog.TryWrite(CrashSource.Launch, ex));
    internal static bool TryStart(Func<Process?> start, Action<string>? notify, Action<Win32Exception> log)
    {
        try { using var process = start(); return true; }
        catch (Win32Exception ex)
        {
            if (PaletteLaunchRules.FailureMessage(ex.NativeErrorCode) is not { } message) return false;
            log(ex);
            notify?.Invoke(message);
            return false;
        }
    }
    private static Task ElevateAsync(string target)
    {
        try { using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Verb = "runas" }); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { /* UAC cancelled */ }
        return Task.CompletedTask;
    }
    private static string? Property(object entry, string name)
    {
        try { return ((dynamic)entry).ExtendedProperty(name) as string; }
        catch (Exception ex) { Log(ex); return null; }
    }
    public static Task OpenLocationAsync(string target)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        start.ArgumentList.Add("/select," + target); Process.Start(start); return Task.CompletedTask;
    }
    private static void Log(Exception ex) => log.TryWrite(CrashSource.Activation, ex);
    private static void Release(object? value) { if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        timer.Dispose(); foreach (var watcher in watchers) watcher.Dispose();
        queue.CompleteAdding();
        // Do not dispose the bounded queue under a racing watcher or join a stuck Shell call on UI shutdown.
    }
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
}

/// <summary>One in-flight build reused by every caller until an explicit invalidation or a retryable result.</summary>
internal sealed class SingleFlightCache<T>(Func<Task<T>> create)
{
    private readonly object gate = new();
    private Task<T>? current;
    public Task<T> Get()
    {
        lock (gate) return current ??= create();
    }
    public void Invalidate()
    {
        lock (gate) current = null;
    }
    public void InvalidateIf(Task<T> task)
    {
        lock (gate) { if (ReferenceEquals(current, task)) current = null; }
    }
}
