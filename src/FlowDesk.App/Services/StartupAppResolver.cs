using System.Diagnostics;
using System.Runtime.InteropServices;
using FlowDesk.Core.Calm;

namespace FlowDesk.App.Services;

/// <summary>
/// Resolves startup entries to a friendly name and icon. Shortcut targets and version resources are
/// read on a short-lived STA thread so the UI thread never touches COM or a slow file.
/// </summary>
internal static class StartupAppResolver
{
    private sealed record ShortcutInfo(string? Target, string? Icon);

    public static IReadOnlyDictionary<string, StartupAppDisplay> Describe(IReadOnlyList<StartupEntry> entries)
    {
        if (entries.Count == 0) return new Dictionary<string, StartupAppDisplay>(StringComparer.Ordinal);
        return OnSta(() =>
        {
            var result = new Dictionary<string, StartupAppDisplay>(entries.Count, StringComparer.Ordinal);
            foreach (var entry in entries) result[entry.Id] = Resolve(entry);
            return result;
        });
    }

    private static StartupAppDisplay Resolve(StartupEntry entry)
    {
        (string Path, string Name) token = StartupNaming.CommandToken(entry.Command);
        string? target = token.Path;
        string? shortcutIcon = null;
        if (token.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(token.Path))
        {
            var shortcut = ReadShortcut(token.Path);
            if (!string.IsNullOrWhiteSpace(shortcut.Target)) target = shortcut.Target;
            shortcutIcon = shortcut.Icon;
        }
        string exePath = !string.IsNullOrEmpty(target) && File.Exists(target) ? target : "";
        string exeName = exePath.Length > 0 ? exePath : token.Path.Length > 0 ? token.Path : token.Name;
        string hostIcon = exePath.Length > 0 ? exePath
            : shortcutIcon is { Length: > 0 } && File.Exists(shortcutIcon) ? shortcutIcon
            : token.Path.Length > 0 && File.Exists(token.Path) ? token.Path : "";
        string? squirrelProcess = StartupNaming.SquirrelProcessName(entry.Command);
        bool squirrel = squirrelProcess is not null &&
            Path.GetFileNameWithoutExtension(exeName).Equals("Update", StringComparison.OrdinalIgnoreCase);
        if (squirrel)
        {
            string? appExe = FindSquirrelAppExe(exePath, squirrelProcess!);
            if (appExe is not null)
            {
                VersionText(appExe, out var appDescription, out var appProduct);
                string appName = StartupNaming.Friendly(squirrelProcess!, appDescription, appProduct, appExe);
                return new(appName, appExe, Path.GetFileNameWithoutExtension(appExe));
            }
            // No app-* copy: the process name is still the best label; keep the host icon.
            return new(StartupNaming.Clean(squirrelProcess!), hostIcon,
                hostIcon.Length > 0 ? Path.GetFileNameWithoutExtension(hostIcon) : token.Name);
        }
        bool host = StartupNaming.IsHost(exeName);
        string? description = null, product = null;
        if (!host && exePath.Length > 0) VersionText(exePath, out description, out product);
        string name = host ? StartupNaming.Clean(entry.Name)
            : StartupNaming.Friendly(entry.Name, description, product, exeName);
        string icon = host || exePath.Length == 0 ? hostIcon : exePath;
        string iconName = icon.Length > 0 ? Path.GetFileNameWithoutExtension(icon) : token.Name;
        return new StartupAppDisplay(name, icon, iconName);
    }

    private static void VersionText(string exePath, out string? description, out string? product)
    {
        description = null; product = null;
        try
        {
            var version = FileVersionInfo.GetVersionInfo(exePath);
            description = version.FileDescription;
            product = version.ProductName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { /* A protected or malformed exe falls back to its cleaned name. */ }
    }

    /// <summary>Squirrel keeps the app exe in an app-* folder next to Update.exe; a direct sibling
    /// still wins so portable layouts work too. Only top-level app folders are checked.</summary>
    private static string? FindSquirrelAppExe(string updateExe, string processName)
    {
        try
        {
            string? folder = Path.GetDirectoryName(updateExe);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            foreach (string candidate in SquirrelCandidates(folder, processName))
                if (File.Exists(candidate)) return candidate;
            foreach (var child in new DirectoryInfo(folder).EnumerateDirectories("app-*")
                         .OrderByDescending(directory => directory.LastWriteTimeUtc).Take(20))
                foreach (string candidate in SquirrelCandidates(child.FullName, processName))
                    if (File.Exists(candidate)) return candidate;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { /* A locked install folder keeps the cleaned process name. */ }
        return null;
    }

    private static IEnumerable<string> SquirrelCandidates(string folder, string processName)
    {
        yield return Path.Combine(folder, processName);
        if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            yield return Path.Combine(folder, processName + ".exe");
    }

    private static ShortcutInfo ReadShortcut(string link)
    {
        object? shell = null, shortcut = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            if (shell is null) return new(null, null);
            shortcut = ((dynamic)shell).CreateShortcut(link);
            string? target = ((dynamic)shortcut).TargetPath as string;
            string? icon = IconFile(((dynamic)shortcut).IconLocation as string);
            return new(string.IsNullOrWhiteSpace(target) ? null : Environment.ExpandEnvironmentVariables(target), icon);
        }
        catch (Exception) { return new(null, null); }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }

    private static string? IconFile(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        string text = Environment.ExpandEnvironmentVariables(location.Trim()).Trim('"');
        int comma = text.LastIndexOf(',');
        if (comma > 2 && int.TryParse(text[(comma + 1)..].Trim(), out _)) text = text[..comma].Trim().Trim('"');
        return text.Length > 0 && File.Exists(text) ? text : null;
    }

    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        var thread = new Thread(() => { try { result = work(); } catch (Exception) { } })
        { IsBackground = true, Name = "FlowDesk startup app names" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }
}
