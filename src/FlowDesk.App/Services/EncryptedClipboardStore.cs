using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>CurrentUser DPAPI only. Serialized IO and epochs prevent queued saves resurrecting opted-out history.</summary>
internal sealed class EncryptedClipboardStore(string folder)
{
    private readonly object gate = new();
    private readonly string path = Path.Combine(folder, "clipboard-history.dpapi");
    private bool enabled;
    private bool purgePending;
    private long epoch;
    private long revision;
    private const int MaxFileBytes = 24 * 1024 * 1024;
    public Task<ClipboardEntry[]> ConfigureAsync(bool value)
    {
        long expected;
        lock (gate) { enabled = value; expected = ++epoch; revision++; if (!value) purgePending = true; }
        return Task.Run(() =>
        {
            lock (gate)
            {
                PurgeIfPending(); // opt-out cannot be skipped by a rapid opt-in with a newer epoch
                if (epoch != expected) return [];
                if (!enabled) return [];
                if (!File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) return [];
                byte[] plain = [];
                try
                {
                    plain = Transform(File.ReadAllBytes(path), protect: false);
                    if (plain.Length > MaxFileBytes) return [];
                    return JsonSerializer.Deserialize<ClipboardEntry[]>(plain, new JsonSerializerOptions { MaxDepth = 8 }) ?? [];
                }
                catch (Exception ex) when (ex is IOException or CryptographicException or JsonException) { return []; }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
        });
    }
    public Task SaveAsync(ClipboardEntry[] entries)
    {
        long expected, version;
        lock (gate) { if (!enabled) return Task.CompletedTask; expected = epoch; version = ++revision; }
        return Task.Run(() =>
        {
            byte[] plain = JsonSerializer.SerializeToUtf8Bytes(entries);
            try
            {
                if (plain.Length > MaxFileBytes) return;
                byte[] encrypted = Transform(plain, protect: true);
                lock (gate)
                {
                    if (!enabled || expected != epoch || version != revision) return;
                    PurgeIfPending();
                    // Same-directory atomic replacement, never a plaintext staging file.
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path + ".tmp", encrypted);
                    File.Move(path + ".tmp", path, overwrite: true);
                }
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        });
    }
    // Caller holds gate. Clear the tombstone only after both deletes succeed.
    private void PurgeIfPending()
    {
        if (!purgePending) return;
        File.Delete(path); File.Delete(path + ".tmp"); purgePending = false;
    }
    internal static byte[] Transform(byte[] input, bool protect, int maximumBytes = MaxFileBytes)
    {
        var source = new Blob { Length = input.Length, Data = Marshal.AllocHGlobal(input.Length) };
        Blob output = default;
        try
        {
            Marshal.Copy(input, 0, source.Data, input.Length);
            bool ok = protect ? CryptProtectData(ref source, null, 0, 0, 0, 1, out output) : CryptUnprotectData(ref source, 0, 0, 0, 0, 1, out output);
            if (!ok) throw new CryptographicException("Clipboard encryption is unavailable.");
            if (output.Length < 0 || output.Length > maximumBytes) throw new CryptographicException("Encrypted data is too large.");
            byte[] result = new byte[output.Length]; Marshal.Copy(output.Data, result, 0, output.Length); return result;
        }
        finally
        {
            // Clear both unmanaged plaintext copies before releasing ownership.
            for (int i = 0; i < source.Length; i++) Marshal.WriteByte(source.Data, i, 0);
            Marshal.FreeHGlobal(source.Data);
            if (output.Data != 0)
            {
                if (!protect) for (int i = 0; i < output.Length; i++) Marshal.WriteByte(output.Data, i, 0);
                LocalFree(output.Data);
            }
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Length; public nint Data; }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CryptProtectData(ref Blob input, string? description, nint entropy, nint reserved, nint prompt, uint flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] private static extern bool CryptUnprotectData(ref Blob input, nint description, nint entropy, nint reserved, nint prompt, uint flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
