using System.Globalization;

namespace FlowDesk.Core.Storage;

/// <summary>
/// Keeps the file as it was before the first change of each day, in a "backups" folder beside it. Autosave
/// rewrites the workspace file often, so the single .bak alone cannot undo a layout that went wrong earlier.
/// Best effort: a backup problem never blocks the save itself.
/// </summary>
public sealed class DailyBackups(TimeProvider time)
{
    public const int Keep = 7;

    public void KeepBeforeFirstChangeToday(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            string folder = Path.Combine(Path.GetDirectoryName(path)!, "backups");
            string name = Path.GetFileNameWithoutExtension(path), extension = Path.GetExtension(path);
            string today = time.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string target = Path.Combine(folder, $"{name}-{today}{extension}");
            if (File.Exists(target)) return;
            Directory.CreateDirectory(folder);
            // Copy under another name first, so an interrupted copy never looks like today's backup.
            File.Copy(path, target + ".tmp", overwrite: true);
            File.Move(target + ".tmp", target);
            foreach (string old in Directory.EnumerateFiles(folder, name + "-*" + extension)
                .Where(f => IsDated(Path.GetFileNameWithoutExtension(f), name))
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(Keep).ToList())
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the save matters more */ }
    }

    // Only files this class named are ever deleted.
    private static bool IsDated(string file, string name) => file.Length == name.Length + 11 &&
        DateTime.TryParseExact(file[(name.Length + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
