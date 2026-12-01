using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using FlowDesk.Core.Calm;

namespace FlowDesk.App.Services;

/// <summary>Opens the startup apps the user set to "Start 1 minute later", once per sign-in launch of
/// FlowDesk. Best effort and quiet: a failed app is written to the crash log folder, never a dialog.</summary>
public static class StartupDelayHost
{
    private static int claimed;

    /// <summary>Waits <see cref="StartupDelay.Delay"/>, opens the due apps and returns the remembered ids
    /// that no longer apply, for the caller to forget on the UI thread.</summary>
    public static async Task<IReadOnlyList<string>> RunAsync(IReadOnlyCollection<string> ids, Action<string>? log = null)
    {
        if (Interlocked.Exchange(ref claimed, 1) == 1 || ids.Count == 0) return [];
        await Task.Delay(StartupDelay.Delay).ConfigureAwait(false);
        IReadOnlyList<StartupEntry> current;
        try { current = await Task.Run(() => StartupCatalog.Scan(new WindowsRegistryAccess(), new WindowsStartupFolder())).ConfigureAwait(false); }
        catch (Exception ex) { log?.Invoke("Delayed startup: scan failed: " + ex.Message); return []; }
        foreach (var entry in StartupDelay.Due(ids, current))
        {
            try { Launch(entry); }
            catch (Exception ex) { log?.Invoke($"Delayed startup: {entry.Name} could not start: {ex.Message}"); }
        }
        return StartupDelay.Stale(ids, current);
    }

    private static void Launch(StartupEntry entry)
    {
        if (StartupDelay.IsShellFile(entry))
        {
            using var shell = Process.Start(new ProcessStartInfo(entry.Command)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(entry.Command) ?? "",
            });
            return;
        }
        // Run values are command lines; CreateProcess with no application name parses them the same
        // way Windows does at sign-in (quoted or unquoted paths, then arguments).
        string command = Environment.ExpandEnvironmentVariables(entry.Command);
        var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        // lpCommandLine must be a writable buffer.
        if (!CreateProcessW(null, new StringBuilder(command), 0, 0, false, 0, 0, null, ref startup, out var info))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        CloseHandle(info.hProcess); CloseHandle(info.hThread);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? application, StringBuilder commandLine, nint processAttributes, nint threadAttributes,
        bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfo startup, out ProcessInformation info);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
