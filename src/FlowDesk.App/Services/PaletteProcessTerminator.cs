using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace FlowDesk.App.Services;

/// <summary>Fail closed. Query and terminate through the SAME process handle, never a reopened PID.</summary>
internal static class PaletteProcessTerminator
{
    internal static long? CreationTime(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return process.StartTime.ToUniversalTime().ToFileTimeUtc(); }
        catch { return null; }
    }

    internal static string? End(int processId, long? expectedCreation, Func<bool> stillSameWindow)
    {
        const string refused = "Cannot end elevated, system, protected, or another user's process.";
        if (processId <= 4 || processId == Environment.ProcessId || expectedCreation is null) return refused;
        using var process = OpenProcess(0x1001, false, processId); // QUERY_LIMITED_INFORMATION | TERMINATE
        if (process.IsInvalid) return refused;
        if (!GetProcessTimes(process, out long created, out _, out _, out _) || created != expectedCreation)
            return "That process is no longer available or cannot be ended.";
        if (!IsProcessCritical(process, out bool critical) || critical || !OpenProcessToken(process, 8, out var token)) return refused;
        using (token)
        {
            if (!GetTokenInformation(token, 20, out int elevated, sizeof(int), out _) || elevated != 0) return refused;
            try
            {
                using var identity = new WindowsIdentity(token.DangerousGetHandle());
                using var current = WindowsIdentity.GetCurrent();
                if (identity.User is null || identity.User != current.User || identity.IsSystem) return refused;
            }
            catch { return refused; }
        }
        if (!stillSameWindow()) return "That window is no longer available.";
        return TerminateProcess(process, 1) ? null : "The process could not be ended. It may be protected.";
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool IsProcessCritical(SafeProcessHandle process, [MarshalAs(UnmanagedType.Bool)] out bool critical);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int length, out int needed);
}
