using System.Text;
using System.Text.Json.Nodes;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiAttachmentTests
{
    [Theory]
    [InlineData("source.cs", AiAttachmentKind.Text)]
    [InlineData("PHOTO.JPEG", AiAttachmentKind.Image)]
    [InlineData("report.pdf", AiAttachmentKind.Pdf)]
    public void DetectsTypes(string name, AiAttachmentKind kind) => Assert.Equal(kind, AiAttachments.Detect(name));
    [Fact] public void RejectsUnknownType() => Assert.Throws<AiAnswerException>(() => AiAttachments.Detect("program.exe"));
    [Fact] public void ChipShowsARealSizeOrJustTheName()
    {
        var source = new Source([]);
        Assert.Equal("chart.png · 2 KB", new AiAttachment("chart.png", 2048, source).Label);
        Assert.Equal("chart.png", new AiAttachment("chart.png", 0, source).Label);
        Assert.DoesNotContain("checked on send", new AiAttachment("chart.png", 0, source).Label);
    }
    [Fact] public void DetectsUnicodeAndRejectsBinary()
    {
        Assert.Equal("hello", AiAttachments.DecodeText(Encoding.UTF8.GetBytes("hello")));
        Assert.Equal("hello", AiAttachments.DecodeText(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("hello")).ToArray()));
        Assert.Equal("hello", AiAttachments.DecodeText(Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes("hello")).ToArray()));
        Assert.Equal("hello", AiAttachments.DecodeText(Encoding.Unicode.GetBytes("hello")));
        Assert.Equal("hello", AiAttachments.DecodeText(Encoding.BigEndianUnicode.GetBytes("hello")));
        Assert.Throws<AiAnswerException>(() => AiAttachments.DecodeText([0xff]));
        Assert.Throws<AiAnswerException>(() => AiAttachments.DecodeText([0, 0]));
    }
    [Fact] public void EnforcesAllLimitsWithoutReading()
    {
        var source = new Source([]);
        AiAttachment A(string name, long size) => new(name, size, source);
        Assert.Null(AiAttachments.Validate([A("a.txt", AiAttachments.MaxText), A("b.txt", AiAttachments.MaxText)]));
        Assert.NotNull(AiAttachments.Validate([A("a.txt", AiAttachments.MaxText + 1)]));
        Assert.NotNull(AiAttachments.Validate([A("a.png", AiAttachments.MaxImage + 1)]));
        Assert.NotNull(AiAttachments.Validate([A("a.pdf", AiAttachments.MaxPdf + 1)]));
        Assert.NotNull(AiAttachments.Validate([A("a.txt", AiAttachments.MaxText), A("b.txt", AiAttachments.MaxText), A("c.txt", 1)]));
        Assert.NotNull(AiAttachments.Validate(Enumerable.Repeat(A("a.txt", 1), 6).ToArray()));
        Assert.Equal(0, source.Reads);
    }
    [Theory]
    [InlineData(AiProviderKind.Anthropic, "claude-sonnet-4-6", true, true)]
    [InlineData(AiProviderKind.Anthropic, "claude-opus-5-5", true, true)]
    [InlineData(AiProviderKind.Anthropic, "claude-fable-5-2", true, true)]
    [InlineData(AiProviderKind.Anthropic, "claude-haiku-5-5", true, true)]
    [InlineData(AiProviderKind.Anthropic, "claude-fable", false, false)]
    [InlineData(AiProviderKind.OpenAICompatible, "gpt-5.5", true, true)]
    [InlineData(AiProviderKind.OpenAICompatible, "gpt-5.5-audio", false, false)]
    [InlineData(AiProviderKind.OpenAICompatible, "gpt-4.1-mini", true, true)]
    [InlineData(AiProviderKind.OpenRouter, "openai/gpt-4.1-mini", true, false)]
    [InlineData(AiProviderKind.OpenCodeGo, "deepseek-v4.1-flash", false, false)]
    [InlineData(AiProviderKind.OpenCodeGo, "gpt-5", true, false)]
    [InlineData(AiProviderKind.DeepSeek, "deepseek-flash", false, false)]
    [InlineData(AiProviderKind.OpenRouter, "unknown", false, false)]
    public void CapabilitiesFailClosed(AiProviderKind provider, string model, bool image, bool pdf)
    {
        var options = new AiOptions(provider: provider, model: model);
        Assert.Equal(image, AiAttachments.Supports(options, AiAttachmentKind.Image));
        Assert.Equal(pdf, AiAttachments.Supports(options, AiAttachmentKind.Pdf));
        Assert.True(AiAttachments.Supports(options, AiAttachmentKind.Text));
        Assert.False(AiAttachments.Supports(new(provider: AiProviderKind.OpenAICompatible, baseUrl: "https://example.test/v1", model: "gpt-4.1"), AiAttachmentKind.Image));
        Assert.False(AiAttachments.Supports(new(provider: AiProviderKind.Anthropic, model: "claude-2"), AiAttachmentKind.Image));
        Assert.False(AiAttachments.Supports(new(provider: AiProviderKind.OpenAICompatible, model: "gpt-4o-audio-preview"), AiAttachmentKind.Image));
    }
    [Fact] public async Task RefusesBeforeReadAndRechecksActualSize()
    {
        var source = new Source(new byte[AiAttachments.MaxText + 1]);
        var error = await Assert.ThrowsAsync<AiAnswerException>(() => AiAttachments.PrepareAsync([new("a.png", 1, source)], new(provider: AiProviderKind.DeepSeek), default));
        Assert.Equal("This model cannot read images. Pick another provider.", error.Message);
        Assert.Equal(0, source.Reads);
        await Assert.ThrowsAsync<AiAnswerException>(() => AiAttachments.PrepareAsync([new("a.txt", 1, source)], new(), default));
    }
    [Theory]
    [InlineData(true, false, "image", "source")]
    [InlineData(false, false, "image_url", "image_url")]
    [InlineData(false, true, "input_image", "image_url")]
    public void GoldenImageShapes(bool anthropic, bool responses, string type, string property)
    {
        string json = responses ? "{\"input\":[{\"role\":\"user\",\"content\":\"Explain\"}]}" : "{\"messages\":[{\"role\":\"user\",\"content\":\"Explain\"}]}";
        var root = JsonNode.Parse(AiAttachments.AddToPayload(json, [new("chart.png", AiAttachmentKind.Image, "image/png", [1, 2, 3])], anthropic, responses))!;
        var blocks = root[responses ? "input" : "messages"]![0]!["content"]!;
        Assert.Equal(responses ? "input_text" : "text", blocks[0]!["type"]!.GetValue<string>());
        Assert.Equal(type, blocks[1]!["type"]!.GetValue<string>());
        Assert.NotNull(blocks[1]![property]);
        Assert.Contains(anthropic ? "AQID" : "data:image/png;base64,AQID", blocks.ToJsonString());
    }
    [Theory] [InlineData(true)] [InlineData(false)]
    public void GoldenPdfShapes(bool anthropic)
    {
        string json = anthropic ? "{\"messages\":[{\"content\":[{\"type\":\"text\",\"text\":\"Explain\"}]}]}" : "{\"input\":[{\"content\":\"Explain\"}]}";
        var root = JsonNode.Parse(AiAttachments.AddToPayload(json, [new("report.pdf", AiAttachmentKind.Pdf, "application/pdf", [1])], anthropic, !anthropic))!;
        var block = root[anthropic ? "messages" : "input"]![0]!["content"]![1]!;
        Assert.Equal(anthropic ? "document" : "input_file", block["type"]!.GetValue<string>());
        Assert.Equal(anthropic ? "application/pdf" : "report.pdf", anthropic ? block["source"]!["media_type"]!.GetValue<string>() : block["filename"]!.GetValue<string>());
    }
    [Fact] public void TextPayloadNeverContainsSourcePathAndHistoryKeepsOnlyNote()
    {
        string json = AiAttachments.AddToPayload("{\"messages\":[{\"content\":\"Explain\"}]}", [new("private/folder/code.cs", AiAttachmentKind.Text, "text/plain", Encoding.UTF8.GetBytes("var x = 1;"))], false, false);
        Assert.DoesNotContain("private", json); Assert.Contains("code.cs", json);
        var a = new AiAttachment("private/folder/chart.png", 1, new Source([]));
        var history = AiRequestBuilder.History("Next", [new("Explain", "Answer", AttachmentNote: AiAttachments.Note([a]))]);
        Assert.Equal("Explain\n[image: chart.png was attached earlier]", history[0].Question);
        Assert.DoesNotContain("private", history[0].Question);
    }
    private sealed class Source(byte[] bytes) : IAiAttachmentSource
    {
        public int Reads;
        public Task<byte[]> ReadAsync(int maximumBytes, CancellationToken token) { Reads++; return Task.FromResult(bytes); }
        public Task<byte[]> ResizeImageAsync(byte[] input, CancellationToken token) => Task.FromResult(input);
    }
}
