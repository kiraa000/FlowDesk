using System.Runtime.InteropServices;
using FlowDesk.Core.Icons;
using Microsoft.Win32;

namespace FlowDesk.App.Services;

/// <summary>Used only on the icon service's STA. Shortcut targets are inspected, never launched.</summary>
internal sealed class ShellIconCatalog : IAppIconCatalog
{
    private readonly List<(string Link, string Target)> shortcuts = [];
    private DateTime indexed;
    private readonly Dictionary<string, string> packageVersions = new(StringComparer.OrdinalIgnoreCase);
    private DateTime packagesIndexed;

    public AppIconIdentity? File(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            if (System.IO.File.Exists(path))
            {
                var info = new FileInfo(path);
                var stamp = $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var target = ReadTarget(path);
                    if (!string.IsNullOrWhiteSpace(target) && System.IO.File.Exists(target))
                    {
                        var targetInfo = new FileInfo(target);
                        stamp += $":{targetInfo.LastWriteTimeUtc.Ticks}:{targetInfo.Length}";
                    }
                }
                return new(path, stamp);
            }
            if (Directory.Exists(path)) return new(path, Directory.GetLastWriteTimeUtc(path).Ticks.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    public IEnumerable<AppIconIdentity> Shortcuts(string exeName)
    {
        RefreshShortcuts();
        var name = Path.GetFileNameWithoutExtension(exeName);
        // Target matches first; display-name matches support aliases such as "Notepad".
        foreach (var link in shortcuts.OrderByDescending(s => SameName(s.Target, name)))
            if (SameName(link.Target, name) || SameName(link.Link, name))
            {
                var identity = File(link.Link);
                if (identity is not null) yield return identity;
            }
    }

    private static bool SameName(string path, string name) =>
        string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<AppIconIdentity> AppPaths(string exeName)
    {
        // Do not allow row text to choose arbitrary registry subkeys.
        var name = Path.GetFileName(exeName);
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                string? target = null;
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + name);
                    target = (key?.GetValue(null) as string)?.Trim().Trim('"');
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
                if (string.IsNullOrWhiteSpace(target)) continue;
                var identity = File(Environment.ExpandEnvironmentVariables(target));
                if (identity is not null) yield return identity;
            }
    }

    public AppIconIdentity? Packaged(string aumid)
    {
        // Include installed package version in the stamp, so app updates refresh AppsFolder artwork.
        string version = "shell";
        try
        {
            if (DateTime.UtcNow - packagesIndexed >= TimeSpan.FromMinutes(1))
            {
                packageVersions.Clear();
                foreach (var package in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(""))
                    packageVersions[package.Id.FamilyName] = package.Id.FullName;
                packagesIndexed = DateTime.UtcNow;
            }
            if (packageVersions.TryGetValue(aumid.Split('!')[0], out var installed)) version = installed;
        }
        catch (Exception) { /* AppsFolder can still resolve unpackaged AUMIDs. */ }
        return new("shell:AppsFolder\\" + aumid, version);
    }

    private void RefreshShortcuts()
    {
        if (DateTime.UtcNow - indexed < TimeSpan.FromMinutes(1)) return;
        shortcuts.Clear();
        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            foreach (var root in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu })
            {
                var path = Environment.GetFolderPath(root);
                if (!Directory.Exists(path)) continue;
                try
                {
                    var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.ReparsePoint };
                    foreach (var link in Directory.EnumerateFiles(path, "*.lnk", options).Take(4096))
                        shortcuts.Add((link, ReadTarget(link, shell) ?? ""));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception) { /* App Paths / AppsFolder remain valid when scripting is unavailable. */ }
        finally { if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell); }
        indexed = DateTime.UtcNow;
    }

    private static string? ReadTarget(string link, object? sharedShell = null)
    {
        object? shell = null, shortcut = null;
        try
        {
            shell = sharedShell ?? Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
            shortcut = ((dynamic)shell!).CreateShortcut(link);
            return ((dynamic)shortcut).TargetPath is string target ? Environment.ExpandEnvironmentVariables(target) : null;
        }
        catch (Exception) { return null; }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if (sharedShell is null && shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }
}
