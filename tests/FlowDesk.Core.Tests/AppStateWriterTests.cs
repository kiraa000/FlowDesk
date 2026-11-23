using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class AppStateWriterTests : IDisposable
{
    private readonly string folder = Path.Combine(@"D:\Workspace\_tmp\ds-fix-platform", "state-writer-" + Guid.NewGuid().ToString("N"));
    public AppStateWriterTests() => Directory.CreateDirectory(folder);
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    private sealed class RefusingSettings : ISaveGuard
    {
        public bool CanSave => false;
        public void EnsureCanSave() => throw new IOException("The unreadable settings file is preserved.");
    }

    [Fact]
    public async Task WorkspaceDataSavesEvenWhenSettingsCannotBeSaved()
    {
        var store = new JsonStore(folder);
        string settingsPath = Path.Combine(folder, "app-settings.json");
        var data = new FlowDeskData { Workspaces = [new() { Name = "Work" }] };

        var result = await AppStateWriter.SaveAsync(store, data, settingsPath, "{\"Theme\":\"Dark\"}", new RefusingSettings());

        Assert.True(result.DataSaved);
        Assert.False(result.SettingsSaved);
        Assert.Contains("app-settings.json", result.SettingsError);
        Assert.Equal("Work", Assert.Single(store.Load(out _).Workspaces).Name);
        Assert.False(File.Exists(settingsPath));
    }

    [Fact]
    public async Task SettingsWriteFailureDoesNotUndoTheWorkspaceSave()
    {
        var store = new JsonStore(folder);
        // A directory at the settings path cannot be replaced by the atomic settings write.
        Directory.CreateDirectory(Path.Combine(folder, "app-settings.json"));
        var data = new FlowDeskData { TourCompleted = true };

        var result = await AppStateWriter.SaveAsync(store, data, Path.Combine(folder, "app-settings.json"), "{}", null);

        Assert.True(result.DataSaved);
        Assert.False(result.SettingsSaved);
        Assert.NotNull(result.SettingsError);
        Assert.True(store.Load(out _).TourCompleted);
        Assert.False(File.Exists(Path.Combine(folder, "app-settings.json.tmp")));
    }

    [Fact]
    public async Task HealthyDataAndSettingsBothSave()
    {
        var store = new JsonStore(folder);
        string settingsPath = Path.Combine(folder, "app-settings.json");

        var result = await AppStateWriter.SaveAsync(store, new FlowDeskData { TourCompleted = true }, settingsPath, "{\"Theme\":\"Dark\"}", null);

        Assert.True(result.DataSaved);
        Assert.True(result.SettingsSaved);
        Assert.Null(result.SettingsError);
        Assert.Equal("{\"Theme\":\"Dark\"}", await File.ReadAllTextAsync(settingsPath));
        Assert.True(store.Load(out _).TourCompleted);
    }
}
