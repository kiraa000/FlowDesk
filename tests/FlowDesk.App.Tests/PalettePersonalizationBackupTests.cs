using System.Text;
using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class PalettePersonalizationBackupTests
{
    private const string PaletteFile = "palette-personalization.json";
    private const string DataFile = "flowdesk.json";
    private const string SettingsFile = "app-settings.json";
    private static string NewRoot(string name)
    {
        string root = Path.Combine(@"D:\Workspace\_tmp\036a-backup-tests", name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task CreateIncludesPalettePersonalizationFileInBackup()
    {
        string root = NewRoot("create-palette");
        try
        {
            byte[] palette = Encoding.UTF8.GetBytes("{\"Version\":1,\"Pins\":[],\"Aliases\":[]}");
            await File.WriteAllBytesAsync(Path.Combine(root, DataFile), Encoding.UTF8.GetBytes("data"));
            await File.WriteAllBytesAsync(Path.Combine(root, SettingsFile), Encoding.UTF8.GetBytes("settings"));
            await File.WriteAllBytesAsync(Path.Combine(root, PaletteFile), palette);

            var backup = ImportBackup.Create(root, new DateTime(2026, 1, 1));

            Assert.Equal(new[] { SettingsFile, DataFile, PaletteFile },
                Directory.GetFiles(backup.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            Assert.Equal(palette, await File.ReadAllBytesAsync(Path.Combine(backup.Folder, PaletteFile)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RestoreUsesCapturedPaletteBytesNotTamperedBackupCopy()
    {
        string root = NewRoot("restore-captured");
        try
        {
            byte[] original = Encoding.UTF8.GetBytes("{\"Version\":1,\"Pins\":[{\"Id\":\"app:original\"}],\"Aliases\":[]}");
            await File.WriteAllBytesAsync(Path.Combine(root, PaletteFile), original);
            var backup = ImportBackup.Create(root, new DateTime(2026, 1, 1));

            await File.WriteAllBytesAsync(Path.Combine(root, PaletteFile), Encoding.UTF8.GetBytes("{\"Version\":1,\"Pins\":[],\"Aliases\":[]}"));
            await File.WriteAllBytesAsync(Path.Combine(backup.Folder, PaletteFile), Encoding.UTF8.GetBytes("tampered"));
            backup.Restore();

            Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(root, PaletteFile)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RestoreRemovesNewPaletteFileOnlyWhenOriginalWasMissing()
    {
        string root = NewRoot("restore-missing");
        try
        {
            byte[] data = Encoding.UTF8.GetBytes("original-data");
            await File.WriteAllBytesAsync(Path.Combine(root, DataFile), data);
            var backup = ImportBackup.Create(root, new DateTime(2026, 1, 1));
            Assert.False(File.Exists(Path.Combine(backup.Folder, PaletteFile)));

            await File.WriteAllBytesAsync(Path.Combine(root, DataFile), Encoding.UTF8.GetBytes("new-data"));
            await File.WriteAllBytesAsync(Path.Combine(root, PaletteFile), Encoding.UTF8.GetBytes("new-palette"));
            string usage = Path.Combine(root, "palette-usage.json");
            await File.WriteAllBytesAsync(usage, Encoding.UTF8.GetBytes("usage"));
            backup.Restore();

            Assert.False(File.Exists(Path.Combine(root, PaletteFile)));
            Assert.Equal(data, await File.ReadAllBytesAsync(Path.Combine(root, DataFile)));
            Assert.True(File.Exists(usage));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RestoreLeavesUnrelatedFilesAndForeignBackupFoldersAlone()
    {
        string root = NewRoot("unrelated");
        try
        {
            byte[] originalPalette = Encoding.UTF8.GetBytes("original");
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "keep");
            Directory.CreateDirectory(Path.Combine(root, "nested"));
            await File.WriteAllTextAsync(Path.Combine(root, "nested", "nested.json"), "keep");
            string foreign = Path.Combine(root, "backups", "other-folder");
            Directory.CreateDirectory(foreign);
            await File.WriteAllTextAsync(Path.Combine(foreign, "keep.txt"), "keep");
            await File.WriteAllBytesAsync(Path.Combine(root, PaletteFile), originalPalette);

            var backup = ImportBackup.Create(root, new DateTime(2026, 1, 1));
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "changed");
            backup.Restore();

            Assert.Equal(originalPalette, await File.ReadAllBytesAsync(Path.Combine(root, PaletteFile)));
            Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(root, "nested", "nested.json")));
            Assert.Equal("changed", await File.ReadAllTextAsync(Path.Combine(root, "notes.txt")));
            Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(foreign, "keep.txt")));
            Assert.True(Directory.Exists(backup.Folder));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task CreateIgnoresUsageAndUnknownSensitiveFiles()
    {
        string root = NewRoot("ignored");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, DataFile), Encoding.UTF8.GetBytes("data"));
            await File.WriteAllTextAsync(Path.Combine(root, "palette-usage.json"), "{\"app:a\":3}");
            await File.WriteAllTextAsync(Path.Combine(root, "secret.env"), "TOKEN=value");

            var backup = ImportBackup.Create(root, new DateTime(2026, 1, 1));

            Assert.Equal(new[] { DataFile },
                Directory.GetFiles(backup.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            Assert.True(File.Exists(Path.Combine(root, "palette-usage.json")));
            Assert.True(File.Exists(Path.Combine(root, "secret.env")));
        }
        finally { Directory.Delete(root, true); }
    }
}
