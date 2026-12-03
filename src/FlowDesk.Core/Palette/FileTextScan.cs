using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Text;
using System.Xml;
using UglyToad.PdfPig;

namespace FlowDesk.Core.Palette;

public sealed record FileTextScanLimits(int MaxCandidates, int MaxFilesRead, long MaxPlainBytes, long MaxPackageBytes,
    int MaxChars, TimeSpan Budget, int MaxResults)
{
    public static FileTextScanLimits Default { get; } = new(20_000, 5_000, 4L * 1024 * 1024, 50L * 1024 * 1024, 4_000_000, TimeSpan.FromSeconds(20), 80);
}

/// <param name="Paths">Matching files, newest first.</param>
/// <param name="Candidates">Files that passed the name, type and date filter.</param>
/// <param name="FilesRead">Files whose text was read.</param>
/// <param name="StoppedEarly">True when the time, file or candidate limit stopped the scan before every candidate was checked.</param>
public sealed record FileTextScanResult(IReadOnlyList<string> Paths, int Candidates, int FilesRead, bool StoppedEarly);

/// <summary>
/// Search without an index: only while an AI find runs, read the text of a bounded set of local files.
/// Read-only (no cache, index or temp file), skips hidden/system/reparse-point and cloud-only files so nothing is downloaded.
/// </summary>
public static class FileTextScan
{
    // Writing and office files only: data files (json, xml, logs, html) flood the scan in code and tool folders.
    public static readonly string[] PlainExtensions = ["txt", "md", "markdown", "csv", "rtf"];
    public static readonly string[] PackageExtensions = ["docx", "odt", "pptx", "xlsx"];
    public static readonly string[] PdfExtensions = ["pdf"];
    public const int MaxPdfPages = 300;
    // "onedrive" is only a default root (cloud-only files are skipped); a filter cannot name it.
    public static readonly string[] DefaultFolders = ["documents", "desktop", "downloads", "onedrive"];
    private const FileAttributes Offline = (FileAttributes)0x1000, RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;
    private const FileAttributes Skip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | Offline | RecallOnOpen | RecallOnDataAccess;
    // Build output, packages and SDK trees hold thousands of files and no writing.
    private static readonly string[] SkipFolders = ["node_modules", "$RECYCLE.BIN", "bin", "obj", "lib", "include", "packages", "site-packages",
        "__pycache__", "venv", "env", "dist", "build", "target", "vendor", "Debug", "Release"];
    private static bool RecurseInto(ReadOnlySpan<char> name)
    {
        if (name.Length == 0 || name[0] == '.') return false;
        foreach (var skip in SkipFolders) if (name.Equals(skip, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>The readable extensions this filter allows; empty when none of its types can be read.</summary>
    public static IReadOnlyList<string> ReadableExtensions(AiFileFilter filter)
    {
        var allowed = AiFileFinder.EffectiveExtensions(filter);
        var readable = PlainExtensions.Concat(PackageExtensions).Concat(PdfExtensions);
        return allowed.Count == 0 ? readable.ToArray() : allowed.Where(e => readable.Contains(e)).ToArray();
    }
    public static bool CanScan(AiFileFilter filter) => filter.ContentTerms.Count > 0 && ReadableExtensions(filter).Count > 0;

    /// <summary>The folders a scan walks: the filter's folders, else Documents, Desktop, Downloads and OneDrive (never the whole profile).</summary>
    public static IReadOnlyList<string> Roots(AiFileFilter filter, IReadOnlyDictionary<string, string> folders)
    {
        var names = filter.Folders.Count > 0 ? filter.Folders : DefaultFolders;
        var roots = new List<string>();
        foreach (var name in names)
            if (folders.TryGetValue(name, out var path) && Path.IsPathFullyQualified(path) && Directory.Exists(path))
            {
                string full = Path.GetFullPath(path).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (!roots.Any(r => full.StartsWith(r, StringComparison.OrdinalIgnoreCase))) { roots.RemoveAll(r => r.StartsWith(full, StringComparison.OrdinalIgnoreCase)); roots.Add(full); }
            }
        return roots;
    }

    public static FileTextScanResult Scan(AiFileFilter filter, IReadOnlyList<string> roots, FileTextScanLimits limits, CancellationToken token)
    {
        if (!AiFileFinder.IsValid(filter) || !CanScan(filter)) throw new ArgumentException("This filter cannot be scanned.", nameof(filter));
        var clock = Stopwatch.StartNew();
        var extensions = ReadableExtensions(filter).Select(e => "." + e).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DateTime? after = filter.ModifiedAfter?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        DateTime? before = filter.ModifiedBefore?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        var candidates = new List<(string Path, DateTime Modified)>();
        bool stopped = false;
        foreach (var root in roots)
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = Skip, MaxRecursionDepth = 16, ReturnSpecialDirectories = false };
            var files = new FileSystemEnumerable<(string, DateTime)>(root, (ref FileSystemEntry e) => (e.ToFullPath(), e.LastWriteTimeUtc.LocalDateTime), options)
            {
                // A folder with .git is a code project: skip it (one existence check per folder, not per file).
                ShouldRecursePredicate = (ref FileSystemEntry e) => RecurseInto(e.FileName) && !Directory.Exists(Path.Join(e.ToFullPath(), ".git")),
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                {
                    if (e.IsDirectory || (e.Attributes & Skip) != 0) return false;
                    var name = e.FileName;
                    if (!extensions.Contains(Path.GetExtension(name).ToString())) return false;
                    foreach (var term in filter.NameTerms) if (name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) return false;
                    var modified = e.LastWriteTimeUtc.LocalDateTime;
                    return !(after is { } a && modified < a) && !(before is { } b && modified >= b);
                }
            };
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (candidates.Count >= limits.MaxCandidates || clock.Elapsed > limits.Budget) { stopped = true; break; }
                candidates.Add(file);
            }
            if (stopped) break;
        }
        candidates.Sort((x, y) => y.Modified.CompareTo(x.Modified));

        var matches = new List<string>();
        int read = 0, index = 0;
        const int Batch = 32;
        while (index < candidates.Count && matches.Count < limits.MaxResults)
        {
            token.ThrowIfCancellationRequested();
            if (read >= limits.MaxFilesRead || clock.Elapsed > limits.Budget) { stopped = true; break; }
            var batch = candidates.Skip(index).Take(Math.Min(Batch, limits.MaxFilesRead - read)).ToArray();
            var hits = new (bool Read, bool Match)[batch.Length];
            Parallel.For(0, batch.Length, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
                i => hits[i] = Check(batch[i].Path, filter.ContentTerms, limits, token));
            for (int i = 0; i < batch.Length && matches.Count < limits.MaxResults; i++, index++)
            {
                if (hits[i].Read) read++;
                if (hits[i].Match) matches.Add(batch[i].Path);
            }
        }
        if (index < candidates.Count) stopped = true;
        return new(matches, candidates.Count, read, stopped);
    }

