using System.Text;
using System.Text.Json.Nodes;

namespace FlowDesk.Core.Palette;

public enum AiAttachmentKind { Text, Image, Pdf }
// Metadata only while drafting. Reading and image conversion happen exclusively on submission.
public interface IAiAttachmentSource
{
    Task<byte[]> ReadAsync(int maximumBytes, CancellationToken token);
    Task<byte[]> ResizeImageAsync(byte[] bytes, CancellationToken token);
}
public sealed class AiAttachment(string name, long size, IAiAttachmentSource source)
{
    public string Name { get; } = AiAttachments.FileName(name);
    public long Size { get; } = size;
    public IAiAttachmentSource Source { get; } = source;
    public AiAttachmentKind Kind => AiAttachments.Detect(Name);
    public string Label => Size <= 0 ? Name : $"{Name} · {Math.Max(1, Size / 1024)} KB";
    public override string ToString() => "AI attachment";
}
public sealed class AiAttachmentContent(string name, AiAttachmentKind kind, string mediaType, byte[] bytes)
{
    public string Name { get; } = AiAttachments.FileName(name);
    public AiAttachmentKind Kind { get; } = kind;
    public string MediaType { get; } = mediaType;
    public byte[] Bytes { get; } = bytes;
    public override string ToString() => "AI attachment content";
}
public static class AiAttachments
{
    public const int MaxCount = 5, MaxText = 200 * 1024, MaxTextTotal = 400 * 1024, MaxImage = 5 * 1024 * 1024, MaxPdf = 10 * 1024 * 1024;
    public static string FileName(string name) => name.Replace('\\', '/').Split('/')[^1].Replace('\n', ' ').Replace('\r', ' ');
    public static AiAttachmentKind Detect(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" => AiAttachmentKind.Image,
        ".pdf" => AiAttachmentKind.Pdf,
        ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".yaml" or ".yml" or ".log" or ".cs" or ".js" or ".ts" or ".tsx" or ".jsx" or ".py" or ".html" or ".css" or ".sql" or ".sh" or ".ps1" or ".c" or ".h" or ".cpp" or ".rs" or ".go" or ".java" or ".kt" or ".toml" or ".ini" or ".xaml" or ".swift" or ".lua" or ".rb" or ".r" or ".dart" or ".vue" or ".svelte" or ".scss" or ".less" or ".fs" or ".fsx" or ".vb" or ".bat" or ".config" => AiAttachmentKind.Text,
        _ => throw new AiAnswerException("Choose a text, code, image or PDF file.")
    };
    public static int Limit(AiAttachmentKind kind) => kind switch { AiAttachmentKind.Text => MaxText, AiAttachmentKind.Image => MaxImage, _ => MaxPdf };
    public static string? Validate(IReadOnlyList<AiAttachment> attachments, AiOptions? options = null)
    {
        if (attachments.Count > MaxCount) return "Attach up to 5 files.";
        long text = 0;
        foreach (var item in attachments)
        {
            AiAttachmentKind kind;
            try { kind = item.Kind; } catch (AiAnswerException ex) { return ex.Message; }
            if (item.Size < 0 || item.Size > Limit(kind)) return kind switch
            { AiAttachmentKind.Text => "Text files must be 200 KB or smaller.", AiAttachmentKind.Image => "Images must be 5 MB or smaller.", _ => "PDF files must be 10 MB or smaller." };
            if (kind == AiAttachmentKind.Text) text += item.Size;
            if (options is not null && !Supports(options, kind))
                return "This model cannot read " + (kind == AiAttachmentKind.Image ? "images" : "PDF files") + ". Pick another provider.";
        }
        return text > MaxTextTotal ? "Text attachments must total 400 KB or less." : null;
    }
    public static bool Supports(AiOptions options, AiAttachmentKind kind)
    {
        if (kind == AiAttachmentKind.Text) return true;
        string model = options.Model.ToLowerInvariant();
        if (model.StartsWith("anthropic/")) model = model[10..];
        else if (model.StartsWith("openai/")) model = model[7..];
        // Only known vision families, not every name beginning with "claude" or "gpt" (audio/legacy
        // models are text-only here). An unavailable model is still rejected by the provider itself.
        bool claude = System.Text.RegularExpressions.Regex.IsMatch(model,
            @"^claude-(3(-[0-9])?-(haiku|sonnet|opus)|(haiku|sonnet|opus|fable|mythos)-[3-9]([-.][0-9])?)([-.][0-9]+)*(-latest)?$");
        bool gpt = System.Text.RegularExpressions.Regex.IsMatch(model,
            @"^(gpt-4o(-mini)?|gpt-4\.1(-mini|-nano)?|gpt-5(\.[0-9])?(-mini|-nano|-pro|-codex)?)(-[0-9]{4}-[0-9]{2}-[0-9]{2})?$");
        if (options.Provider == AiProviderKind.Anthropic) return claude;
        if (options.Provider == AiProviderKind.OpenAICompatible) return AiRules.IsOpenAIApi(options.BaseUrl) && gpt;
        return kind == AiAttachmentKind.Image && options.Provider is AiProviderKind.OpenRouter or AiProviderKind.OpenCodeGo && (claude || gpt);
    }
    public static string Note(IEnumerable<AiAttachment> attachments) => string.Join("\n", attachments.Select(a => $"[{a.Kind.ToString().ToLowerInvariant()}: {a.Name} was attached earlier]"));
    public static string DecodeText(byte[] bytes)
    {
        Encoding encoding = new UTF8Encoding(false, true); int skip = 0;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe })) { encoding = new UnicodeEncoding(false, false, true); skip = 2; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff })) { encoding = new UnicodeEncoding(true, false, true); skip = 2; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) skip = 3;
        else if (bytes.Length >= 4 && bytes.Length % 2 == 0)
        {
            // BOM-less UTF-16 with a clear ASCII/Latin high-byte pattern. Ambiguous binary or
            // non-Latin data still needs a BOM rather than guessing and sending unreadable content.
            int evenZero = 0, oddZero = 0;
            for (int i = 0; i < bytes.Length; i += 2) { if (bytes[i] == 0) evenZero++; if (bytes[i + 1] == 0) oddZero++; }
            if (evenZero == 0 && oddZero >= bytes.Length / 4) encoding = new UnicodeEncoding(false, false, true);
            else if (oddZero == 0 && evenZero >= bytes.Length / 4) encoding = new UnicodeEncoding(true, false, true);
        }
        try { string text = encoding.GetString(bytes, skip, bytes.Length - skip); if (text.Contains('\0')) throw new DecoderFallbackException(); return text; }
        catch (DecoderFallbackException) { throw new AiAnswerException("This text file is not valid UTF-8 or UTF-16 text."); }
    }
    public static async Task<IReadOnlyList<AiAttachmentContent>> PrepareAsync(IReadOnlyList<AiAttachment> items, AiOptions options, CancellationToken token)
    {
        if (Validate(items, options) is { } error) throw new AiAnswerException(error);
        var result = new List<AiAttachmentContent>(); int textTotal = 0;
        foreach (var item in items)
        {
            int limit = Limit(item.Kind);
            byte[] bytes;
            try { bytes = await item.Source.ReadAsync(limit, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { throw new AiAnswerException("An attachment could not be read. Remove it and attach it again."); }
            if (bytes.Length > limit) throw new AiAnswerException("An attachment has grown beyond its size limit. Remove it and try again.");
            string media = "text/plain";
            if (item.Kind == AiAttachmentKind.Text) { textTotal += bytes.Length; if (textTotal > MaxTextTotal) throw new AiAnswerException("Text attachments must total 400 KB or less."); _ = DecodeText(bytes); }
            else if (item.Kind == AiAttachmentKind.Image)
            {
                try { bytes = await item.Source.ResizeImageAsync(bytes, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { throw new AiAnswerException("This image could not be opened. Try a different image."); }
                media = "image/png"; // Platform decoder normalizes every accepted image to PNG, <=2048px.
                if (bytes.Length > MaxImage) throw new AiAnswerException("The converted image is too large. Choose a smaller image.");
            }
            else media = "application/pdf";
            result.Add(new(item.Name, item.Kind, media, bytes));
        }
        return result;
    }
    // Operates on the provider's serialized request, keeping the existing SDK and stream parser unchanged.
    public static string AddToPayload(string json, IReadOnlyList<AiAttachmentContent> items, bool anthropic, bool responses)
    {
        if (items.Count == 0) return json;
        var root = JsonNode.Parse(json)!.AsObject();
        var message = (responses ? root["input"] : root["messages"])!.AsArray()[^1]!.AsObject();
        string question = message["content"] is JsonArray existing ? string.Join("\n", existing.Select(b => b?["text"]?.GetValue<string>() ?? "")) : message["content"]!.GetValue<string>();
        foreach (var item in items.Where(i => i.Kind == AiAttachmentKind.Text))
        {
            string text = DecodeText(item.Bytes);
            string fence = "```"; while (text.Contains(fence, StringComparison.Ordinal)) fence += "`";
            question += $"\n\nFile: {item.Name}\n{fence}\n{text}\n{fence}";
        }
        var blocks = new JsonArray(new JsonObject { ["type"] = responses ? "input_text" : "text", ["text"] = question });
        foreach (var item in items.Where(i => i.Kind != AiAttachmentKind.Text))
        {
            string data = Convert.ToBase64String(item.Bytes), url = $"data:{item.MediaType};base64,{data}";
            blocks.Add(anthropic ? new JsonObject { ["type"] = item.Kind == AiAttachmentKind.Image ? "image" : "document",
                ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = item.MediaType, ["data"] = data } }
                : item.Kind == AiAttachmentKind.Pdf ? new JsonObject { ["type"] = "input_file", ["filename"] = item.Name, ["file_data"] = url }
                : responses ? new JsonObject { ["type"] = "input_image", ["image_url"] = url }
                : new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = url } });
        }
        if (items.All(i => i.Kind == AiAttachmentKind.Text)) message["content"] = question;
        else message["content"] = blocks;
        return root.ToJsonString();
    }
}
