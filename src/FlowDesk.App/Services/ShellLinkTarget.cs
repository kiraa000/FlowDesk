using System.Runtime.InteropServices;
using System.Text;

namespace FlowDesk.App.Services;

/// <summary>
/// Reads where a .lnk points through the typed Shell interfaces. Late-bound WScript.Shell calls cached type
/// information from another thread's COM apartment and failed at random once that thread had ended.
/// Call on an STA thread.
/// </summary>
internal static class ShellLinkTarget
{
    /// <summary>The target path, or null when the link has no file-system target. Throws when the file is not a link.</summary>
    public static string? Read(string linkPath)
    {
        object link = new ShellLink();
        try
        {
            Marshal.ThrowExceptionForHR(((IPersistFile)link).Load(linkPath, 0)); // STGM_READ
            var target = new StringBuilder(32768);
            int result = ((IShellLinkW)link).GetPath(target, target.Capacity, 0, 0);
            Marshal.ThrowExceptionForHR(result);
            return result == 0 && target.Length > 0 ? target.ToString() : null;
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

    // Only the first method is called; the rest of the vtable is not needed because nothing after it is used.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, nint findData, uint flags);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        [PreserveSig] int GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode);
    }
}
