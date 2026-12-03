using System.Buffers.Binary;
using System.Text;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteFileSearchTests
{
    [Theory]
    [InlineData("f ")]
    [InlineData("F ")]
    public void FilesPrefixIsListedAndParsed(string text) => Assert.Equal(PaletteMode.Files, PalettePrefixes.Match(text + "notes")?.Mode);
    [Fact] public void EverythingQueryUsesDwordWindowHandleAndBoundedUnicodeLiteral()
    {
        var bytes = EverythingIpcWire.Query(0xABCDEF12, 77, "hello | file:", 9999);
        Assert.Equal(0xABCDEF12, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        Assert.Equal(77u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
        Assert.Equal(80u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16)));
        Assert.StartsWith("\"hello | file:\"" + FileSearchQuery.NotRecycled + "\0", Encoding.Unicode.GetString(bytes, 20, bytes.Length - 20));
        Assert.Equal("\"a b\" !\"\\$recycle.bin\\\"", FileSearchQuery.Everything("a\"b"));
    }
    [Fact] public void TypoQueriesCoverOneMistakeAndSkipSyntaxOrShortText()
    {
        string everything = FileSearchQuery.EverythingTypos("Dispaly")!;
        Assert.StartsWith("<*", everything);
        Assert.Contains("*display*", everything);              // swapped letters
        Assert.Contains("*disp?ly*", everything);              // wrong letter
        Assert.EndsWith(FileSearchQuery.NotRecycled, everything);
        Assert.Null(FileSearchQuery.EverythingTypos("abc"));   // too short to guess
        Assert.Null(FileSearchQuery.EverythingTypos("two words"));
        Assert.Null(FileSearchQuery.EverythingTypos("a|b*c\"d"));
        string sql = FileSearchQuery.WindowsSearchTypos("my_notes", @"D:\Users\Bob", 20)!;
        Assert.Contains("SELECT TOP 20", sql);
        Assert.Contains("LIKE '%my[_]no_es%'", sql);           // '_' literal escaped, '?' became the LIKE wildcard
        Assert.DoesNotContain("?", sql);
    }
    [Theory]
    [InlineData("dispaly", "display-settings.txt", true)]
    [InlineData("dsiplay", "Display notes.pdf", true)]
    [InlineData("reprot", "Quarterly report 2026.xlsx", true)]
    [InlineData("display", "display.txt", true)]
    [InlineData("dispaly", "dismal.txt", false)]
    [InlineData("abc", "abd.txt", false)]
    public void FileNamesMatchOneTypoAwayBelowExactHits(string query, string name, bool matches)
    {
        var result = CommandMatcher.TypoMatch(name, query);
        Assert.Equal(matches, result.Score > 0);
        if (matches && !name.Contains(query, StringComparison.OrdinalIgnoreCase))
            Assert.True(result.Score < CommandMatcher.Match("display.txt", "display", false).Score);
    }
    [Theory]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\$RABC123.txt", true)]
    [InlineData(@"d:/$RECYCLE.BIN/S-1/$Rx.docx", true)]
    [InlineData(@"C:\Users\Bob\Documents\Recycle.Bin notes.txt", false)]
    [InlineData(@"C:\Users\Bob\Documents\report.txt", false)]
    [InlineData("", false)]
    public void RecycleBinPathsAreRecognised(string path, bool recycled)
    {
        Assert.Equal(recycled, PaletteFile.IsRecycled(path));
        Assert.Equal(recycled, new PaletteFile(path, false).InRecycleBin);
    }
    [Fact] public void RecentFilesSkipTargetsInTheRecycleBin()
    {
        var items = RecentFileCommandSource.Resolve(["deleted", "kept"],
            link => link == "deleted" ? @"C:\$Recycle.Bin\S-1\$R1.txt" : @"C:\Users\Bob\kept.txt",
            _ => true, _ => Task.CompletedTask, _ => Task.CompletedTask, _ => { });
        Assert.Equal(["kept.txt"], items.Select(i => i.Title));
    }
    [Fact] public void WindowsSearchScopesProfileLimitsRowsAndEscapesSqlAndWildcardInput()
    {
        string sql = FileSearchQuery.WindowsSearch("Bob's 100%_ [notes]", @"D:\Users\Bob", 1000);
        Assert.Contains("SELECT TOP 80", sql); Assert.Contains("SCOPE = 'file:///D:/Users/Bob/'", sql);
        Assert.Contains("Bob''s 100[%][_] [[]notes]", sql);
    }
    [Fact] public void ReplyMapsFilesAndFoldersFromCheckedRelativeOffsets()
    {
        byte[] data = Reply();
        var file = Assert.Single(EverythingIpcWire.Results(data, 10));
        Assert.Equal(@"D:\Docs\note.txt", file.Path); Assert.False(file.IsFolder);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(28), 1);
        Assert.True(Assert.Single(EverythingIpcWire.Results(data, 1)).IsFolder);
    }
    [Fact] public void WindowsSearchUsesInvariantDirectoryAttributeNotLocalizedTypeNames()
    {
        Assert.True(PaletteFile.FromWindowsSearch(@"D:\Docs", 0x11).IsFolder);
        Assert.False(PaletteFile.FromWindowsSearch(@"D:\note.txt", 0x20).IsFolder);
    }
    [Fact] public void InvalidOffsetsCountsAndUnterminatedStringsAreRejected()
    {
        Assert.Throws<FormatException>(() => EverythingIpcWire.Results([], 10));
        var data = Reply(); BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(20), 1000);
        Assert.Throws<FormatException>(() => EverythingIpcWire.Results(data, 10));
        data = Reply(); BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(32), uint.MaxValue);
        Assert.Throws<FormatException>(() => EverythingIpcWire.Results(data, 10));
        data = Reply(); data[^1] = 1; data[^2] = 1;
        Assert.Throws<FormatException>(() => EverythingIpcWire.Results(data, 10));
    }
    [Theory]
    [InlineData("tool.EXE", true)] [InlineData("tool.cmd", true)] [InlineData("tool.bat", true)]
    [InlineData("notes.txt", false)] [InlineData("script.ps1", false)] [InlineData("fake.exe.txt", false)]
    public void ElevationIsRestrictedToExecutableExtensions(string path, bool expected) => Assert.Equal(expected, FileSearchQuery.CanElevate(path));
    [Fact] public void MiddleEllipsisPreservesBothEndsOfLongPaths()
    {
        string path = "D:\\" + new string('a', 100) + "\\Documents";
        string shortPath = FileSearchQuery.MiddleEllipsis(path);
        Assert.Equal(76, shortPath.Length); Assert.StartsWith("D:\\", shortPath); Assert.EndsWith("Documents", shortPath); Assert.Contains("…", shortPath);
    }
    private static byte[] Reply()
    {
        byte[] name = Encoding.Unicode.GetBytes("note.txt\0"), folder = Encoding.Unicode.GetBytes("D:\\Docs\0");
        byte[] data = new byte[40 + name.Length + folder.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(32), 40);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(36), (uint)(40 + name.Length));
        name.CopyTo(data, 40); folder.CopyTo(data, 40 + name.Length); return data;
    }
}
