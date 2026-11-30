using System.Security.Cryptography;
using System.Text;

namespace FlowDesk.Core.Icons;

public sealed record AppIconRequest(string? Path = null, string? ExeName = null, string? Aumid = null);
public sealed record AppIconIdentity(string Location, string Version);

/// <summary>Platform operations are supplied by the app, and run on its Shell worker, never the UI thread.</summary>
public interface IAppIconCatalog
{
    AppIconIdentity? File(string path);
    IEnumerable<AppIconIdentity> Shortcuts(string exeName);
    IEnumerable<AppIconIdentity> AppPaths(string exeName);
    AppIconIdentity? Packaged(string aumid);
}

public sealed class AppIconResolver(IAppIconCatalog catalog)
{
    /// <summary>
    /// UNC (\\host, //host, \\?\UNC\) and device (\\.\, \\?\) paths. Probing one for an icon can make Windows
    /// contact a remote host (sending the user's credentials over SMB) or hang on a sleeping share, so icon
    /// lookups never touch them; such rows show their glyph.
    /// </summary>
    public static bool IsRemoteOrDevicePath(string? path)
    {
        string p = (path ?? "").Trim();
        return p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal) ||
               p.StartsWith(@"\/", StringComparison.Ordinal) || p.StartsWith(@"/\", StringComparison.Ordinal);
    }

    public IEnumerable<AppIconIdentity> Candidates(AppIconRequest request)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = request.Path?.Trim();
        if (!string.IsNullOrEmpty(path) && System.IO.Path.IsPathFullyQualified(path) && !IsRemoteOrDevicePath(path))
        {
            var file = catalog.File(path);
            if (file is not null && seen.Add(file.Location)) yield return file;
        }
        var name = request.ExeName;
        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path) &&
            !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) name = System.IO.Path.GetFileName(path);
        if (!string.IsNullOrWhiteSpace(name))
        {
            name = System.IO.Path.GetFileName(name.Trim());
            foreach (var match in catalog.Shortcuts(name).Concat(catalog.AppPaths(name)))
                if (seen.Add(match.Location)) yield return match;
        }
        var aumid = request.Aumid;
        const string prefix = "shell:AppsFolder\\";
        if (string.IsNullOrWhiteSpace(aumid) && path?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
            aumid = path[prefix.Length..];
        if (!string.IsNullOrWhiteSpace(aumid))
        {
            var packaged = catalog.Packaged(aumid.Trim());
            if (packaged is not null && seen.Add(packaged.Location)) yield return packaged;
        }
    }
}

/// <summary>Encoded icons only (no dispatcher-bound images). Resolved identity + target stamp is the cache key.</summary>
public sealed class AppIconCache(string? directory, int capacity = 256, Func<byte[], bool>? validate = null)
{
    private readonly Dictionary<string, byte[]> memory = new(StringComparer.Ordinal);
    private readonly object gate = new();

    public byte[]? Get(AppIconIdentity identity, Func<byte[]?> extract)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            identity.Location.ToUpperInvariant() + "\n" + identity.Version + "\n48-v1")));
        lock (gate)
        {
            if (memory.TryGetValue(key, out var hit)) return hit;
            string? file = directory is null ? null : System.IO.Path.Combine(directory, key + ".png");
            byte[]? bytes = null;
            try
            {
                if (file is not null && System.IO.File.Exists(file) && new FileInfo(file).Length <= 1024 * 1024)
                    bytes = System.IO.File.ReadAllBytes(file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // Reject truncated/corrupt entries rather than pinning a broken icon for this session.
            if (!IsPng(bytes) || (bytes is not null && validate is not null && !validate(bytes))) bytes = extract();
            if (!IsPng(bytes)) return null; // Do not negative-cache: installations can appear later.
            if (memory.Count >= Math.Max(1, capacity)) memory.Clear();
            memory[key] = bytes!;
            if (file is not null)
            {
                try
                {
                    Directory.CreateDirectory(directory!);
                    var temporary = file + ".tmp";
                    System.IO.File.WriteAllBytes(temporary, bytes!);
                    System.IO.File.Move(temporary, file, true);
                    foreach (var old in new DirectoryInfo(directory!).EnumerateFiles("*.png")
                        .OrderByDescending(f => f.LastWriteTimeUtc).Skip(Math.Max(1, capacity))) old.Delete();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return bytes;
        }
    }

    private static bool IsPng(byte[]? bytes) => bytes is { Length: > 8 } &&
        bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
}

/// <summary>A stale async completion must not paint a recycled row, including A → B → A.</summary>
public sealed class IconRequestVersion
{
    private long version;
    public long Begin() => Interlocked.Increment(ref version);
    public bool IsCurrent(long request) => request == Interlocked.Read(ref version);
}
