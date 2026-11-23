using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class NewerVersionStorageTests : IDisposable
{
    private readonly string folder = Path.Combine(@"D:\Workspace\_tmp\ds-fix-platform", "newer-" + Guid.NewGuid().ToString("N"));
    public NewerVersionStorageTests() => Directory.CreateDirectory(folder);
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    [Fact]
    public async Task NewerVersionFileLoadsReadOnlyIsNotSetAsideAndRaisesOneMessage()
    {
        var store = new JsonStore(folder);
        string newer = "{\"Version\":2,\"Workspaces\":[{\"Id\":\"w\",\"Name\":\"Newer\"}],\"TourCompleted\":false}";
        File.WriteAllText(store.FilePath, newer);
        File.WriteAllText(store.FilePath + ".bak", "{\"Version\":1,\"TourCompleted\":true}");

        var data = store.Load(out var recovered);

        Assert.Null(recovered);
        Assert.True(store.SavedByNewerVersion);
        Assert.False(store.CanSave);
        Assert.Equal("Newer", Assert.Single(data.Workspaces).Name);
        Assert.False(data.TourCompleted); // the newer file is used, never the older .bak
        Assert.Empty(Directory.GetFiles(folder, "*.corrupt-*"));
        var blocked = await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(new()));
        Assert.Equal(JsonStore.NewerVersionMessage, blocked.Message);
        Assert.Equal(newer, await File.ReadAllTextAsync(store.FilePath));
        Assert.False(File.Exists(store.FilePath + ".tmp"));
        Assert.Empty(Directory.GetFiles(folder, "*.corrupt-*"));
    }

    [Fact]
    public void OlderOrCurrentVersionStillSavesNormally()
    {
        var store = new JsonStore(folder);
        File.WriteAllText(store.FilePath, "{\"Version\":1}");
        store.Load(out var recovered);
        Assert.Null(recovered);
        Assert.False(store.SavedByNewerVersion);
        Assert.True(store.CanSave);
    }
}
