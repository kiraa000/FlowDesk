using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class EmojiCatalogTests
{
    [Fact]
    public void BundledTableLoadsAndSearchesByName()
    {
        var catalog = EmojiCatalog.Shared;
        Assert.True(catalog.Count > 1_000);
        var rocket = Assert.Single(catalog.Search("rocket", 5), entry => entry.Name == "rocket");
        Assert.Equal("🚀", rocket.Symbol);
        Assert.StartsWith("emoji:", rocket.Id);
    }

    [Fact]
    public void SearchFindsKeywordsShortcodesAndSymbols()
    {
        var catalog = EmojiCatalog.Shared;
        Assert.Equal("🚀", catalog.Search("rocket", 5)[0].Symbol);
        Assert.Equal("🚀", catalog.Search(":rocket:", 5)[0].Symbol);
        Assert.Contains(catalog.Search("lol", 10), entry => entry.Symbol == "😂");
        Assert.Contains(catalog.Search("right-pointing arrow", 10), entry => entry.Symbol == "→");
        Assert.Equal("→", Assert.Single(catalog.Search("→", 5)).Symbol);
        Assert.Contains(catalog.Search("red heart", 5), entry => entry.Name == "red heart");
        Assert.Contains(catalog.Search("grinning_face", 5), entry => entry.Name == "grinning face");
        Assert.Equal("red heart", Assert.Single(catalog.Search("❤", 5)).Name);
    }

    [Fact]
    public void FindUsesAStableQueryIndependentId()
    {
        var catalog = EmojiCatalog.Shared;
        var rocket = catalog.Search("rocket", 3).First(entry => entry.Name == "rocket");
        Assert.Equal("emoji:1F680", rocket.Id);
        Assert.Equal(rocket, catalog.Find(rocket.Id));
        Assert.Null(catalog.Find("emoji:DOES-NOT-EXIST"));
        Assert.True(catalog.TryGet("🚀", out var bySymbol));
        Assert.Equal(rocket, bySymbol);
    }

    [Fact]
    public void SmileSearchMatchesWholeWordsAndKeepsFaceResults()
    {
        var results = EmojiCatalog.Shared.Search("smile", 50);
        Assert.DoesNotContain(results, entry => entry.Name is "ZZZ" or "hole" or "ogre");
        Assert.Contains(results, entry => entry.Symbol == "😄");
        Assert.Contains(results, entry => entry.Symbol == "😃");
        Assert.Contains(results, entry => entry.Symbol == "🙂");
        Assert.All(results, entry => Assert.True(StartsWord(entry, "smile") || StartsWord(entry, "smiling"), entry.Name));
    }

    [Fact]
    public void KeywordsMatchWholeWordsOnly()
    {
        // "turn" starts "turnip" and sits inside "saturnine"; neither is a word start.
        var results = EmojiCatalog.Shared.Search("turn", 50);
        Assert.DoesNotContain(results, entry => entry.Name is "root vegetable" or "ringed planet");
    }

    private static bool StartsWord(EmojiEntry entry, string token) =>
        Words(entry.Name).Any(word => word.StartsWith(token, StringComparison.Ordinal)) ||
        entry.Keywords.SelectMany(Words).Any(word => word.StartsWith(token, StringComparison.Ordinal));

    private static IEnumerable<string> Words(string value) =>
        value.Split([' ', '-', '_', ':'], StringSplitOptions.RemoveEmptyEntries).Select(word => word.ToLowerInvariant());

    [Fact]
    public void SearchIsBoundedAndEmptyQueriesDoNotScan()
    {
        var catalog = EmojiCatalog.Shared;
        Assert.Equal(3, catalog.Search("face", 3).Count);
        Assert.Empty(catalog.Search("", 10));
        Assert.Empty(catalog.Search(new string('x', EmojiCatalog.MaxQueryLength + 1)));
        Assert.Empty(catalog.Search("face", 0));
    }

    [Fact]
    public void CatalogIsLazyAndParsesTheTableOnlyOnce()
    {
        int loads = 0;
        var catalog = new EmojiCatalog(() =>
        {
            loads++;
            return ["😀\tgrinning face\tsmile;happy", "→\tright-pointing arrow\tarrow"];
        });
        Assert.False(catalog.IsLoaded);
        Assert.Equal(0, loads);
        Assert.Equal("😀", Assert.Single(catalog.Search("smile", 5)).Symbol);
        Assert.Equal(1, loads);
        Assert.True(catalog.IsLoaded);
        Assert.Equal(2, catalog.Count);
        Assert.Equal(1, loads);
        Assert.Equal("→", catalog.Search("arrow", 5)[0].Symbol);
        Assert.Equal(1, loads);
    }

    [Fact]
    public void MalformedRowsAreIgnored()
    {
        var catalog = new EmojiCatalog(() => ["", "no-tab", "\tmissing symbol", "😀\t", "😀\tgrinning face\tsmile"]);
        Assert.Equal(1, catalog.Count);
        Assert.Equal("😀", Assert.Single(catalog.Search("smile")).Symbol);
    }

    [Fact]
    public async Task ConcurrentFirstReadsSeeTheWholeIndexAndLoadOnce()
    {
        int loads = 0;
        var catalog = new EmojiCatalog(() =>
        {
            Interlocked.Increment(ref loads);
            return Enumerable.Range(0, 2_000)
                .Select(i => $"{char.ConvertFromUtf32(0x1F400 + i)}\tname {i}\tkeyword{i}");
        });

        const int readers = 8;
        using var started = new CountdownEvent(readers);
        using var go = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, readers).Select(index => Task.Factory.StartNew(() =>
        {
            started.Signal();
            Assert.True(go.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal(2_000, catalog.Count);
            var entry = catalog.Search("name " + index, 5).First(candidate => candidate.Name == "name " + index);
            Assert.True(catalog.TryGet(entry.Symbol, out var bySymbol));
            Assert.Equal(entry, bySymbol);
        }, TaskCreationOptions.LongRunning)).ToArray();

        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        go.Set();
        await Task.WhenAll(tasks);
        Assert.Equal(1, loads);
        Assert.True(catalog.IsLoaded);
    }
}
