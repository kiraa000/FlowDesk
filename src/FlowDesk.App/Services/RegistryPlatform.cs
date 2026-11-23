using System.Diagnostics;
using FlowDesk.Core.Palette;
using Microsoft.Win32;

namespace FlowDesk.App.Services;

/// <summary>
/// Read-only registry backend for the palette. The only write is Regedit's LastKey, performed by
/// <see cref="OpenInRegeditAsync"/> when the user explicitly opens a key; searching never writes or launches.
/// </summary>
internal sealed class RegistryPlatform : IRegistryCatalog, IRegistryCatalogAsync, IRegistryLauncher
{
    private const string RegeditKey = @"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit";

    public IReadOnlyList<string> FindChildKeys(RegistryKeyPath parent, string partial, int limit)
    {
        if (limit <= 0) return [];
        using var baseKey = RegistryKey.OpenBaseKey(Hive(parent.Hive), RegistryView.Default);
        using var key = parent.SubKey.Length == 0 ? null : baseKey.OpenSubKey(parent.SubKey, writable: false);
        if (parent.SubKey.Length > 0 && key is null) return [];
        RegistryKey effective = key ?? baseKey;
        var result = new List<string>(Math.Min(limit, 32));
        // GetSubKeyNames itself is a single blocking Win32 call; the async adapter only keeps it off the UI thread.
        foreach (string name in effective.GetSubKeyNames())
        {
            if (partial.Length > 0 && name.IndexOf(partial, StringComparison.OrdinalIgnoreCase) < 0) continue;
            result.Add(name);
            if (result.Count >= limit) break;
        }
        return result;
    }

    public Task<IReadOnlyList<string>> FindChildKeysAsync(RegistryKeyPath parent, string partial, int limit, CancellationToken token) =>
        Task.Run(() => FindChildKeys(parent, partial, limit), token);

    public Task OpenInRegeditAsync(string canonicalPath)
    {
        // Defense in depth at the write boundary: never write or launch for anything except an exact
        // canonical path, even if a caller bypassed the source's own parse.
        if (!RegistryKeyPath.TryParseCanonical(canonicalPath, out var path, out _) || path is null)
            throw new ArgumentException("The registry path is not canonical.", nameof(canonicalPath));
        // Explicit Open only: remember the key so Regedit lands on it. No values are edited or deleted.
        using (var key = Registry.CurrentUser.CreateSubKey(RegeditKey, writable: true))
            key?.SetValue("LastKey", path.RegeditLastKey, RegistryValueKind.String);
        using var process = Process.Start(new ProcessStartInfo("regedit.exe") { UseShellExecute = true });
        return Task.CompletedTask;
    }

    private static RegistryHive Hive(RegistryHiveKind kind) => kind switch
    {
        RegistryHiveKind.CurrentUser => RegistryHive.CurrentUser,
        RegistryHiveKind.LocalMachine => RegistryHive.LocalMachine,
        RegistryHiveKind.ClassesRoot => RegistryHive.ClassesRoot,
        RegistryHiveKind.Users => RegistryHive.Users,
        _ => RegistryHive.CurrentConfig
    };
}
