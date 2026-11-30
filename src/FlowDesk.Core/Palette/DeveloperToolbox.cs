using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace FlowDesk.Core.Palette;

public enum DeveloperToolKind { Text, Hash, Json, Timestamp, Case, Guid }

public sealed record ToolLine(string Label, string Value);

public sealed record ToolDefinition(string Id, string Name, string Usage, string Example, DeveloperToolKind Kind,
    IReadOnlyList<string> Prefixes);

public sealed record ToolInvocation(ToolDefinition Tool, string Argument);

/// <summary>A pure toolbox result. <see cref="Value"/> is what Enter copies; <see cref="Details"/> adds other formats.</summary>
public sealed record ToolOutput(string ToolId, string Title, string Value, string Summary = "", string? Error = null,
    IReadOnlyList<ToolLine>? Lines = null)
{
    public bool Succeeded => Error is null;
    public IReadOnlyList<ToolLine> Details => Lines ?? [];
}

/// <summary>
/// Offline text/developer utilities. Everything here is deterministic, culture-invariant and network-free; the
/// palette source only turns the returned values into inert command rows.
/// </summary>
public static class DeveloperToolbox
{
    public const int MaxInputLength = 1_000_000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private const string UnixRangeError = "Unix timestamp must be between -62135596800 and 253402300799 (year 1 to 9999).";

    public static IReadOnlyList<ToolDefinition> All { get; } = Array.AsReadOnly(new ToolDefinition[]
    {
        new("base64-encode", "Base64 encode", "base64 encode <text>", "base64 encode hello", DeveloperToolKind.Text,
            ["base64 encode", "b64 encode", "to base64"]),
        new("base64-decode", "Base64 decode", "base64 decode <text>", "base64 decode aGVsbG8=", DeveloperToolKind.Text,
            ["base64 decode", "b64 decode", "from base64"]),
        new("url-encode", "URL encode", "url encode <text>", "url encode hello world", DeveloperToolKind.Text,
            ["url encode", "urlencode", "uri encode"]),
        new("url-decode", "URL decode", "url decode <text>", "url decode hello%20world", DeveloperToolKind.Text,
            ["url decode", "urldecode", "uri decode"]),
        new("guid", "GUID", "guid", "guid", DeveloperToolKind.Guid, ["new guid", "guid", "uuid"]),
        new("md5", "MD5 hash", "md5 <text>", "md5 hello", DeveloperToolKind.Hash, ["md5 hash", "hash md5", "md5"]),
        new("sha1", "SHA-1 hash", "sha1 <text>", "sha1 hello", DeveloperToolKind.Hash, ["sha-1 hash", "sha1 hash", "hash sha-1", "hash sha1", "sha1", "sha-1"]),
        new("sha256", "SHA-256 hash", "sha256 <text>", "sha256 hello", DeveloperToolKind.Hash,
            ["sha-256 hash", "sha256 hash", "hash sha-256", "hash sha256", "sha256", "sha-256"]),
        new("json-format", "JSON format", "json <text>", "json {\"a\":1}", DeveloperToolKind.Json,
            ["json format", "json pretty", "format json", "json"]),
        new("json-minify", "JSON minify", "json minify <text>", "json minify { \"a\": 1 }", DeveloperToolKind.Json,
            ["json minify", "minify json", "json compact"]),
        new("unix-to-iso", "Unix → ISO 8601", "unix <seconds>", "unix 1700000000", DeveloperToolKind.Timestamp,
            ["unix to iso", "timestamp to iso", "epoch to iso", "unix", "epoch", "timestamp"]),
        new("iso-to-unix", "ISO 8601 → Unix", "iso <date>", "iso 2026-11-23T10:00:00Z", DeveloperToolKind.Timestamp,
            ["iso to unix", "date to unix", "iso to timestamp", "iso", "date"]),
        new("upper", "UPPER CASE", "upper <text>", "upper hello world", DeveloperToolKind.Case,
            ["case upper", "to upper", "uppercase", "upper"]),
        new("lower", "lower case", "lower <text>", "lower Hello World", DeveloperToolKind.Case,
            ["case lower", "to lower", "lowercase", "lower"]),
        new("title", "Title Case", "title <text>", "title helloWorld", DeveloperToolKind.Case,
            ["title case", "case title", "to title", "titlecase", "title"]),
        new("camel", "camelCase", "camel <text>", "camel hello world", DeveloperToolKind.Case,
            ["camel case", "case camel", "to camel", "camelcase", "camel"]),
        new("snake", "snake_case", "snake <text>", "snake helloWorld", DeveloperToolKind.Case,
            ["snake case", "case snake", "to snake", "snakecase", "snake"]),
        new("kebab", "kebab-case", "kebab <text>", "kebab helloWorld", DeveloperToolKind.Case,
            ["kebab case", "case kebab", "to kebab", "kebabcase", "kebab"])
    });

