using System.Runtime.InteropServices;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.Services;

internal static class AiWindowAccess
{
    // Fail closed if Windows will not let us inspect the token. Never request elevation.
    public static bool CanControl(WindowInfo window)
    {
        return CanControlElevation(Elevated(window.ProcessId));
    }
    internal static bool CanControlElevation(bool? targetElevated) => targetElevated == false;
    private static bool? Elevated(int id)
    {
        nint process = OpenProcess(0x1000, false, id), token = 0;
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, 8, out token) || !GetTokenInformation(token, 20, out int elevated, 4, out _)) return null;
            return elevated != 0;
        }
        finally { if (token != 0) CloseHandle(token); CloseHandle(process); }
    }
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int kind, out int info, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
