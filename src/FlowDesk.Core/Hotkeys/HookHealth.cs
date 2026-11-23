namespace FlowDesk.Core.Hotkeys;

/// <summary>
/// T04: decides when a low-level hook must be re-installed. Windows silently removes a hook whose
/// callback exceeds LowLevelHooksTimeout, so a hook can look installed while it sees nothing.
/// Timestamps are <see cref="Environment.TickCount64"/> milliseconds.
/// </summary>
public static class HookHealth
{
    /// <summary>Physical input this long after the last callback proves the hook missed it.</summary>
    public const long GraceMilliseconds = 2_000;

    /// <summary>
    /// True when settled physical input arrived more than <see cref="GraceMilliseconds"/> after the
    /// last hook callback. The settle window keeps a live, mid-burst callback from being replaced.
    /// </summary>
    public static bool ShouldReinstall(long now, long lastInput, long lastCallback) =>
        lastInput > 0 && lastCallback > 0 &&
        lastInput - lastCallback > GraceMilliseconds &&
        now - lastInput > GraceMilliseconds;
}
