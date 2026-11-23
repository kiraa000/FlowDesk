using System.ComponentModel;
using System.Diagnostics;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal static class CustomCommandExecutor
{
    public static Task RunAsync(CustomCommandLaunch command)
    {
        try
        {
            var start = new ProcessStartInfo(command.Target, command.Arguments)
            { UseShellExecute = true, Verb = command.RunAsAdmin ? "runas" : "", WindowStyle = ProcessWindowStyle.Normal };
            if (!string.IsNullOrEmpty(command.WorkingDirectory)) start.WorkingDirectory = command.WorkingDirectory;
            using var process = Process.Start(start);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        return Task.CompletedTask;
    }
}
