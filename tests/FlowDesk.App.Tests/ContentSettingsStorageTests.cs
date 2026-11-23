using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class ContentSettingsStorageTests
{
    [Fact]
    public void OldSettingsNeverOptIntoExpansionOrPersistence()
    {
        var defaults = AppSettings.FromJson("{}");
        Assert.False(defaults.TextExpansionEnabled);
        Assert.False(defaults.ClipboardPersistenceEnabled);
    }

    [Fact]
    public void MalformedAndDuplicateSnippetsAreDroppedAndNullsNormalized()
    {
        const string json = """
            {
              "Snippets": [
                { "Id": "a", "Name": "One", "Keyword": "sig", "Text": "Hello" },
                { "Id": "A", "Name": "Duplicate id", "Keyword": "other", "Text": "Dropped id" },
                { "Id": "b", "Name": "Two", "Keyword": "SIG", "Text": "Duplicate keyword" },
                { "Id": "c", "Name": null, "Keyword": "three", "Text": null },
                { "Id": "d", "Name": "Four", "Keyword": "bad keyword", "Text": "Malformed" },
                { "Id": "e", "Name": "Five", "Keyword": "five", "Text": null },
                { "Id": "f", "Name": "Six", "Keyword": "six", "Text": "   " },
                null
              ]
            }
            """;

        var settings = AppSettings.FromJson(json);

        // Only the first entry is usable. The null fields above must not throw and the rest is malformed.
        Assert.Single(settings.Snippets);
        Assert.Equal("a", settings.Snippets[0].Id);
        Assert.Equal("Hello", settings.Snippets[0].Text);
    }

    [Fact]
    public void SnippetsAreCappedAtTheStoredMaximum()
    {
        string entries = string.Join(",", Enumerable.Range(0, 250).Select(i =>
            $"{{\"Id\":\"id{i}\",\"Name\":\"N{i}\",\"Keyword\":\"kw{i}\",\"Text\":\"T{i}\"}}"));

        var settings = AppSettings.FromJson("{\"Snippets\":[" + entries + "]}");

        Assert.Equal(200, settings.Snippets.Count);
        Assert.Equal("id0", settings.Snippets[0].Id);
        Assert.Equal("id199", settings.Snippets[^1].Id);
    }

    [Fact]
    public void EmojiIdsAreDeduplicatedLengthBoundedAndCapped()
    {
        string oversized = new('x', AppSettings.MaxEmojiIdLength + 1);
        string exact = new('y', AppSettings.MaxEmojiIdLength);
        string recent = string.Join(",", Enumerable.Range(0, 40).Select(i => $"\"r{i}\""));
        string pinned = string.Join(",", Enumerable.Range(0, 250).Select(i => $"\"p{i}\""));
        string json = $"{{\"EmojiRecent\":[\"dup\",\"dup\",\"\",null,\"{oversized}\",\"{exact}\",{recent}]," +
                      $"\"EmojiPinned\":[{pinned}]}}";

        var settings = AppSettings.FromJson(json);

        Assert.Equal(AppSettings.MaxEmojiRecent, settings.EmojiRecent.Count);
        Assert.Equal("dup", settings.EmojiRecent[0]);
        Assert.Single(settings.EmojiRecent, id => id == "dup");
        Assert.Equal(exact, settings.EmojiRecent[1]);
        Assert.DoesNotContain(oversized, settings.EmojiRecent);
        Assert.All(settings.EmojiRecent, id => Assert.False(string.IsNullOrEmpty(id)));
        Assert.Equal(AppSettings.MaxEmojiPinned, settings.EmojiPinned.Count);
        Assert.Equal("p0", settings.EmojiPinned[0]);
        Assert.Equal("p199", settings.EmojiPinned[^1]);
    }
}
