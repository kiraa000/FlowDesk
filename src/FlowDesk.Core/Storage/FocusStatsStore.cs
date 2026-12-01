using System.Text.Json;
using FlowDesk.Core.Focus;

namespace FlowDesk.Core.Storage;

/// <summary>
/// Focus history in %LOCALAPPDATA%\FlowDesk\focus-stats.json. Writes are atomic (temp file + replace, one
/// .bak); an unreadable file is copied aside as .bak and the user starts with an empty history.
/// </summary>
public sealed class FocusStatsStore(string? folder = null)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public string Folder { get; } = folder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowDesk");
    public string FilePath => Path.Combine(Folder, "focus-stats.json");

    public FocusStatsData Load(out string? recoveredFrom)
    {
        recoveredFrom = null;
        if (!File.Exists(FilePath)) return new FocusStatsData();
        try
        {
            return Parse(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            string backup = FilePath + ".bak";
            try { File.Copy(FilePath, backup, overwrite: true); recoveredFrom = backup; }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            { recoveredFrom = FilePath; }
            return new FocusStatsData();
        }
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
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                await JsonSerializer.SerializeAsync(fs, data, JsonStore.Options, ct).ConfigureAwait(false);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
        }
        finally { gate.Release(); }
    }

    private static bool IsLoadFailure(Exception ex) =>
        ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException;
}