    private static (bool Read, bool Match) Check(string path, IReadOnlyList<string> terms, FileTextScanLimits limits, CancellationToken token)
    {
        string name = Path.GetFileName(path);
        var missing = terms.Where(t => !Contains(name, t)).ToArray();
        if (missing.Length == 0) return (false, true);
        try
        {
            string? text = ReadText(path, limits, token);
            return (text is not null, text is not null && missing.All(t => Contains(text, t)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Locked, damaged, encrypted or unreadable files simply do not match; parsers of untrusted files throw many types.
            return (false, false);
        }
    }

    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    public static bool Contains(string text, string term) => Compare.IndexOf(text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    /// <summary>The searchable text of one file, or null when it is too large or not a readable type.</summary>
    public static string? ReadText(string path, FileTextScanLimits limits, CancellationToken token)
    {
        string extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        if (PlainExtensions.Contains(extension))
        {
            if (stream.Length > limits.MaxPlainBytes) return null;
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[Math.Min(limits.MaxChars, (int)Math.Max(1, stream.Length))];
            int total = 0, n;
            while (total < buffer.Length && (n = reader.Read(buffer, total, buffer.Length - total)) > 0) total += n;
            return new string(buffer, 0, total);
        }
        if (PdfExtensions.Contains(extension)) return stream.Length > limits.MaxPackageBytes ? null : ReadPdf(stream, limits.MaxChars, token);
        if (!PackageExtensions.Contains(extension) || stream.Length > limits.MaxPackageBytes) return null;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = extension switch
        {
            "docx" => zip.Entries.Where(e => e.FullName == "word/document.xml"),
            "odt" => zip.Entries.Where(e => e.FullName == "content.xml"),
            "pptx" => zip.Entries.Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)),
            _ => zip.Entries.Where(e => e.FullName == "xl/sharedStrings.xml")
        };
        var text = new StringBuilder();
        foreach (var entry in entries.Take(500))
        {
            token.ThrowIfCancellationRequested();
            if (entry.Length > limits.MaxPackageBytes) continue;
            using var part = entry.Open();
            AppendXmlText(part, text, limits.MaxChars, token);
            if (text.Length >= limits.MaxChars) break;
        }
        return text.ToString();
    }

    private static string ReadPdf(Stream stream, int maxChars, CancellationToken token)
    {
        // Text layer only (no OCR): words are joined with spaces so glyph runs never merge across words.
        using var pdf = PdfDocument.Open(stream, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        var text = new StringBuilder();
        foreach (var page in pdf.GetPages().Take(MaxPdfPages))
        {
            token.ThrowIfCancellationRequested();
            foreach (var word in page.GetWords()) { text.Append(word.Text).Append(' '); if (text.Length >= maxChars) return text.ToString(); }
            text.Append(' ');
        }
        return text.ToString();
    }

    private static void AppendXmlText(Stream part, StringBuilder text, int maxChars, CancellationToken token)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true, MaxCharactersInDocument = 64L * 1024 * 1024 };
        using var reader = XmlReader.Create(part, settings);
        while (reader.Read() && text.Length < maxChars)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace) text.Append(reader.Value);
            // Paragraph, line and cell ends become spaces, so words in neighbouring paragraphs never merge.
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName is "p" or "br" or "tab" or "si" or "h") text.Append(' ');
            else if (reader.NodeType == XmlNodeType.Element && reader.IsEmptyElement && reader.LocalName is "br" or "tab" or "s") text.Append(' ');
            if ((text.Length & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
        }
        text.Append(' ');
    }
}
