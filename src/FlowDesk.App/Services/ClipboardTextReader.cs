using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>Only called on explicit user actions (never a palette query or global hook).</summary>
internal static class ClipboardTextReader
{
    public static string ReadExplicit() => ReadCore(respectPrivacy: false);
    public static string ReadForExpansion() => ReadCore(respectPrivacy: true);
    /// <summary>A palette snippet's {clipboard} placeholder is expansion, never an explicit clipboard paste.</summary>
    public static string ReadForSnippet() => ReadCore(respectPrivacy: true);
    /// <summary>
    /// An explicit AI read may return one character over the AI bound so its error is explicit.
    /// Automatic expansion reads get the snippet bound instead: a clipboard up to 32,000 characters is
    /// returned as-is, and a larger one becomes an over-limit string so expansion fails instead of truncating.
    /// </summary>
    internal static int MaxCharacters(bool automatic) =>
        automatic ? SnippetExpander.MaxExpandedLength : AiTextSubmission.MaxCharacters;
    private static string ReadCore(bool respectPrivacy)
    {
        uint exclude = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        uint history = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        uint cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");
        if (respectPrivacy && (exclude == 0 || history == 0 || cloud == 0)) return "";
        if (!OpenClipboard(0)) return "";
        try
        {
            bool AllowsAutomaticRead() => ClipboardPrivacyReader.Read(exclude, history, cloud).AllowsCapture(selfWrite: false);
            if (respectPrivacy && !AllowsAutomaticRead()) return "";
            nint handle = GetClipboardData(13);
            if (handle == 0) return "";
            if (respectPrivacy && !AllowsAutomaticRead()) return ""; // delayed rendering may add privacy metadata
            nuint bytes = GlobalSize(handle);
            nint value = GlobalLock(handle); if (value == 0) return "";
            int limit = MaxCharacters(respectPrivacy);
            try
            {
                int max = (int)Math.Min(bytes / 2, (nuint)(limit + 2));
                int length = 0;
                while (length < max && Marshal.ReadInt16(value, length * 2) != 0) length++;
                // Return one char over the bound so callers see an explicit over-limit value, not a truncation.
                return length < max ? Marshal.PtrToStringUni(value, length) ?? "" : new string('x', limit + 1);
            }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
    }
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
}
