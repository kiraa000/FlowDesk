using System.Text.Json;
using FlowDesk.Core.Focus;

namespace FlowDesk.Core.Storage;

/// <summary>
/// Focus history in %LOCALAPPDATA%\FlowDesk\focus-stats.json. Writes are atomic (temp file + replace, one
/// .bak); an unreadable file is set aside and the last good .bak is loaded.
/// </summary>
public sealed class FocusStatsStore(string? folder = null)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private RecoverableJsonFile? recovery;
    private bool currentFileIsDamaged;

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowDesk");
    public string FilePath => Path.Combine(Folder, "focus-stats.json");

    /// <summary>A damaged file is set aside and the last good .bak is loaded; the .bak is never overwritten by it.</summary>
    public FocusStatsData Load(out string? recoveredFrom)
    {
        recovery ??= new(FilePath);
        var data = recovery.Load(path => Parse(File.ReadAllText(path)), () => new FocusStatsData(), out recoveredFrom);
        currentFileIsDamaged = recoveredFrom is not null;
        return data;
    }

    private static FocusStatsData Parse(string json)
    {
        var data = JsonSerializer.Deserialize<FocusStatsData>(json, JsonStore.Options) ?? throw new InvalidDataException("Empty focus history");
        data.Days ??= [];
        data.Days.RemoveAll(d => d is null);
        return data;
    }

    public async Task SaveAsync(FocusStatsData data, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            recovery?.EnsureCanSave();
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                await JsonSerializer.SerializeAsync(fs, data, JsonStore.Options, ct).ConfigureAwait(false);
            // A damaged file is already set aside; replacing it must not push it into the good .bak.
            if (currentFileIsDamaged) File.Move(tmp, FilePath, overwrite: true);
            else if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
            currentFileIsDamaged = false;
        }
        finally { gate.Release(); }
    }
}
