using FlowDesk.Core.Docking;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.Services;

/// <summary>A transient "opening this workspace" offer. Cancel is the only action; a new change cancels it too.</summary>
public sealed class DockingPrompt
{
    private int cancelled;
    public string Message { get; init; } = "";
    public bool Cancelled => Volatile.Read(ref cancelled) != 0;
    public event Action? Dismissed;
    public void Cancel() => Interlocked.Exchange(ref cancelled, 1);
    internal void Dismiss() => Dismissed?.Invoke();
}

/// <summary>
/// Watches display/device messages after startup, waits for the set to stay unchanged for three seconds, then
/// offers to open the workspace that claims the new set. All monitor/message work happens away from the UI thread.
/// </summary>
public sealed class DockingAutoRestore : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CancelWindow = TimeSpan.FromSeconds(5);
    private readonly IWindowSystem windows;
    private readonly Func<IReadOnlyList<Workspace>> workspaces;
    private readonly Func<AppSettings> settings;
    private readonly Func<string?> activeWorkspaceId;
    private readonly Func<bool> strictFocus;
    private readonly Func<bool> gameMode;
    private readonly Action<string> diagnostic;
    private readonly object gate = new();
    private MonitorSetSignature current = MonitorSetSignature.Empty;
    private MonitorSetSignature? previous;
    private DisplayChangeWatcher? watcher;
    private CancellationTokenSource? debounce;
    private CancellationTokenSource? promptCancel;
    private bool started, disposed;
    private int strictSkips;

    public DockingAutoRestore(IWindowSystem windows, Func<IReadOnlyList<Workspace>> workspaces,
        Func<AppSettings> settings, Func<string?> activeWorkspaceId, Func<bool> strictFocus,
        Func<bool> gameMode, Action<string> diagnostic)
    {
        this.windows = windows;
        this.workspaces = workspaces;
        this.settings = settings;
        this.activeWorkspaceId = activeWorkspaceId;
        this.strictFocus = strictFocus;
        this.gameMode = gameMode;
        this.diagnostic = diagnostic;
    }

    /// <summary>Set by the window once it can show the toast on the UI thread.</summary>
    public Action<DockingPrompt>? ShowPrompt { get; set; }
    public event Action? MonitorsChanged;
    public event Action<Workspace>? WorkspaceOpenRequested;
    public MonitorSetSignature CurrentSignature { get { lock (gate) return current; } }

    /// <summary>Captures the current set without triggering. Until then the first stable set is the baseline.</summary>
    public void Start()
    {
        if (started) return;
        var signature = Capture();
        lock (gate)
        {
            if (disposed || started) return;
            current = signature;
            previous = signature;
            started = true;
        }
        watcher = new DisplayChangeWatcher(OnDisplayChange);
        watcher.Start();
    }

    /// <summary>Re-reads monitors for the settings caption; does not change the trigger baseline.</summary>
    public MonitorSetSignature RefreshCurrentSignature()
    {
        var signature = Capture();
        lock (gate) current = signature;
        return signature;
    }

    private MonitorSetSignature Capture()
    {
        try { return MonitorSetSignature.From(windows.GetMonitors()); }
        catch (Exception) { return MonitorSetSignature.Empty; }
    }

    private void OnDisplayChange()
    {
        CancellationToken token;
        lock (gate)
        {
            if (disposed || !started) return;
            debounce?.Cancel();
            debounce = new();
            token = debounce.Token;
        }
        _ = DebounceAsync(token);
    }

    private async Task DebounceAsync(CancellationToken token)
    {
        try { await Task.Delay(Debounce, token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        if (disposed) return;
        var latest = Capture();
        await EvaluateAsync(latest).ConfigureAwait(false);
    }

    private async Task EvaluateAsync(MonitorSetSignature latest)
    {
        string? previousKey;
        lock (gate) previousKey = previous?.MatchKey;
        string? matchId = null;
        try
        {
            var ownership = new Dictionary<string, string>(settings().WorkspaceMonitorSignatures, StringComparer.Ordinal);
            matchId = DockingSignatureOwnership.OwnerOf(ownership, latest.MatchKey);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { /* settings are being replaced */ }
        var list = workspaces().ToArray();
        Workspace? match = matchId is null ? null : list.FirstOrDefault(w => w.Id == matchId);
        bool strict = strictFocus();
        var decision = DockingDecisionRules.Decide(new DockingSituation(false, true, previousKey,
            latest.MatchKey, match?.Id, activeWorkspaceId(), strict, gameMode()));
        lock (gate)
        {
            if (disposed) return;
            current = latest;
            previous = latest;
        }
        if (decision == DockingDecision.StrictFocus) Interlocked.Increment(ref strictSkips);
        diagnostic($"monitors count={latest.Monitors.Count} action={decision.ToString().ToLowerInvariant()} strict_skips={Volatile.Read(ref strictSkips)}");
        MonitorsChanged?.Invoke();
        if (decision != DockingDecision.Open || match is null) return;
        await PromptThenOpenAsync(match).ConfigureAwait(false);
    }

    private async Task PromptThenOpenAsync(Workspace workspace)
    {
        CancellationToken token;
        lock (gate)
        {
            if (disposed) return;
            promptCancel?.Cancel();
            promptCancel = new();
            token = promptCancel.Token;
        }
        var prompt = new DockingPrompt { Message = $"Monitors changed \u2014 opening {workspace.Name}" };
        ShowPrompt?.Invoke(prompt);
        try { await Task.Delay(CancelWindow, token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            prompt.Dismiss();
            diagnostic("monitors prompt=cancelled");
            return;
        }
        prompt.Dismiss();
        if (prompt.Cancelled)
        {
            diagnostic("monitors prompt=cancelled");
            return;
        }
        if (disposed) return;
        if (gameMode())
        {
            diagnostic("monitors prompt=gamemode");
            return;
        }
        if (strictFocus())
        {
            Interlocked.Increment(ref strictSkips);
            diagnostic($"monitors prompt=strict-skip strict_skips={Volatile.Read(ref strictSkips)}");
            return;
        }
        diagnostic("monitors prompt=open");
        WorkspaceOpenRequested?.Invoke(workspace);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            debounce?.Cancel();
            promptCancel?.Cancel();
        }
        watcher?.Dispose();
        watcher = null;
    }
}
