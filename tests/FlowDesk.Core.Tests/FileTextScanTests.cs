using System.IO.Compression;
using System.Text;
using FlowDesk.Core.Palette;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace FlowDesk.Core.Tests;

public sealed class FileTextScanTests : IDisposable
{
    private readonly string root = Path.Combine(TestPaths.Root, "text-scan-" + Guid.NewGuid().ToString("N"));
    private static AiFileFilter Filter(params string[] content) => new([], [], null, null, [], "any", content);
    public FileTextScanTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, recursive: true); } catch (IOException) { } }

    private string Write(string name, string text, DateTime? modified = null)
    {
        string path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Encoding.UTF8);
        File.SetLastWriteTime(path, modified ?? DateTime.Now);
        return path;
    }
    private string Docx(string name, string bodyXml, DateTime? modified = null)
    {
        string path = Path.Combine(root, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), Encoding.UTF8);
            writer.Write("<?xml version=\"1.0\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + bodyXml + "</w:body></w:document>");
        }
        File.SetLastWriteTime(path, modified ?? DateTime.Now);
        return path;
    }
    private FileTextScanResult Scan(AiFileFilter filter, FileTextScanLimits? limits = null) =>
        FileTextScan.Scan(filter, [root + Path.DirectorySeparatorChar], limits ?? FileTextScanLimits.Default, default);

    [Fact]
    public void FindsTextAndWordFilesNewestFirstIgnoringCaseAndAccents()
    {
        string old = Write("trip.txt", "We drove from Fès to MARRAKECH.", DateTime.Now.AddDays(-3));
        string essay = Docx("essay.docx", "<w:p><w:r><w:t>Notes on Mor</w:t></w:r><w:r><w:t>occo and Marrakech</w:t></w:r></w:p>");
        Write("other.txt", "Nothing about it here.");
        var result = Scan(Filter("marrakech"));
        Assert.Equal([essay, old], result.Paths);
        Assert.False(result.StoppedEarly);
        Assert.Single(Scan(Filter("Morocco")).Paths);
        Assert.Equal([old], Scan(Filter("fes")).Paths);
    }
    [Fact]
    public void EveryTermMustMatchInNameOrTextAndNameMatchesNeedNoRead()
    {
        string named = Write("morocco-plan.md", "budget and dates");
        Write("plan.md", "budget only");
        var result = Scan(Filter("Morocco", "budget"));
        Assert.Equal([named], result.Paths);
        Assert.Equal(2, result.FilesRead); // both read: plan.md for both terms, morocco-plan.md only for "budget"
        var nameOnly = Scan(Filter("morocco"));
        Assert.Equal([named], nameOnly.Paths);
        Assert.Equal(1, nameOnly.FilesRead); // only plan.md is read; the name match needs no read
    }
    private string Pdf(string name, params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var line in pages) builder.AddPage(PageSize.A4).AddText(line, 12, new PdfPoint(40, 700), font);
        string path = Path.Combine(root, name);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }
    [Fact]
    public void FindsWordsInPdfTextOnAnyPage()
    {
        string pdf = Pdf("geo-assignment.pdf", "Chapter one: climate", "Trade routes through Morocco and Moroccans abroad");
        Pdf("other.pdf", "Nothing relevant here");
        Assert.Equal([pdf], Scan(Filter("Morocco")).Paths);
        Assert.Equal([pdf], Scan(Filter("morocco") with { Kind = "document" }).Paths);
        Assert.Contains("Moroccans", FileTextScan.ReadText(pdf, FileTextScanLimits.Default, default));
        Assert.Empty(Scan(Filter("Morocco"), FileTextScanLimits.Default with { MaxPackageBytes = 100 }).Paths);
    }
    [Fact]
    public void ParagraphsDoNotMergeIntoOneWord()
    {
        Docx("split.docx", "<w:p><w:r><w:t>Moro</w:t></w:r></w:p><w:p><w:r><w:t>cco</w:t></w:r></w:p>");
        Assert.Empty(Scan(Filter("Morocco")).Paths);
    }
    [Fact]
    public void HiddenFilesDotFoldersOtherTypesAndDatesAreSkipped()
    {
        string hidden = Write("hidden.txt", "Morocco");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Write(Path.Combine(".git", "notes.txt"), "Morocco");
        Write(Path.Combine("node_modules", "readme.md"), "Morocco");
        Write("photo.png", "Morocco");
        Write("report.pdf", "Morocco"); // not a real PDF: unreadable, so no hit
        string recent = Write("recent.txt", "Morocco", new DateTime(2026, 11, 30, 12, 0, 0));
        Write("older.txt", "Morocco", new DateTime(2026, 11, 1, 12, 0, 0));
        Assert.Equal(2, Scan(Filter("Morocco")).Paths.Count);
        var dated = Filter("Morocco") with { ModifiedAfter = new(2026, 11, 24), ModifiedBefore = new(2026, 12, 1) };
        Assert.Equal([recent], Scan(dated).Paths);
        Assert.Equal([recent], Scan(Filter("Morocco") with { NameTerms = ["rec"] }).Paths);
        Assert.Empty(Scan(Filter("Morocco") with { Extensions = ["docx"], Kind = "document" }).Paths);
    }
    [Fact]
    public void LimitsStopTheScanAndSayWhy()
    {
        for (int i = 0; i < 5; i++) Write($"note{i}.txt", "Morocco", DateTime.Now.AddMinutes(-i));
        var limited = Scan(Filter("Morocco"), FileTextScanLimits.Default with { MaxFilesRead = 2 });
        Assert.Equal(2, limited.Paths.Count);
        Assert.True(limited.StoppedEarly);
        var results = Scan(Filter("Morocco"), FileTextScanLimits.Default with { MaxResults = 3 });
        Assert.Equal(3, results.Paths.Count);
        Assert.True(results.StoppedEarly);
        Write("huge.txt", "Morocco " + new string('x', 5000));
        Assert.DoesNotContain(Path.Combine(root, "huge.txt"), Scan(Filter("Morocco"), FileTextScanLimits.Default with { MaxPlainBytes = 1000 }).Paths);
    }
    [Fact]
    public void DamagedAndHostilePackagesDoNotThrow()
    {
        Write("broken.docx", "this is not a zip file Morocco");
        Docx("dtd.docx", "<w:p><w:r><w:t>safe</w:t></w:r></w:p>");
        string dtd = Path.Combine(root, "entity.docx");
        using (var zip = ZipFile.Open(dtd, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
            writer.Write("<?xml version=\"1.0\"?><!DOCTYPE d [<!ENTITY x \"Morocco\">]><d>&x;</d>");
        }
        var result = Scan(Filter("Morocco"));
        Assert.Empty(result.Paths); // a damaged zip and a DTD entity are skipped, never a crash or a hit
    }
    [Fact]
    public void RootsUseChosenOrDefaultFoldersAndDropNestedOrMissingOnes()
    {
        string docs = Directory.CreateDirectory(Path.Combine(root, "Documents")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(docs, "Desktop")).FullName;
        string cloud = Directory.CreateDirectory(Path.Combine(root, "OneDrive")).FullName;
        var folders = new Dictionary<string, string> { ["documents"] = docs, ["desktop"] = nested, ["downloads"] = Path.Combine(root, "missing"), ["pictures"] = "relative", ["onedrive"] = cloud };
        Assert.Equal([docs + Path.DirectorySeparatorChar, cloud + Path.DirectorySeparatorChar], FileTextScan.Roots(Filter("x"), folders));
        Assert.False(AiFileFinder.IsValid(Filter("x") with { Folders = ["onedrive"] }));
        Assert.Empty(FileTextScan.Roots(Filter("x") with { Folders = ["pictures"] }, folders));
    }
    [Fact]
    public void OnlyReadableTypesCanBeScanned()
    {
        Assert.True(FileTextScan.CanScan(Filter("x")));
        Assert.False(FileTextScan.CanScan(Filter()));
        Assert.False(FileTextScan.CanScan(Filter("x") with { Kind = "image" }));
        Assert.Equal(new[] { "docx" }, new[] { "doc", "docx" }.Intersect(FileTextScan.ReadableExtensions(Filter("x") with { Kind = "document" })));
        Assert.Throws<ArgumentException>(() => Scan(Filter("x") with { Kind = "video" }));
    }
    [Fact]
    public void CancellationStopsTheScan()
    {
        Write("a.txt", "Morocco");
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => FileTextScan.Scan(Filter("Morocco"), [root], FileTextScanLimits.Default, cancel.Token));
    }
}
