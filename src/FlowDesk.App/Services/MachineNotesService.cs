using System.Runtime.InteropServices;
using FlowDesk.Core.Advanced;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Windows;
using Microsoft.Win32;

namespace FlowDesk.App.Services;

internal static class MachineNotesService
{
    public static void Refresh(string folder, IWindowSystem windows)
    {
        try
        {
            using var os = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string osName = "Windows " + (Environment.OSVersion.Version.Build >= 22000 ? "11" : "10") + " " + os?.GetValue("EditionID") +
                " " + os?.GetValue("DisplayVersion") + " (build " + Environment.OSVersion.Version.Build + "." + os?.GetValue("UBR") + ")";
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            string ram = GlobalMemoryStatusEx(ref memory) ? $"{Math.Round(memory.TotalPhysical / 1073741824.0)} GB" : "Unavailable";
            var gpus = new List<(uint State, string? Description)>();
            for (uint i = 0; i < 32; i++)
            {
                var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                if (!EnumDisplayDevices(null, i, ref device, 0)) break;
                gpus.Add((device.State, device.Description));
            }
            using var browser = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            string progId = browser?.GetValue("ProgId") as string ?? "";
            string browserName = progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase) ? "Google Chrome" :
                progId.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase) ? "Firefox" :
                progId.StartsWith("MSEdgeHTM", StringComparison.OrdinalIgnoreCase) ? "Microsoft Edge" :
                progId.StartsWith("BraveHTML", StringComparison.OrdinalIgnoreCase) ? "Brave" : "Other or unavailable";
            var reader = new WindowsToolReader();
            string tools = string.Join(", ", AdvancedTools.All.Where(t => ToolDetection.Find(t, reader) is not null).Select(t => t.Name));
            var displays = windows.GetMonitors();
            var facts = new AiMachineFacts(osName,
                displays.Count + ": " + string.Join("; ", displays.Select(m => $"{m.Bounds.Width} × {m.Bounds.Height}, {m.Dpi * 100 / 96}%")),
                cpu?.GetValue("ProcessorNameString") as string ?? "Unavailable", ram, string.Join(", ", AiMachineNotes.GpuNames(gpus)),
                browserName, tools.Length == 0 ? "None detected" : tools,
                typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "Unavailable");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "machine.md");
            // Never rewrite an oversized user-edited document.
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) return;
            string? previous = File.Exists(path) ? File.ReadAllText(path) : null;
            string next = AiMachineNotes.Generate(facts, previous);
            if (next != previous)
            {
                // Preserve a document the user edited above "## My notes" before the generated part replaces it.
                if (previous is not null) AiMachineNotes.BackupIfEdited(path, previous);
                File.WriteAllText(path + ".new", next);
                File.Move(path + ".new", path, true);
            }
        }
        catch (Exception) { /* Inventory must never prevent startup. No private diagnostics. */ }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice result, uint flags);
}
