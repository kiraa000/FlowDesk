using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiFileFinderTests
{
    private const string Empty = "{\"name_terms\":[],\"extensions\":[],\"modified_after\":null,\"modified_before\":null,\"folders\":[],\"kind\":\"any\",\"content_terms\":[]}";
    private static string Profile => Path.Combine(TestPaths.Root, "ai-find-profile");
    private static IReadOnlyDictionary<string, string> Folders => new Dictionary<string, string> { ["documents"] = Path.Combine(Profile, "Documents"), ["downloads"] = Path.Combine(Profile, "Downloads") };
    private static AiFileFilter Filter => new(["physics"], ["pdf"], new(2026, 11, 24), new(2026, 12, 1), ["documents"], "document", []);
    [Fact]
    public void GoodFilterAndEmptyFilterParse()
    {
        Assert.True(AiFileFinder.TryParse(Empty, out var empty));
        Assert.NotNull(empty);
        Assert.True(AiFileFinder.TryParse("{\"name_terms\":[\"physics\"],\"extensions\":[\"pdf\"],\"modified_after\":\"2026-11-24\",\"modified_before\":\"2026-12-01\",\"folders\":[\"documents\"],\"kind\":\"document\",\"content_terms\":[]}", out var result));
        Assert.Equal(Filter.NameTerms, result!.NameTerms);
        Assert.Equal(Filter.ModifiedAfter, result.ModifiedAfter);
        Assert.Contains("PDF files, name has physics", AiFileFinder.Describe(result));
    }
    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("```json\n{}\n```")]
    [InlineData("{\"name_terms\":[],\"extensions\":[],\"modified_after\":null,\"modified_before\":null,\"folders\":[],\"kind\":\"any\",\"content_terms\":[],\"kind\":\"code\"}")]
    [InlineData("{\"name_terms\":[],\"extensions\":[],\"modified_after\":null,\"modified_before\":null,\"folders\":[],\"kind\":\"any\",\"content_terms\":[],\"path\":\"private\"}")]
    public void MalformedMissingUnknownAndDuplicateKeysRefused(string json) => Assert.False(AiFileFinder.TryParse(json, out _));
    [Theory]
    [InlineData("\"modified_after\":null", "\"modified_after\":\"2026-02-30\"")]
    [InlineData("\"modified_after\":null", "\"modified_after\":\"2026-1-01\"")]
    [InlineData("\"modified_before\":null", "\"modified_before\":42")]
    [InlineData("\"name_terms\":[]", "\"name_terms\":[null]")]
    [InlineData("\"name_terms\":[]", "\"name_terms\":[\"physics\",\"PHYSICS\"]")]
    [InlineData("\"folders\":[]", "\"folders\":[\"arbitrary\"]")]
    [InlineData("\"extensions\":[]", "\"extensions\":[\".pdf\"]")]
    [InlineData("\"extensions\":[]", "\"extensions\":[\"pdf;exe\"]")]
    [InlineData("\"kind\":\"any\"", "\"kind\":\"executable\"")]
    public void WrongTypesEnumsDatesAndDuplicateListsRefused(string before, string after) => Assert.False(AiFileFinder.TryParse(Empty.Replace(before, after), out _));
    [Theory]
    [InlineData("x\" OR ext:exe")]
    [InlineData("ext:exe")]
    [InlineData("*.exe")]
    [InlineData("../secret")]
    [InlineData("a\nb")]
    [InlineData("file|folder")]
    public void InjectionLikeTermsWithSearchSyntaxAreRefused(string term)
    {
        var json = Empty.Replace("\"name_terms\":[]", "\"name_terms\":" + JsonSerializer.Serialize(new[] { term }));
        Assert.False(AiFileFinder.TryParse(json, out _));
        Assert.Throws<ArgumentException>(() => AiFileFinder.Everything(Filter with { NameTerms = [term] }, Profile, Folders));
    }
    [Fact]
    public void SqlMetacharactersAreLiteralAndEverythingTermsAreQuoted()
    {
        var filter = Filter with { NameTerms = ["O'Brien", "50%_[draft]", "OR NOT"] };
        string sql = AiFileFinder.WindowsSearch(filter, Profile, Folders, 900);
        Assert.Contains("TOP 80", sql);
        Assert.Contains("LIKE '%O''Brien%'", sql);
        Assert.Contains("LIKE '%50[%][_][[]draft]%'", sql);
        Assert.Contains("LIKE '%OR NOT%'", sql);
        Assert.DoesNotContain("CONTAINS(", sql);
        string everything = AiFileFinder.Everything(filter, Profile, Folders);
        Assert.Contains("name:\"O'Brien\"", everything);
        Assert.Contains("name:\"OR NOT\"", everything);
        Assert.Contains("ext:pdf", everything);
        Assert.StartsWith("file: <\"", everything);
    }
    [Fact]
    public void DatesHaveIdenticalInclusiveLowerAndExclusiveUpperBounds()
    {
        string sql = AiFileFinder.WindowsSearch(Filter, Profile, Folders, 20);
        Assert.Contains("System.DateModified >= '2026-11-24T00:00:00'", sql);
        Assert.Contains("System.DateModified < '2026-12-01T00:00:00'", sql);
        string everything = AiFileFinder.Everything(Filter, Profile, Folders);
        Assert.Contains("dm:>=2026-11-24 dm:<2026-12-01", everything);
        Assert.False(AiFileFinder.IsValid(Filter with { ModifiedBefore = Filter.ModifiedAfter }));
        Assert.False(AiFileFinder.IsValid(Filter with { ModifiedBefore = new(2026, 1, 1) }));
    }
    [Fact]
    public void KindConstraintsAndFolderOrGroupCannotBroadenSearch()
    {
        var filter = Filter with { Extensions = [], Kind = "image", Folders = ["documents", "downloads"] };
        string sql = AiFileFinder.WindowsSearch(filter, Profile, Folders, 10);
        Assert.Contains(" OR SCOPE = ", sql);
        Assert.Contains("System.FileExtension = '.png'", sql);
        Assert.Contains("ext:png;jpg;", AiFileFinder.Everything(filter, Profile, Folders));
        Assert.False(AiFileFinder.IsValid(Filter with { Kind = "image" }));
        Assert.Throws<ArgumentException>(() => AiFileFinder.WindowsSearch(Filter, Profile, new Dictionary<string, string>(), 20));
    }
    [Fact]
    public void IpcStructuredQueryIsNotAccidentallyWrappedAsOneLiteral()
    {
        byte[] bytes = EverythingIpcWire.Query(1, 2, Filter, Profile, Folders, 80);
        string expression = Encoding.Unicode.GetString(bytes, 20, bytes.Length - 20).TrimEnd('\0');
        Assert.Equal(AiFileFinder.Everything(Filter, Profile, Folders), expression);
        byte[] plain = EverythingIpcWire.Query(1, 2, "ext:exe", 20);
        Assert.StartsWith("\"ext:exe\"", Encoding.Unicode.GetString(plain, 20, plain.Length - 20));
    }
    [Fact]
    public void LimitsCannotBeBypassedByConstructingTheRecord()
    {
        Assert.False(AiFileFinder.IsValid(Filter with { NameTerms = Enumerable.Range(0, 11).Select(i => "term" + i).ToArray() }));
        Assert.False(AiFileFinder.IsValid(Filter with { Extensions = ["PDF"] }));
        Assert.False(AiFileFinder.IsValid(Filter with { NameTerms = [new string('a', 101)] }));
        Assert.False(AiFileFinder.TryParse(new string('x', 16385), out _));
        Assert.Throws<ArgumentException>(() => AiFileFinder.Prompt(new string('x', 2001), new(2026, 12, 1)));
    }
    [Fact]
    public async Task ProviderOnlyReceivesWordsDateAndFixedInstructions()
    {
        var provider = new Provider(Empty);
        Assert.NotNull(await AiFileFinder.PlanAsync(provider, "pdf files from last week", new(2026, 12, 1), default));
        Assert.Equal(AiFileFinder.Prompt("pdf files from last week", new(2026, 12, 1)), provider.Question);
        Assert.Contains("2026-12-01", provider.Question);
        Assert.DoesNotContain(Profile, provider.Question);
        Assert.DoesNotContain("Catalogues:", provider.Question);
        Assert.Null(await AiFileFinder.PlanAsync(new Provider(new string('x', 16385)), "files", new(2026, 12, 1), default));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AiFileFinder.PlanAsync(provider, "files", new(2026, 12, 1), cancel.Token));
    }
    [Fact]
    public void ContentTermsParseAndSearchIndexedTextOrName()
    {
        string json = Empty.Replace("\"content_terms\":[]", "\"content_terms\":[\"Morocco\",\"O'Brien\"]").Replace("\"kind\":\"any\"", "\"kind\":\"document\"");
        Assert.True(AiFileFinder.TryParse(json, out var filter));
        Assert.Equal(["Morocco", "O'Brien"], filter!.ContentTerms);
        Assert.Equal("document files, mentions Morocco and O'Brien", AiFileFinder.Describe(filter));
        string sql = AiFileFinder.WindowsSearch(filter, Profile, Folders, 80);
        Assert.Contains("(System.FileName LIKE '%Morocco%' OR CONTAINS(System.Search.Contents, '\"Morocco\"'))", sql);
        Assert.Contains("CONTAINS(System.Search.Contents, '\"O''Brien\"')", sql);
        Assert.Contains("System.FileExtension = '.docx'", sql);
        string everything = AiFileFinder.Everything(filter, Profile, Folders);
        Assert.Contains("name:\"Morocco\"", everything);
        Assert.DoesNotContain("content:", everything);
    }
    [Theory]
    [InlineData("\"content_terms\":[\"*\"]")]
    [InlineData("\"content_terms\":[\"-\"]")]
    [InlineData("\"content_terms\":[\"a\\\"b\"]")]
    [InlineData("\"content_terms\":[\"x\\\" OR ext:exe\"]")]
    [InlineData("\"content_terms\":[\"a\",\"A\"]")]
    [InlineData("\"content_terms\":[\"a\",\"b\",\"c\",\"d\",\"e\",\"f\"]")]
    [InlineData("\"content_terms\":null")]
    public void BadContentTermsAreRefused(string replacement) => Assert.False(AiFileFinder.TryParse(Empty.Replace("\"content_terms\":[]", replacement), out _));
    [Fact]
    public void MissingContentTermsKeyIsRefusedAndPromptAsksForIt()
    {
        Assert.False(AiFileFinder.TryParse(Empty.Replace(",\"content_terms\":[]", ""), out _));
        Assert.Contains("content_terms", AiFileFinder.Prompt("essay where I mentioned Morocco", new(2026, 12, 1)));
        Assert.False(AiFileFinder.IsValid(Filter with { ContentTerms = null! }));
    }
    [Theory]
    [InlineData("find: pdf files", "pdf files")]
    [InlineData("  FIND: notes", "notes")]
    [InlineData("find:", "")]
    [InlineData("find files", null)]
    public void ExplicitPrefixIsSeparateFromDiscovery(string text, string? expected) => Assert.Equal(expected, AiFileFinder.PrefixRequest(text));
    private sealed class Provider(string text) : IAiAnswerProvider
    {
        public string Question = "";
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, [EnumeratorCancellation] CancellationToken token)
        {
            Question = question; token.ThrowIfCancellationRequested(); await Task.Yield(); yield return new(text);
        }
    }
}
