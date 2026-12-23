using System.Text.Json;
using System.Text.Json.Serialization;
using FlowDesk.Core.Focus;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Storage;

/// <summary>Everything FlowDesk persists, in one versioned file.</summary>
public sealed class FlowDeskData
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public List<Workspace> Workspaces { get; set; } = [];
    public FocusSettings Focus { get; set; } = new();
    /// <summary>Set once the user finished or skipped the onboarding tour.</summary>
    public bool TourCompleted { get; set; }
}

/// <summary>
/// JSON persistence in %LOCALAPPDATA%\FlowDesk\flowdesk.json. Writes are atomic (temp file + replace) and
/// keep one backup; a corrupt file is set aside instead of being overwritten, so data is never silently lost.
/// </summary>
public sealed class JsonStore(string? folder = null, TimeProvider? time = null)
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new FocusStrictnessJsonConverter(), new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly DailyBackups backups = new(time ?? TimeProvider.System);
    private RecoverableJsonFile? recovery;
    // Only a file this process read or wrote successfully may become a dated backup.
    private bool currentFileIsGood;

    /// <summary>
    /// The user's data folder. Debug builds can use another one (FLOWDESK_DATA_FOLDER, full path), so a
    /// development build runs beside the installed app without touching its data.
    /// </summary>
    public static string DefaultFolder
    {
        get
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("FLOWDESK_DATA_FOLDER") is { } other && Path.IsPathFullyQualified(other)) return other;
#endif
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowDesk");
        }
    }
    public string Folder { get; } = folder ?? DefaultFolder;
    public string FilePath => Path.Combine(Folder, "flowdesk.json");
    public bool CanSave => recovery?.CanSave ?? true;
    public const string NewerVersionMessage = "This data was saved by a newer FlowDesk version. Changes are not saved until you update.";
    /// <summary>The loaded file came from a newer version; it is kept untouched and saving is disabled.</summary>
    public bool SavedByNewerVersion => recovery?.LoadedNewerVersion ?? false;

    /// <summary>Loads the data; a missing file gives defaults. <paramref name="recoveredFrom"/> is set when the main file was unreadable.</summary>
    public FlowDeskData Load(out string? recoveredFrom)
    {
        recovery ??= new(FilePath);
        var data = recovery.Load(Read, () => new FlowDeskData(), out recoveredFrom);
        currentFileIsGood = recoveredFrom is null && !recovery.LoadedNewerVersion;
        return data;
    }

    private static FlowDeskData Read(string path)
    {
        using var fs = File.OpenRead(path);
        var data = JsonSerializer.Deserialize<FlowDeskData>(fs, Options) ?? throw new InvalidDataException("Empty file");
        data.Workspaces ??= [];
        data.Workspaces.RemoveAll(w => w is null);
        data.Focus ??= new();
        data.Focus.Blocked ??= []; data.Focus.Allowed ??= []; data.Focus.BlockedSites ??= [];
        data.Focus.Blocked.RemoveAll(r => r is null); data.Focus.Allowed.RemoveAll(r => r is null);
        data.Focus.BlockedSites = FocusSites.NormalizeAll(data.Focus.BlockedSites);
        foreach (var workspace in data.Workspaces)
        {
            workspace.Items ??= [];
            workspace.Items.RemoveAll(i => i is null);
            foreach (var item in workspace.Items)
            {
                item.Urls ??= [];
                // Old Squirrel rows stored Update.exe plus its wrapper; keep the same app with only its
                // own arguments so grouping/editing work. Unresolved wrappers are left untouched.
                if (item.App is { } app) item.App = SquirrelApp.Normalize(app);
            }
            WorkspaceLimits.Sanitize(workspace);
        }
        // A newer version is not corruption: hand the loaded data back so it can be shown read-only.
        if (data.Version > FlowDeskData.CurrentVersion) throw new NewerDataVersionException(data);
        return data;
    }

    public async Task SaveAsync(FlowDeskData data, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            recovery?.EnsureCanSave();
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                await JsonSerializer.SerializeAsync(fs, data, Options, ct).ConfigureAwait(false);
            if (currentFileIsGood) backups.KeepBeforeFirstChangeToday(FilePath);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
            currentFileIsGood = true;
        }
        finally { _lock.Release(); }
    }
}
