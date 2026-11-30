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

    /// <summary>
    /// A hook that saw no callback this long while the user kept giving input is treated as removed. Needed
    /// because Windows reports only the newest input of any kind: with a dead keyboard hook and a live mouse
    /// hook, mouse input keeps the newest input "seen". A needless reinstall of a silent hook is harmless.
    /// </summary>
    public const long StaleMilliseconds = 120_000;

    /// <summary>
    /// Per-hook decision. Fast rule: settled input that no installed hook saw reinstalls every hook that missed
    /// it. Slow rule: one hook silent for <see cref="StaleMilliseconds"/> while input continued is reinstalled
    /// alone, so a dead keyboard hook cannot hide behind a live mouse hook (and the other way round).
    /// </summary>
    public static (bool Keyboard, bool Mouse) Decide(long now, long lastInput, long lastKeyboard, long lastMouse,
        bool hasKeyboard, bool hasMouse)
    {
        if (lastInput <= 0 || now - lastInput <= GraceMilliseconds) return (false, false);
        long newest = Math.Max(hasKeyboard ? lastKeyboard : 0, hasMouse ? lastMouse : 0);
        if (newest <= 0) return (false, false);
        bool missedByAll = lastInput - newest > GraceMilliseconds;
        long limit = missedByAll ? GraceMilliseconds : StaleMilliseconds;
        bool keyboard = hasKeyboard && lastKeyboard > 0 && lastInput - lastKeyboard > limit;
        bool mouse = hasMouse && lastMouse > 0 && lastInput - lastMouse > limit;
        return (keyboard, mouse);
    }
}
