using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteFilePreviewTests
{
    private static bool File(string path) => path == @"C:\Files\report.txt";
    private static bool Folder(string path) => path == @"C:\Files";

    [Fact]
    public void ExistingLocalFileCanBePreviewed()
    {
        Assert.True(PaletteFilePreviewRules.CanPreview(CommandKind.File, @"C:\Files\report.txt", File, Folder));
        Assert.Equal("Enter · Open   Ctrl+Y · Preview",
            PaletteFilePreviewRules.FooterHint(CommandKind.File, @"C:\Files\report.txt", "Enter · Open   Ctrl+Enter · Show in Explorer", File, Folder));
    }

    [Theory]
    [InlineData(CommandKind.File, @"C:\Files")]                       // folder row
    [InlineData(CommandKind.File, @"C:\Files\missing.txt")]           // vanished file
    [InlineData(CommandKind.File, @"Files\report.txt")]               // relative path
    [InlineData(CommandKind.File, @"\\server\share\report.txt")]      // remote path
    [InlineData(CommandKind.App, @"C:\Files\report.txt")]             // non-file result
    public void FoldersMissingRemoteAndNonFilesDoNothing(CommandKind kind, string path)
    {
        bool isFolder = path == @"C:\Files";
        Func<string, bool> file = _ => false;
        Func<string, bool> directory = candidate => isFolder && candidate == path;
        Assert.False(PaletteFilePreviewRules.CanPreview(kind, path, file, directory));
        Assert.Equal("normal hint", PaletteFilePreviewRules.FooterHint(kind, path, "normal hint", file, directory));
    }

    [Fact]
    public void APathThatIsAlsoADirectoryIsNotPreviewed()
    {
        Assert.False(PaletteFilePreviewRules.CanPreview(CommandKind.File, @"C:\Files\report.txt", File, _ => true));
    }

    [Fact]
    public void CtrlYOpensOnKeyDownOnly()
    {
        Assert.True(PaletteFilePreviewRules.ShouldPreview(true, false, CommandKind.File, @"C:\Files\report.txt", File, Folder));
        Assert.False(PaletteFilePreviewRules.ShouldPreview(true, true, CommandKind.File, @"C:\Files\report.txt", File, Folder));
        Assert.False(PaletteFilePreviewRules.ShouldPreview(false, false, CommandKind.File, @"C:\Files\report.txt", File, Folder));
    }
}
