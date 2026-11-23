using System.Text.Json;

namespace FlowDesk.Core.Storage;

/// <summary>Guards a file that must not be overwritten (unreadable or written by a newer version).</summary>
public interface ISaveGuard
{
    bool CanSave { get; }
    void EnsureCanSave();
}

/// <summary>A data file written by a newer FlowDesk: load it read-only instead of treating it as corrupt.</summary>
public sealed class NewerDataVersionException(object data) : IOException
{
    public object DataObject { get; } = data;
}

/// <summary>Preserves unreadable originals before permitting another write to their path.</summary>
public sealed class RecoverableJsonFile(string path) : ISaveGuard
{
    public bool CanSave { get; private set; } = true;
    /// <summary>True when the loaded file was written by a newer version and must never be overwritten.</summary>
    public bool LoadedNewerVersion { get; private set; }
    public T Load<T>(Func<string, T> read, Func<T> defaults, out string? recoveredFrom)
    {
        recoveredFrom = null;
        LoadedNewerVersion = false;
        try { return read(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return defaults(); }
        catch (NewerDataVersionException newer)
        {
            // Never copy the file aside or fall back to an older .bak: the user's newer data is not damaged.
            LoadedNewerVersion = true;
            CanSave = false;
            return newer.DataObject is T value ? value : defaults();
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            // Do not overwrite a previous recovery copy, even on repeated starts in the same second.
            string aside = path + $".corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
            try { File.Copy(path, aside, overwrite: false); recoveredFrom = aside; }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            { CanSave = false; recoveredFrom = path; }
            try { return read(path + ".bak"); }
            catch (Exception backupError) when (IsLoadFailure(backupError)) { return defaults(); }
        }
    }

    public void EnsureCanSave()
    {
        if (!CanSave) throw new IOException(LoadedNewerVersion
            ? JsonStore.NewerVersionMessage
            : "The unreadable original could not be backed up. Saving is disabled to preserve it.");
    }
    private static bool IsLoadFailure(Exception ex) => ex is JsonException or IOException or InvalidDataException or UnauthorizedAccessException;
}
