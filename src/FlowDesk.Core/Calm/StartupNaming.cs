namespace FlowDesk.Core.Calm;

/// <summary>The name and icon an App layer resolved for one startup entry.</summary>
public sealed record StartupAppDisplay(string Name, string IconPath, string IconExeName);

/// <summary>
/// Turns Run-key and Startup-folder identifiers into names a person recognises. The raw entry
/// name stays the identity everywhere; only the display text and icon change.
/// </summary>
public static class StartupNaming
{
    private const int MaximumVersionTextLength = 60;
    private static readonly HashSet<string> HostExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "rundll32", "cmd", "powershell", "pwsh", "wscript", "cscript", "mshta", "conhost",
        "explorer", "javaw", "java", "python", "pythonw", "node",
    };

    /// <summary>
    /// True for a command host such as rundll32 or cmd. Its own version text describes the host,
    /// not the app the Run entry starts, so the cleaned entry name is the useful label.
    /// </summary>
    public static bool IsHost(string? exePathOrName)
    {
        string text = (exePathOrName ?? "").Trim();
        if (text.Length == 0) return false;
        string name = Path.GetFileNameWithoutExtension(text);
        return name.Length > 0 && HostExecutables.Contains(name);
    }

    /// <summary>The exe named by Squirrel's <c>--processStart</c> argument, or null.</summary>
    public static string? SquirrelProcessName(string? command)
    {
        string text = command ?? "";
        int index = text.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            int after = index + "--processStart".Length;
            if (after < text.Length && (char.IsWhiteSpace(text[after]) || text[after] == '='))
            {
                int start = after;
                while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
                if (start < text.Length && text[start] == '=')
                {
                    start++;
                    while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
                }
                if (start < text.Length)
                {
                    string value;
                    if (text[start] == '"')
                    {
                        int end = text.IndexOf('"', start + 1);
                        value = end > start + 1 ? text[(start + 1)..end] : "";
                    }
                    else
                    {
                        int end = start;
                        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                        value = text[start..end];
                    }
                    value = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
                    if (value.Length > 0) return Path.GetFileName(value);
                }
            }
            index = text.IndexOf("--processStart", index + 1, StringComparison.OrdinalIgnoreCase);
        }
        return null;
    }

    /// <summary>The executable (or shortcut) token from a Run command line, expanded for %variables%.</summary>
    public static (string Path, string Name) CommandToken(string command)
    {
        string text = (command ?? "").Trim(), token;
        // Startup-folder entries are a single path, which may itself contain spaces ("Daily Notes.lnk").
        if (text.Length > 0 && Path.IsPathFullyQualified(text) && IsSinglePath(text))
            return (text, Path.GetFileNameWithoutExtension(text));
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            token = end > 1 ? text[1..end] : "";
        }
        else
        {
            int space = text.IndexOf(' ');
            token = space < 0 ? text : text[..space];
        }
        string expanded = Environment.ExpandEnvironmentVariables(token);
        string name = Path.GetFileNameWithoutExtension(expanded);
        return Path.IsPathFullyQualified(expanded) ? (expanded, name) : ("", name);
    }

    private static bool IsSinglePath(string text)
    {
        try
        {
            if (File.Exists(text) || Directory.Exists(text)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { /* fall through to the extension check */ }
        return Path.GetExtension(text).ToLowerInvariant() is
            ".lnk" or ".exe" or ".bat" or ".cmd" or ".com" or ".scr" or ".ps1" or ".vbs" or ".url";
    }

    /// <summary>
    /// Removes the suffixes Windows and installers add to startup entries: ".lnk", " - Shortcut",
    /// ".exe", and a trailing "-" or "_" plus 16 or more hex characters (Squirrel/Microsoft ids).
    /// </summary>
    public static string Clean(string rawName)
    {
        string fallback = (rawName ?? "").Trim();
        string name = fallback;
        for (int pass = 0; pass < 4; pass++)
        {
            string before = name;
            if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name = name[..^4].TrimEnd();
            if (name.EndsWith(" - Shortcut", StringComparison.OrdinalIgnoreCase)) name = name[..^11].TrimEnd();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4].TrimEnd();
            if (before == name) break;
        }
        int hex = name.Length;
        while (hex > 0 && char.IsAsciiHexDigit(name[hex - 1])) hex--;
        if (hex < name.Length && name.Length - hex >= 16 && hex > 0 && name[hex - 1] is '-' or '_')
            name = name[..(hex - 1)].TrimEnd();
        return name.Length == 0 ? fallback : name;
    }

    public static bool IsUsefulFileDescription(string? value, string? exePath)
    {
        if (!IsUsefulVersionText(value)) return false;
        string exeName = Path.GetFileNameWithoutExtension(exePath ?? "");
        return exeName.Length == 0 || !value!.Trim().Equals(exeName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A Windows-wide product name says nothing about the app that is starting.</summary>
    public static bool IsUsefulProductName(string? value)
    {
        if (!IsUsefulVersionText(value)) return false;
        string text = value!.Trim();
        return !(text.Contains("Windows", StringComparison.OrdinalIgnoreCase) &&
                 text.Contains("Operating System", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsUsefulVersionText(string? value)
    {
        string text = value?.Trim() ?? "";
        return text.Length is > 0 and <= MaximumVersionTextLength && !text.Any(char.IsControl);
    }

    /// <summary>FileDescription, then ProductName, then the cleaned entry name. A host keeps the
    /// entry name because its version text describes the host, not the app it starts.</summary>
    public static string Friendly(string rawName, string? fileDescription, string? productName, string? exePath)
    {
        if (IsHost(exePath)) return Clean(rawName);
        if (IsUsefulFileDescription(fileDescription, exePath)) return fileDescription!.Trim();
        if (IsUsefulProductName(productName)) return productName!.Trim();
        return Clean(rawName);
    }
}
