using Microsoft.Win32;

namespace FlowDesk.App.Services;

/// <summary>
/// The id Explorer writes when the virtual desktop changes. Only a hint that it is time to ask the real
/// desktop backend: reading it is far cheaper than a backend call. Null means "unknown, always ask".
/// </summary>
internal static class DesktopChangeHint
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    public static string? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } id ? Convert.ToHexString(id) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
}
