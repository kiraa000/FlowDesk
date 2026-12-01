namespace FlowDesk.Core.Hotkeys;

public readonly record struct OwnedHotkeyEvent(bool Swallow, bool Armed);

/// <summary>Key codes a hook can track to a matching up. Unicode/packet injections carry vk 0, the
/// VK_PACKET 0xE7 or the vkE8 mask and can arrive without an up; the pseudo keys 0xE7-0xFF never
/// represent a physical key (a live 1.4.2 memory dump showed a stranded vk 0 down blocking every Win tap).</summary>
public static class PhysicalKeyRules
{
    public const int UnicodePacket = 0xE7;
    public const int UnassignedMask = 0xE8;
    public static bool IsTrackable(int key) => key is > 0 and < UnicodePacket;
}

/// <summary>Hook-thread only. Forward every down so Windows can produce WM_HOTKEY (and foreground
/// permission); suppress only the paired up. Only registered bindings may arm a release.</summary>
public sealed class HotkeyInputOwnership
{
    public const long TimeoutMilliseconds = 5000;
    private readonly Dictionary<uint, (long Started, HotkeyBinding Binding)> owned = [];
    private long? maskAltSince;
    public OwnedHotkeyEvent Observe(uint key, bool down, long now, HotkeyBinding? registered = null)
    {
        if (owned.Count != 0)
            foreach (var stale in owned.Where(p => now < p.Value.Started || now - p.Value.Started >= TimeoutMilliseconds).Select(p => p.Key).ToArray()) owned.Remove(stale);
        if (owned.ContainsKey(key))
        {
            if (!down) owned.Remove(key);
            return new(!down, false); // repeat downs must also reach RegisterHotKey
        }
        if (!down || registered is null || registered.VirtualKey != key || KeyChord.IsModifier(key)) return default;
        owned[key] = (now, registered);
        if ((registered.Modifiers & HotkeyCatalog.ModAlt) != 0) maskAltSince = now;
        return new(false, true);
    }
    public bool TakeAltMask(uint key, bool down, long now)
    {
        if (maskAltSince is not long started) return false;
        if (now < started || now - started >= TimeoutMilliseconds) { maskAltSince = null; return false; }
        if (down || key is not (0x12 or 0xA4 or 0xA5)) return false;
        maskAltSince = null;
        return true;
    }
    public void Reset() { owned.Clear(); maskAltSince = null; }
}

public enum LoneWinReason
{
    None, Ignored, OtherKey, Armed, Repeat, Disabled, OtherInput, MouseButton, OtherKeyHeld,
    NoCandidate, NotHeld, HoldTooLong, Tap,
}

public readonly record struct LoneWinDecision(bool Tap, LoneWinReason Reason, bool Reconciled, long HeldMilliseconds);

/// <summary>Non-invasive observation until a qualifying Win-up; never consumes Win-down or other chords.
/// Physical keys and injected Win keys (remappers, accessibility tools) are tracked; any other injected
/// or non-physical key cancels an armed candidate but never enters held. A Win-down reconciles a stale
/// held/mouse state against the real keyboard, so one lost up cannot fail every later tap open.</summary>
public sealed class LoneWindowsKey
{
    public const long MaxHoldMilliseconds = 500;
    private readonly HashSet<int> held = [];
    private int candidate;
    private long started;
    private bool mouseDown;
    public bool IsCandidate => candidate != 0;
    public int HeldCount => held.Count;
    public bool MouseDown => mouseDown;
    public void Reset() { held.Clear(); candidate = 0; mouseDown = false; }
    public void ObserveMouse(bool buttonDown, bool buttonUp, bool wheel, bool injected = false)
    {
        if (injected) return; // another app's synthetic click is not the user's physical input
        if (buttonDown || wheel) candidate = 0;
        if (buttonDown) mouseDown = true;
        if (buttonUp) mouseDown = false;
    }
    public bool ObserveKey(int key, bool down, long now, bool enabled, bool otherInputHeld = false,
        bool injected = false, Func<int, bool>? physical = null) =>
        ObserveDecision(key, down, now, enabled, otherInputHeld, injected, physical).Tap;
    /// <summary><paramref name="physical"/> is sampled only for a Win-down; pass null to keep state machine-only.</summary>
    public LoneWinDecision ObserveDecision(int key, bool down, long now, bool enabled, bool otherInputHeld = false,
        bool injected = false, Func<int, bool>? physical = null)
    {
        bool isWin = key is 0x5B or 0x5C;
        // An injected Win key is still a real user intent (PowerToys/AutoHotkey/accessibility): arm and
        // tap normally. Any other injected or non-physical key never enters held (it may have no up),
        // but its down must still cancel a candidate, or an injected Win+E would also open the palette.
        if (!PhysicalKeyRules.IsTrackable(key) || (injected && !isWin))
        {
            if (down) candidate = 0;
            return new(false, LoneWinReason.Ignored, false, 0);
        }
        if (down)
        {
            // Reconcile only on Win-down: a key-up the hook never saw (secure desktop, timeout) would
            // otherwise keep held.Count > 0 and reject every later tap. Ordinary typing pays nothing.
            bool reconciled = isWin && physical is not null && Reconcile(physical);
            if (!held.Contains(key))
            {
                held.Add(key);
                if (!enabled) { candidate = 0; return new(false, LoneWinReason.Disabled, reconciled, 0); }
                if (!isWin) { candidate = 0; return new(false, LoneWinReason.OtherKey, reconciled, 0); }
                if (held.Count != 1) { candidate = 0; return new(false, LoneWinReason.OtherKeyHeld, reconciled, 0); }
                if (mouseDown) { candidate = 0; return new(false, LoneWinReason.MouseButton, reconciled, 0); }
                if (otherInputHeld) { candidate = 0; return new(false, LoneWinReason.OtherInput, reconciled, 0); }
                candidate = key; started = now;
                return new(false, LoneWinReason.Armed, reconciled, 0);
            }
            if (!enabled) candidate = 0;
            return new(false, LoneWinReason.Repeat, reconciled, 0);
        }
        bool wasHeld = held.Remove(key);
        long heldMs = now >= started ? now - started : -1;
        if (!enabled) { candidate = 0; return new(false, LoneWinReason.Disabled, false, heldMs); }
        if (candidate != key) return new(false, LoneWinReason.NoCandidate, false, heldMs);
        if (!wasHeld) { candidate = 0; return new(false, LoneWinReason.NotHeld, false, heldMs); }
        if (now < started || now - started >= MaxHoldMilliseconds)
        { candidate = 0; return new(false, LoneWinReason.HoldTooLong, false, heldMs); }
        candidate = 0;
        return new(true, LoneWinReason.Tap, false, heldMs);
    }
    private bool Reconcile(Func<int, bool> isDown)
    {
        bool changed = false;
        if (held.Count != 0)
            foreach (var stale in held.Where(k => !isDown(k)).ToArray())
                if (held.Remove(stale)) changed = true;
        if (mouseDown && !isDown(1) && !isDown(2) && !isDown(4) && !isDown(5) && !isDown(6))
        { mouseDown = false; changed = true; }
        return changed;
    }
}
