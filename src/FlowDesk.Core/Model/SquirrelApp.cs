using System.Text;

namespace FlowDesk.Core.Model;

/// <summary>
/// Squirrel.Windows apps (Discord, Slack, Teams classic) keep a stable Update.exe beside versioned
/// app-x.y.z folders. These helpers give the app ONE identity whichever path was saved, keep the
/// Update.exe wrapper out of the user's arguments, and quote the wrapper the way Windows parses it.
/// </summary>
public static class SquirrelApp
{
    public const string UpdaterExe = "Update.exe";
    private const string ProcessStart = "--processStart";
    private const string ProcessStartArgs = "--process-start-args";

    /// <summary>True when the program itself is Squirrel's Update.exe.</summary>
    public static bool IsUpdater(string? exePath) => AppKeys.ExeName(exePath) == "update";

    /// <summary>
    /// Splits "...\Discord\app-1.0.9\Discord.exe" into root "...\Discord", file "Discord.exe"
    /// and version folder "app-1.0.9". False for any other path.
    /// </summary>
    public static bool TrySplitVersioned(string? exePath, out string root, out string appFileName, out string versionFolder)
    {
        root = ""; appFileName = ""; versionFolder = "";
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            var parent = dir is null ? null : Path.GetDirectoryName(dir);
            if (dir is null || parent is null) return false;
            versionFolder = Path.GetFileName(dir);
            if (!versionFolder.StartsWith("app-", StringComparison.OrdinalIgnoreCase)
                || !Version.TryParse(versionFolder[4..], out _)) return false;
            root = parent; appFileName = Path.GetFileName(exePath);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return false; }
    }

    /// <summary>
    /// Stable path identity: the version folder is removed so an update does not look like a new app.
    /// This is what matching, grouping and the roaming key use.
    /// </summary>
    public static string CanonicalPath(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return "";
        try
        {
            string path = exePath.Replace('/', '\\');
            return TrySplitVersioned(path, out var root, out var file, out _)
                ? root.TrimEnd('\\') + "\\" + file : path;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return exePath; }
    }

    /// <summary>Identity key for persisted items: a wrapper and the versioned exe produce the same key.</summary>
    public static string IdentityKey(string? exePath, string? aumid, string? arguments)
    {
        if (!string.IsNullOrEmpty(aumid)) return "aumid:" + aumid.ToLowerInvariant();
        if (IsUpdater(exePath) && TryParseWrapper(arguments, out var appFileName, out _))
        {
            string root = "";
            try { root = Path.GetDirectoryName(exePath) ?? ""; }
            catch (Exception ex) when (ex is ArgumentException or IOException) { }
            return "exe:" + CanonicalPath(Path.Combine(root, appFileName)).Trim().ToLowerInvariant();
        }
        return "exe:" + CanonicalPath(exePath).Trim().ToLowerInvariant();
    }

    /// <summary>The app's own arguments, never the Update.exe wrapper.</summary>
    public static string? OwnArguments(string? exePath, string? arguments) =>
        IsUpdater(exePath) && TryParseWrapper(arguments, out _, out var own) ? own : arguments;

    /// <summary>
    /// Stored arguments after the user edits the arguments field. A legacy/unresolved wrapper is
    /// rebuilt around the same app exe name so updating keeps launching; otherwise the text is used as is.
    /// </summary>
    public static string? WithOwnArguments(string? exePath, string? arguments, string? own)
    {
        if (IsUpdater(exePath) && TryParseWrapper(arguments, out var appFileName, out _))
            return WrapperArguments(appFileName, own);
        return own;
    }

    /// <summary>
    /// A saved Update.exe wrapper becomes the installed versioned app exe plus its own arguments.
    /// When no installed app-x.y.z exe can be found the wrapper is left unchanged so old data still launches.
    /// </summary>
    public static AppRef Normalize(AppRef app)
    {
        if (!string.IsNullOrEmpty(app.Aumid) || !IsUpdater(app.ExePath)
            || !TryParseWrapper(app.Arguments, out var appFileName, out var own)) return app;
        try
        {
            string root = Path.GetDirectoryName(app.ExePath) ?? "";
            if (FindAppExe(root, appFileName) is not { } exe) return app;
            var copy = app.Clone();
            copy.ExePath = exe;
            copy.Arguments = own.Length == 0 ? null : own;
            return copy;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return app; }
    }

    /// <summary>Newest installed "app-x.y.z\appFileName" under a Squirrel root, or null.</summary>
    public static string? FindAppExe(string root, string appFileName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(appFileName) || !Directory.Exists(root)) return null;
            return Directory.GetDirectories(root, "app-*")
                .Select(d => (Dir: d, Ver: Version.TryParse(Path.GetFileName(d)[4..], out var v) ? v : null))
                .Where(x => x.Ver is not null && File.Exists(Path.Combine(x.Dir, appFileName)))
                .OrderByDescending(x => x.Ver)
                .Select(x => Path.Combine(x.Dir, appFileName))
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Reads "App.exe" and the app's own arguments out of an Update.exe wrapper command line.</summary>
    public static bool TryParseWrapper(string? arguments, out string appFileName, out string ownArguments)
    {
        appFileName = ""; ownArguments = "";
        if (string.IsNullOrWhiteSpace(arguments)) return false;
        int start = FindFlag(arguments, ProcessStart, 0, out int valueStart);
        if (start < 0) return false;
        if (ReadValue(arguments, valueStart, out var app, out int afterApp) is false || string.IsNullOrWhiteSpace(app)) return false;
        appFileName = app;
        int argsFlag = FindFlag(arguments, ProcessStartArgs, afterApp, out int argsStart);
        if (argsFlag >= 0 && ReadValue(arguments, argsStart, out var own, out _)) ownArguments = own;
        return true;
    }

    /// <summary>The full Update.exe command line for an app and the app's own arguments.</summary>
    public static string WrapperArguments(string appFileName, string? ownArguments) =>
        ProcessStart + " " + QuoteAlways(appFileName)
        + (string.IsNullOrEmpty(ownArguments) ? "" : " " + ProcessStartArgs + " " + QuoteAlways(ownArguments));

    // Wrapper values are always quoted: Squirrel's own shortcuts do, and a quoted value round-trips
    // even when the app name has no spaces.
    private static string QuoteAlways(string value) => QuoteCore(value);

    /// <summary>
    /// Quotes one argument following CommandLineToArgvW rules: backslashes are only special
    /// before a quote, and a trailing backslash is doubled so it cannot escape the closing quote.
    /// </summary>
    public static string QuoteArgument(string value)
    {
        if (value.Length == 0) return "\"\"";
        if (!value.Any(c => c is ' ' or '\t' or '\n' or '\v' or '"')) return value;
        return QuoteCore(value);
    }

    private static string QuoteCore(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1); sb.Append('"'); backslashes = 0;
                continue;
            }
            sb.Append('\\', backslashes); backslashes = 0; sb.Append(c);
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    // Finds a flag at a token boundary and returns the index where its value starts.
    private static int FindFlag(string text, string flag, int from, out int valueStart)
    {
        valueStart = -1;
        for (int i = from; i <= text.Length - flag.Length; i++)
        {
            if (string.Compare(text, i, flag, 0, flag.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
            if (i > 0 && !char.IsWhiteSpace(text[i - 1])) continue;
            int end = i + flag.Length;
            if (end < text.Length && !char.IsWhiteSpace(text[end])) continue;
            valueStart = end; return i;
        }
        return -1;
    }

    // Reads one command-line value (quoted or bare), tolerating legacy wrappers whose only escape was \".
    private static bool ReadValue(string text, int from, out string value, out int after)
    {
        value = ""; after = from;
        int i = from;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length) return false;
        if (text[i] == '"')
        {
            after = ReadQuoted(text, i + 1, out value, out bool closed);
            if (closed) return true;
            // Legacy SquirrelArguments escaped only quotes: "C:\dir\" left the closing quote dangling.
            int last = text.LastIndexOf('"');
            if (last > i)
            {
                value = text[(i + 1)..last].Replace("\\\"", "\"");
                after = last + 1;
                return true;
            }
            return false;
        }
        int start = i;
        while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
        value = text[start..i]; after = i;
        return value.Length > 0;
    }

    // Standard Windows quoted-value parsing; returns the index just after the value.
    private static int ReadQuoted(string text, int i, out string value, out bool closed)
    {
        var sb = new StringBuilder();
        closed = false;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\')
            {
                int count = 0;
                while (i < text.Length && text[i] == '\\') { count++; i++; }
                if (i < text.Length && text[i] == '"')
                {
                    sb.Append('\\', count / 2);
                    if (count % 2 == 1) { sb.Append('"'); i++; continue; }
                    i++; closed = true; // even count: this quote closes the value
                    value = sb.ToString();
                    return i;
                }
                sb.Append('\\', count);
                continue;
            }
            if (c == '"') { i++; closed = true; value = sb.ToString(); return i; }
            sb.Append(c); i++;
        }
        value = sb.ToString();
        return i;
    }
}
