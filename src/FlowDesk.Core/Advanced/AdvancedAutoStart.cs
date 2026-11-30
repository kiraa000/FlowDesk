using System.Threading;

namespace FlowDesk.Core.Advanced;

/// <summary>Pure inputs for the "Open with FlowDesk" decision: no process, registry or settings access.</summary>
public readonly record struct AutoStartCandidate(AdvancedTool Tool, bool ToggleOn, bool Installed, bool AlreadyRunning);

/// <summary>
/// Decides which Advanced tools FlowDesk starts. A tool starts only when Advanced mode is on, its own toggle is
/// on, it is installed and it is not already running. No process is touched here; the app performs the launch.
/// </summary>
public static class AdvancedAutoStart
{
    public static IReadOnlyList<AdvancedTool> Select(bool advancedEnabled, IEnumerable<AutoStartCandidate> candidates) =>
        !advancedEnabled
            ? []
            : candidates.Where(c => c.ToggleOn && c.Installed && !c.AlreadyRunning).Select(c => c.Tool).ToArray();

    /// <summary>Turning one tool's toggle on while FlowDesk runs starts it once if it is eligible.</summary>
    public static bool StartOnToggle(bool advancedEnabled, AutoStartCandidate candidate) =>
        advancedEnabled && candidate.ToggleOn && candidate.Installed && !candidate.AlreadyRunning;
}

/// <summary>One startup pass per FlowDesk launch; a second activation never starts the tools again.</summary>
public sealed class AdvancedAutoStartGate
{
    private int claimed;

    public bool TryClaimStartup() => Interlocked.Exchange(ref claimed, 1) == 0;
}
