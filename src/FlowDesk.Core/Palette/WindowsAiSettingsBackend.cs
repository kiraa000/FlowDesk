using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FlowDesk.Core.Palette;

public sealed class WindowsAiSettingsBackend(IWindowsAiSettingsPlatform? platform = null) : IAiWindowsSettingsBackend
{
    private readonly IWindowsAiSettingsPlatform os = platform ?? new NativeAiSettingsPlatform();
    internal const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    internal const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    internal const string Cursors = @"Control Panel\Cursors";
    internal const string Accessibility = @"Software\Microsoft\Accessibility";
    internal const string Dwm = @"Software\Microsoft\Windows\DWM";
    internal const string Accent = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    internal const string Desktop = @"Control Panel\Desktop";
    internal sealed record Slot(string Key, string Name, int Kind, int Default = 0);
    internal static Slot[] Slots(string id) => id switch
    {
        "pointer_size" => [new(Cursors, "CursorBaseSize", 4, 32), new(Accessibility, "CursorSize", 4, 1)],
        "pointer_style" => [new(Accessibility, "CursorType", 4)],
        "app_theme" => [new(Personalize, "AppsUseLightTheme", 4, 1)],
        "windows_theme" => [new(Personalize, "SystemUsesLightTheme", 4, 1)],
        "accent_colour" => [new(Dwm, "AccentColor", 4), new(Dwm, "ColorizationColor", 4),
            new(Accent, "AccentColorMenu", 4), new(Accent, "StartColorMenu", 4), new(Desktop, "AutoColorization", 4)],
        "accent_title_bars" => [new(Dwm, "ColorPrevalence", 4)],
        "accent_taskbar" => [new(Personalize, "ColorPrevalence", 4)],
        "transparency" => [new(Personalize, "EnableTransparency", 4, 1)],
        "taskbar_alignment" => [new(Advanced, "TaskbarAl", 4, 1)],
        "file_extensions" => [new(Advanced, "HideFileExt", 4, 1)],
        "hidden_files" => [new(Advanced, "Hidden", 4, 2)],
        "cursor_blink_ms" => [new(Desktop, "CursorBlinkRate", 1)],
        _ => []
    };
    private static (uint Get, uint Set, bool PointerValue) Api(string id) => id switch
    {
        "pointer_speed" => (0x70, 0x71, true),
        "scroll_lines" => (0x68, 0x69, false),
        "double_click_ms" => (0, 0x20, false),
        "mouse_trails" => (0x5e, 0x5d, false),
        "keyboard_delay" => (0x16, 0x17, false),
        "keyboard_rate" => (0x0a, 0x0b, false),
        "client_animations" => (0x1042, 0x1043, true),
        _ => throw new InvalidOperationException("Unknown setting.")
    };
    public int Read(string id)
    {
        if (id == "pointer_precision") return os.ReadMouse()[2] == 0 ? 0 : 1;
        if (id == "taskbar_autohide") return os.GetTaskbarState() & 1;
        if (id == "background_colour") return os.GetWallpaper().Colour;
        if (id == "cursor_blink_ms") { int blink = os.GetBlink(); return blink == -1 ? 0 : blink; }
        var slots = Slots(id);
        if (slots.Length > 0)
        {
            var raw = slots.Select(s => os.ReadRegistry(s.Key, s.Name)).ToArray();
            ValidateRegistry(slots, raw);
            int N(int i) => raw[i].Exists ? raw[i].Number!.Value : slots[i].Default;
            return id switch
            {
                "pointer_size" => N(1), "file_extensions" => N(0) == 0 ? 1 : 0,
                "hidden_files" => N(0) == 1 ? 1 : 0,
                "accent_colour" => SwapColour(N(0) & 0xffffff),
                _ => N(0)
            };
        }
        var api = Api(id);
        return os.ReadSpi(id == "double_click_ms" ? 0 : api.Get);
    }
    public void Apply(string id, int value)
    {
        if (AiWindowsSettings.Find(id) is not { } entry || !entry.AcceptsStored(value)) throw new InvalidOperationException("Invalid setting value.");
        if (id == "pointer_precision") { os.WriteMouse(value == 1 ? [6, 10, 1] : [0, 0, 0]); return; }
        if (id == "taskbar_autohide") { os.SetTaskbarState((os.GetTaskbarState() & ~1) | value); return; }
        if (id == "background_colour")
        {
            var current = os.GetWallpaper(); ValidateWallpaper(current);
            if (current.Slideshow) throw new AiSettingRefusedException("A slideshow is active. Choose a picture or solid colour in Windows Settings first.");
            os.SetSolidBackground(value); return;
        }
        var slots = Slots(id);
        if (slots.Length > 0)
        {
            if (id == "cursor_blink_ms")
            {
                os.WriteRegistry(slots[0].Key, slots[0].Name, new(true, 1, Text: (value == 0 ? -1 : value).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                os.SetBlink(value == 0 ? -1 : value);
            }
            else
            {
                int[] numbers = id switch
                {
                    "pointer_size" => [32 + (value - 1) * 16, value],
                    "accent_colour" => [unchecked((int)(0xff000000u | (uint)SwapColour(value))), unchecked((int)(0xff000000u | (uint)value)),
                        unchecked((int)(0xff000000u | (uint)SwapColour(value))), unchecked((int)(0xff000000u | (uint)SwapColour(value))), 0],
                    "file_extensions" => [value == 1 ? 0 : 1], "hidden_files" => [value == 1 ? 1 : 2], _ => [value]
                };
                for (int i = 0; i < slots.Length; i++) os.WriteRegistry(slots[i].Key, slots[i].Name, new(true, 4, numbers[i]));
            }
            Notify(id); return;
        }
        var api = Api(id);
        // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE: persist to the current user's profile and notify apps.
        os.WriteSpi(api.Set, api.PointerValue ? 0 : (uint)value, api.PointerValue ? (nint)value : 0);
    }
    public AiSettingSnapshot Capture(string id)
    {
        if (id == "pointer_precision") { var tuple = os.ReadMouse(); return new(tuple[2] == 0 ? 0 : 1, Mouse: tuple); }
        if (id == "taskbar_autohide") { int state = os.GetTaskbarState(); return new(state & 1, Native: state); }
        if (id == "background_colour")
        {
            var wallpaper = os.GetWallpaper(); ValidateWallpaper(wallpaper);
            if (wallpaper.Slideshow) throw new AiSettingRefusedException("A slideshow is active. Choose a picture or solid colour in Windows Settings first.");
            // A solid-colour background has no picture to enable. Record it as disabled so Undo can
            // reproduce it with Enable(false) and re-capture it as an exact match instead of retrying forever.
            if (wallpaper.SolidColour) wallpaper = wallpaper with { Enabled = false };
            return new(wallpaper.Colour, Wallpaper: wallpaper);
        }
        var slots = Slots(id);
        return slots.Length == 0 ? new(Read(id)) : new(Read(id), slots.Select(s => os.ReadRegistry(s.Key, s.Name)).ToArray(),
            Native: id == "cursor_blink_ms" ? os.GetBlink() : null);
    }
    public void Restore(string id, AiSettingSnapshot state)
    {
        ValidateSnapshot(id, state);
        if (state.Mouse is { } tuple) { os.WriteMouse(tuple); return; }
        if (state.Wallpaper is { } wallpaper) { os.RestoreWallpaper(wallpaper); return; }
        if (id == "taskbar_autohide") { os.SetTaskbarState(state.Native!.Value); return; }
        if (state.Registry is { } registry)
        {
            var slots = Slots(id);
            for (int i = 0; i < slots.Length; i++) os.WriteRegistry(slots[i].Key, slots[i].Name, registry[i]);
            if (id == "cursor_blink_ms") os.SetBlink(state.Native!.Value);
            Notify(id); return;
        }
        Apply(id, state.Value); // Original 048 journals contained only SPI integers.
    }
    public void ValidateSnapshot(string id, AiSettingSnapshot state)
    {
        if (AiWindowsSettings.Find(id) is not { } entry || (!entry.AcceptsStored(state.Value) && !(id == "pointer_style" && state.Value == 3))) throw new InvalidOperationException("The previous value cannot be safely restored.");
        var slots = Slots(id);
        if (slots.Length > 0) ValidateRegistry(slots, state.Registry ?? throw new InvalidOperationException("Missing registry snapshot."));
        else if (state.Registry is not null) throw new InvalidOperationException("Unexpected registry snapshot.");
        if (id == "pointer_precision")
        {
            if (state.Mouse is not { Length: 3 } m || m[0] < 0 || m[1] < 0 || m[2] is < 0 or > 2 || state.Value != (m[2] == 0 ? 0 : 1)) throw new InvalidOperationException("Invalid mouse snapshot.");
        }
        else if (state.Mouse is not null) throw new InvalidOperationException("Unexpected mouse snapshot.");
        if (id == "background_colour") ValidateWallpaper(state.Wallpaper ?? throw new InvalidOperationException("Missing wallpaper snapshot."));
        else if (state.Wallpaper is not null) throw new InvalidOperationException("Unexpected wallpaper snapshot.");
        if (id == "taskbar_autohide" && (state.Native is not (>= 0 and <= 3) || (state.Native.Value & 1) != state.Value)) throw new InvalidOperationException("Invalid taskbar snapshot.");
        if (id == "cursor_blink_ms" && (state.Native is null || state.Native is < -1 or 0)) throw new InvalidOperationException("Invalid blink snapshot.");
        if (id is not ("taskbar_autohide" or "cursor_blink_ms") && state.Native is not null) throw new InvalidOperationException("Unexpected native snapshot.");
    }
    private static void ValidateRegistry(Slot[] slots, AiRegistryValue[] values)
    {
        if (values.Length != slots.Length) throw new InvalidOperationException("Invalid registry snapshot.");
        for (int i = 0; i < slots.Length; i++)
        {
            var v = values[i];
            if (v is null || (v.Exists && (v.Kind != slots[i].Kind || (v.Kind == 4 ? v.Number is null || v.Text is not null :
                v.Number is not null || v.Text is not { Length: <= 32 } || !int.TryParse(v.Text, out _)))))
                throw new InvalidOperationException("The registry value has an unsupported type.");
        }
    }
    private static void ValidateWallpaper(AiWallpaperSnapshot state)
    {
        if (state.Slideshow) throw new AiSettingRefusedException("A slideshow is active. Choose a picture or solid colour in Windows Settings first.");
        if (state.Colour is < 0 or > 0xffffff || state.Position is < 0 or > 5 || state.Monitors is not { Length: > 0 and <= 16 } ||
            state.Monitors.Any(m => m is null || m.Monitor.Length is < 1 or > 1024 || m.Path.Length > 32767 ||
                (m.Path.Length > 0 && (!Path.IsPathFullyQualified(m.Path) || m.Path.StartsWith(@"\\", StringComparison.Ordinal) || m.Path.Contains('\0')))))
            throw new InvalidOperationException("The wallpaper cannot be safely restored.");
    }
    /// <summary>Best effort: the registry write is the change and is verified by reading it back. A refused
    /// refresh signal must not turn a written value into a failed batch, a rollback, and an Undo that never clears.</summary>
    private void Notify(string id)
    {
        void Try(Action signal) { try { signal(); } catch (Exception) { } }
        if (id is "pointer_size" or "pointer_style") { Try(os.ReloadCursors); Try(() => os.Broadcast("Accessibility")); }
        else if (id is "file_extensions" or "hidden_files") { Try(() => os.Broadcast("Policy")); Try(os.RefreshExplorer); }
        else if (id == "taskbar_alignment") Try(() => os.Broadcast("TraySettings"));
        else if (id == "cursor_blink_ms") Try(() => os.Broadcast(@"Control Panel\Desktop"));
        else { Try(() => os.Broadcast("ImmersiveColorSet")); Try(() => os.Broadcast("WindowsThemeElement")); }
    }
    internal static int SwapColour(int rgb) => ((rgb & 0xff) << 16) | (rgb & 0xff00) | ((rgb >> 16) & 0xff);
}
