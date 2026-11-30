using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FlowDesk.App.Services;

internal static class ShortcutForegroundDiagnostic
{
    // Elevated is advisory: higher privilege may block SendInput/moves, not proof of a failed action.
    internal static (string? Executable, string? Class, bool? Elevated) Read(nint window)
    {
        if (window == 0) return default;
        string? exe = null;
        var cls = new StringBuilder(96);
        GetClassNameW(window, cls, cls.Capacity);
        GetWindowThreadProcessId(window, out uint pid);
        try { using var process = Process.GetProcessById((int)pid); exe = process.ProcessName + ".exe"; }
        catch (Exception) { }
        return (exe, cls.ToString(), Elevated(pid) is true && Elevated((uint)Environment.ProcessId) is false);
    }

    private static bool? Elevated(uint pid)
    {
        nint process = OpenProcess(0x1000, false, pid);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, 8, out nint token)) return null;
            try { return GetTokenInformation(token, 20, out int elevation, sizeof(int), out _) ? elevation != 0 : null; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint h, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);
}
