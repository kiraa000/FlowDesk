namespace FlowDesk.Core.Palette;

public enum RegistryHiveKind { CurrentUser, LocalMachine, ClassesRoot, Users, CurrentConfig }

/// <summary>
/// A hive plus a non-recursive key path. Input accepts the short hive names Windows users type
/// (HKCU, HKLM, HKCR, HKU, HKCC) and their full names; <see cref="Canonical"/> always uses the
/// full name so a copied path is unambiguous.
/// </summary>
public sealed record RegistryKeyPath(RegistryHiveKind Hive, string SubKey, bool TrailingSeparator = false)
{
    public const int MaxLength = 512;
    private static readonly (string Token, RegistryHiveKind Hive, string Full)[] Hives =
    [
        ("HKCU", RegistryHiveKind.CurrentUser, "HKEY_CURRENT_USER"),
        ("HKLM", RegistryHiveKind.LocalMachine, "HKEY_LOCAL_MACHINE"),
        ("HKCR", RegistryHiveKind.ClassesRoot, "HKEY_CLASSES_ROOT"),
        ("HKU", RegistryHiveKind.Users, "HKEY_USERS"),
        ("HKCC", RegistryHiveKind.CurrentConfig, "HKEY_CURRENT_CONFIG")
    ];

    public string HiveName => Hives.First(h => h.Hive == Hive).Full;
    public string Abbreviation => Hives.First(h => h.Hive == Hive).Token;
    public string Canonical => SubKey.Length == 0 ? HiveName : HiveName + "\\" + SubKey;
    public string Display => SubKey.Length == 0 ? Abbreviation : Abbreviation + "\\" + SubKey;

    /// <summary>Regedit's LastKey value is written relative to the virtual Computer root.</summary>
    public string RegeditLastKey => "Computer\\" + Canonical;

    public RegistryKeyPath WithChild(string child) =>
        this with { SubKey = SubKey.Length == 0 ? child : SubKey + "\\" + child, TrailingSeparator = false };

    /// <summary>Splits the last segment into a prefix the backend enumerates children for.</summary>
    public static (RegistryKeyPath Parent, string Partial) Split(RegistryKeyPath path)
    {
        if (path.TrailingSeparator || path.SubKey.Length == 0) return (path with { TrailingSeparator = false }, "");
        int slash = path.SubKey.LastIndexOf('\\');
        return slash < 0
            ? (path with { SubKey = "", TrailingSeparator = false }, path.SubKey)
            : (path with { SubKey = path.SubKey[..slash], TrailingSeparator = false }, path.SubKey[(slash + 1)..]);
    }

    public static bool TryParse(string? text, out RegistryKeyPath? path, out string? error)
    {
        path = null; error = null;
        string value = (text ?? "").Trim();
        if (value.Length == 0) { error = "Enter a registry path, for example HKCU\\Software."; return false; }
        if (value.Length > MaxLength) { error = "The registry path is too long."; return false; }
        if (value[0] == '\\') { error = "Start with a hive name such as HKCU."; return false; }
        value = value.Replace('/', '\\');
        foreach (char c in value) if (char.IsControl(c)) { error = "The registry path contains invalid characters."; return false; }
        bool trailing = value.EndsWith('\\');
        value = value.TrimEnd('\\');
        int slash = value.IndexOf('\\');
        string token = slash < 0 ? value : value[..slash];
        string subKey = slash < 0 ? "" : value[(slash + 1)..];
        RegistryHiveKind? hive = null;
        foreach (var candidate in Hives)
            if (token.Equals(candidate.Token, StringComparison.OrdinalIgnoreCase) || token.Equals(candidate.Full, StringComparison.OrdinalIgnoreCase))
            { hive = candidate.Hive; break; }
        if (hive is null) { error = "Use HKCU, HKLM, HKCR, HKU or HKCC."; return false; }
        if (subKey.Length > 0)
        {
            if (subKey.IndexOfAny(['*', '?']) >= 0) { error = "Wildcards are not supported."; return false; }
            foreach (string segment in subKey.Split('\\'))
            {
                if (segment.Length == 0) { error = "The registry path has an empty key name."; return false; }
                if (segment is "." or "..") { error = "The registry path cannot contain relative segments."; return false; }
                if (segment.Length > 255) { error = "A registry key name is too long."; return false; }
                if (segment.Any(char.IsControl)) { error = "The registry path contains invalid characters."; return false; }
            }
        }
        path = new(hive.Value, subKey, trailing);
        return true;
    }

    /// <summary>Accepts only the exact <see cref="Canonical"/> form; used again at the write boundary.</summary>
    public static bool TryParseCanonical(string? text, out RegistryKeyPath? path, out string? error) =>
        TryParse(text, out path, out error) && path is not null &&
        string.Equals(path.Canonical, text, StringComparison.Ordinal);
}