    private static readonly (string Prefix, ToolDefinition Tool)[] Prefixes = All
        .SelectMany(tool => tool.Prefixes.Select(prefix => (Prefix: prefix, Tool: tool)))
        .OrderByDescending(pair => pair.Prefix.Length)
        .ThenBy(pair => pair.Prefix, StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// Matches an explicit prefix plus one separating whitespace character. Leading whitespace before the prefix is
    /// ignored, but the argument keeps every character after that single separator, including trailing spaces and
    /// newlines, so hashes and encodings cover exactly what the user typed. A bare prefix, or a prefix with only its
    /// separator and no argument, stays a discovery match (the argument-less GUID is the exception).
    /// </summary>
    public static ToolInvocation? Match(string query)
    {
        string text = (query ?? "").TrimStart();
        if (text.Length == 0 || text.Length > MaxInputLength) return null;
        string lower = text.ToLowerInvariant();
        foreach (var (prefix, tool) in Prefixes)
        {
            if (!lower.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (lower.Length == prefix.Length)
            {
                if (tool.Kind == DeveloperToolKind.Guid) return new(tool, "");
                continue;
            }
            if (!char.IsWhiteSpace(lower[prefix.Length])) continue;
            string argument = text[(prefix.Length + 1)..];
            if (argument.Length == 0)
            {
                if (tool.Kind == DeveloperToolKind.Guid) return new(tool, "");
                continue;
            }
            return new(tool, argument);
        }
        return null;
    }

    /// <summary>Tool-name suggestions for a query that has no argument yet, bounded to eight rows.</summary>
    public static IReadOnlyList<ToolDefinition> Discover(string query)
    {
        query = (query ?? "").Trim();
        if (query.Length == 0) return All;
        if (query.Length > MaxInputLength) return [];
        string lower = query.ToLowerInvariant();
        return All.Where(tool => tool.Prefixes.Any(prefix => prefix.StartsWith(lower, StringComparison.Ordinal) ||
                lower.StartsWith(prefix, StringComparison.Ordinal)) ||
                tool.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(8).ToArray();
    }

    public static ToolOutput Run(ToolInvocation invocation) => Run(invocation.Tool.Id, invocation.Argument);

    public static ToolOutput Run(string toolId, string argument)
    {
        argument ??= "";
        var tool = All.FirstOrDefault(candidate => candidate.Id.Equals(toolId, StringComparison.OrdinalIgnoreCase));
        if (tool is null) return new(toolId, "Unknown tool", "", "That offline tool does not exist.", "That offline tool does not exist.");
        if (argument.Length > MaxInputLength) return Fail(tool, "Input is too long. The limit is 1,000,000 characters.");
        return tool.Kind switch
        {
            DeveloperToolKind.Guid => Guid(tool, argument),
            DeveloperToolKind.Hash => Hash(tool, argument),
            DeveloperToolKind.Json => Json(tool, argument),
            DeveloperToolKind.Timestamp => Timestamp(tool, argument),
            DeveloperToolKind.Case => ConvertCase(tool, argument),
            _ => Text(tool, argument)
        };
    }

    private static ToolOutput Text(ToolDefinition tool, string argument) => tool.Id switch
    {
        "base64-encode" => Ok(tool, "Base64 text", Convert.ToBase64String(Encoding.UTF8.GetBytes(argument)),
            "Base64 · " + Count(argument.Length)),
        "base64-decode" => DecodeBase64(tool, argument),
        "url-encode" => EncodeUrl(tool, argument),
        "url-decode" => DecodeUrl(tool, argument),
        _ => Fail(tool, "This tool is not available.")
    };

    private static ToolOutput DecodeBase64(ToolDefinition tool, string argument)
    {
        string encoded = new(argument.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (encoded.Length == 0) return Ok(tool, "Decoded text", "", "Empty input decodes to empty text.");
        encoded = encoded.Replace('-', '+').Replace('_', '/');
        int remainder = encoded.Length % 4;
        if (remainder == 1) return Fail(tool, "Enter valid Base64: letters, digits, +, / and = (or URL-safe - and _).");
        if (remainder is 2 or 3) encoded += new string('=', 4 - remainder);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException) { return Fail(tool, "Enter valid Base64: letters, digits, +, / and = (or URL-safe - and _)."); }
        try
        {
            string decoded = StrictUtf8.GetString(bytes);
            return Ok(tool, "Decoded text", decoded, "Decoded · " + Count(decoded.Length));
        }
        catch (DecoderFallbackException) { return Fail(tool, "Base64 decoded data is not UTF-8 text."); }
    }

    private static ToolOutput EncodeUrl(ToolDefinition tool, string argument)
    {
        try
        {
            string encoded = Uri.EscapeDataString(argument);
            return Ok(tool, "URL-encoded text", encoded, "Percent-encoded · " + Count(encoded.Length));
        }
        catch (UriFormatException) { return Fail(tool, "Text contains characters that cannot be URL-encoded."); }
    }

    private static ToolOutput DecodeUrl(ToolDefinition tool, string argument)
    {
        if (!TryDecodeUrl(argument, out string decoded, out string? error)) return Fail(tool, error!);
        return Ok(tool, "URL-decoded text", decoded, "Decoded · " + Count(decoded.Length));
    }

    private static bool TryDecodeUrl(string text, out string decoded, out string? error)
    {
        decoded = "";
        var bytes = new List<byte>(text.Length);
        Span<byte> buffer = stackalloc byte[4];
        for (int i = 0; i < text.Length;)
        {
            if (text[i] == '%')
            {
                if (i + 2 >= text.Length || !Uri.IsHexDigit(text[i + 1]) || !Uri.IsHexDigit(text[i + 2]))
                {
                    error = "URL contains a '%' that is not followed by two hex digits.";
                    return false;
                }
                bytes.Add(Convert.ToByte(text.Substring(i + 1, 2), 16));
                i += 3;
                continue;
            }
            if (!Rune.TryGetRuneAt(text, i, out Rune rune))
            {
                error = "URL contains invalid Unicode text.";
                return false;
            }
            int written = rune.EncodeToUtf8(buffer);
            for (int j = 0; j < written; j++) bytes.Add(buffer[j]);
            i += rune.Utf16SequenceLength;
        }
        try
        {
            decoded = StrictUtf8.GetString(bytes.ToArray());
            error = null;
            return true;
        }
        catch (DecoderFallbackException)
        {
            error = "URL contains percent-encoded bytes that are not UTF-8.";
            return false;
        }
    }

    private static ToolOutput Guid(ToolDefinition tool, string argument)
    {
        if (argument.Trim().Length > 0) return Fail(tool, "The GUID tool does not take an argument.");
        return Ok(tool, "GUID", System.Guid.NewGuid().ToString(), "Version 4 GUID");
    }

    private static ToolOutput Hash(ToolDefinition tool, string argument)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(argument);
        string value = (tool.Id switch
        {
            "md5" => Convert.ToHexString(MD5.HashData(bytes)),
            "sha1" => Convert.ToHexString(SHA1.HashData(bytes)),
            _ => Convert.ToHexString(SHA256.HashData(bytes))
        }).ToLowerInvariant();
        return Ok(tool, tool.Name, value, "Lowercase hex · " + ByteCount(bytes.Length));
    }

    private static ToolOutput Json(ToolDefinition tool, string argument)
    {
        if (argument.Trim().Length == 0) return Fail(tool, "Enter JSON text to format or minify.");
        try
        {
            using var document = JsonDocument.Parse(argument, new JsonDocumentOptions
            { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 64 });
            var options = new JsonSerializerOptions
            {
                WriteIndented = tool.Id == "json-format",
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            string value = JsonSerializer.Serialize(document.RootElement, options);
            return Ok(tool, tool.Id == "json-format" ? "Formatted JSON" : "Minified JSON", value,
                (tool.Id == "json-format" ? "Formatted" : "Minified") + " · " + Count(value.Length));
        }
        catch (JsonException ex)
        {
            long line = (ex.LineNumber ?? 0) + 1;
            long position = (ex.BytePositionInLine ?? 0) + 1;
            string message = ex.Message.Replace('\r', ' ').Replace('\n', ' ');
            return Fail(tool, $"Invalid JSON at line {line}, position {position}. {message}");
        }
    }

    private static ToolOutput Timestamp(ToolDefinition tool, string argument) => tool.Id == "unix-to-iso"
        ? UnixToIso(tool, argument)
        : IsoToUnix(tool, argument);

    private static ToolOutput UnixToIso(ToolDefinition tool, string argument)
    {
        if (!long.TryParse(argument.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
            return Fail(tool, "Enter a whole Unix timestamp in seconds, for example 1700000000.");
        DateTimeOffset value;
        try { value = DateTimeOffset.FromUnixTimeSeconds(seconds); }
        catch (ArgumentOutOfRangeException) { return Fail(tool, UnixRangeError); }
        string utc = UtcText(value);
        string local = LocalText(value, utc);
        return Ok(tool, "Unix → ISO 8601", local,
            "Unix " + seconds.ToString(CultureInfo.InvariantCulture) + " · UTC " + utc, [new("UTC", utc)]);
    }

    private static ToolOutput IsoToUnix(ToolDefinition tool, string argument)
    {
        if (!DateTimeOffset.TryParse(argument.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value))
            return Fail(tool, "Enter an ISO 8601 date, for example 2026-11-23T10:00:00Z.");
        long seconds;
        try { seconds = value.ToUnixTimeSeconds(); }
        catch (ArgumentOutOfRangeException) { return Fail(tool, UnixRangeError); }
        string utc = UtcText(value);
        string local = LocalText(value, utc);
        return Ok(tool, "ISO 8601 → Unix", seconds.ToString(CultureInfo.InvariantCulture),
            "UTC " + utc + " · Local " + local, [new("UTC", utc), new("Local", local)]);
    }

    private static string UtcText(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string LocalText(DateTimeOffset value, string fallback)
    {
        try { return value.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture); }
        catch (ArgumentOutOfRangeException) { return fallback; }
    }

    private static ToolOutput ConvertCase(ToolDefinition tool, string argument)
    {
        string value = tool.Id switch
        {
            "upper" => TextCase.Upper(argument),
            "lower" => TextCase.Lower(argument),
            "title" => TextCase.Title(argument),
            "camel" => TextCase.Camel(argument),
            "snake" => TextCase.Snake(argument),
            _ => TextCase.Kebab(argument)
        };
        return Ok(tool, tool.Name, value, "Converted case");
    }

    private static ToolOutput Ok(ToolDefinition tool, string title, string value, string summary,
        IReadOnlyList<ToolLine>? lines = null) => new(tool.Id, title, value, summary, null, lines);

    private static ToolOutput Fail(ToolDefinition tool, string error) => new(tool.Id, tool.Name + " failed", "", error, error);

    private static string Count(int value) => value == 1 ? "1 character" : value.ToString(CultureInfo.InvariantCulture) + " characters";

    private static string ByteCount(int bytes) => bytes == 1 ? "1 byte" : bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
}

/// <summary>Splits identifiers and prose into words, then converts case without depending on the current culture.</summary>
public static class TextCase
{
    public static string Upper(string? text) => (text ?? "").ToUpperInvariant();
    public static string Lower(string? text) => (text ?? "").ToLowerInvariant();

    public static string Title(string? text) => string.Join(' ', SplitWords(text).Select(Capitalize));

    public static string Camel(string? text)
    {
        var words = SplitWords(text);
        if (words.Count == 0) return "";
        var result = new StringBuilder(words[0].ToLowerInvariant());
        for (int i = 1; i < words.Count; i++) result.Append(Capitalize(words[i]));
        return result.ToString();
    }

    public static string Snake(string? text) => string.Join('_', SplitWords(text).Select(word => word.ToLowerInvariant()));
    public static string Kebab(string? text) => string.Join('-', SplitWords(text).Select(word => word.ToLowerInvariant()));

    public static IReadOnlyList<string> SplitWords(string? text)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        text ??= "";
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool apostrophe = c is '\'' or '\u2019' && current.Length > 0 && i + 1 < text.Length && char.IsLetter(text[i + 1]);
            if (apostrophe) { current.Append(c); continue; }
            if (!char.IsLetterOrDigit(c)) { Flush(); continue; }
            bool boundary = current.Length > 0 && char.IsUpper(c) &&
                (char.IsLower(current[^1]) || char.IsDigit(current[^1]) ||
                 current.Length > 1 && char.IsUpper(current[^1]) && i + 1 < text.Length && char.IsLower(text[i + 1]));
            if (boundary) Flush();
            current.Append(c);
        }
        Flush();
        return words;

        void Flush()
        {
            if (current.Length == 0) return;
            words.Add(current.ToString());
            current.Clear();
        }
    }

    private static string Capitalize(string word)
    {
        if (word.Length == 0) return "";
        return char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
    }
}
