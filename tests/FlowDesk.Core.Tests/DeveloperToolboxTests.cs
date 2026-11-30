using System.Globalization;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class DeveloperToolboxTests
{
    private static ToolOutput Output(string tool, string argument) => DeveloperToolbox.Run(tool, argument);
    private static string Value(string tool, string argument)
    {
        var output = Output(tool, argument);
        Assert.True(output.Succeeded, output.Error);
        return output.Value;
    }

    [Fact]
    public void Base64RoundTripsAsciiAndUnicode()
    {
        Assert.Equal("aGVsbG8=", Value("base64-encode", "hello"));
        Assert.Equal("hello", Value("base64-decode", "aGVsbG8="));
        Assert.Equal("", Value("base64-decode", ""));
        const string text = "Hello, 世界 👋";
        string encoded = Value("base64-encode", text);
        Assert.Equal(text, Value("base64-decode", encoded));
        Assert.Equal(text, Value("base64-decode", encoded.Replace('+', '-').Replace('/', '_')));
    }

    [Theory]
    [InlineData("%%%")]
    [InlineData("a")]
    [InlineData("!!!!")]
    [InlineData("abc$")]
    public void InvalidBase64HasClearError(string input)
    {
        var output = Output("base64-decode", input);
        Assert.False(output.Succeeded);
        Assert.Contains("Base64", output.Error);
    }

    [Fact]
    public void Base64ThatIsNotUtf8IsRejected()
    {
        var output = Output("base64-decode", "/w==");
        Assert.False(output.Succeeded);
        Assert.Contains("UTF-8", output.Error);
    }

    [Theory]
    [InlineData("hello world", "hello%20world")]
    [InlineData("a&b=c", "a%26b%3Dc")]
    [InlineData("世界", "%E4%B8%96%E7%95%8C")]
    public void UrlEncodingIsRfc3986(string text, string expected) => Assert.Equal(expected, Value("url-encode", text));

    [Fact]
    public void UrlDecodeHandlesUnicodeAndPlus()
    {
        Assert.Equal("hello world", Value("url-decode", "hello%20world"));
        Assert.Equal("世界", Value("url-decode", "%E4%B8%96%E7%95%8C"));
        Assert.Equal("a+b", Value("url-decode", "a+b"));
        Assert.Equal("😀", Value("url-decode", "%F0%9F%98%80"));
    }

    [Theory]
    [InlineData("%")]
    [InlineData("%2")]
    [InlineData("%ZZ")]
    [InlineData("%FF")]
    public void InvalidUrlPercentEncodingHasClearError(string input)
    {
        var output = Output("url-decode", input);
        Assert.False(output.Succeeded);
        Assert.Contains("URL", output.Error);
    }

    [Fact]
    public void GuidIsAValidNewGuidAndTakesNoArgument()
    {
        var output = Output("guid", "");
        Assert.True(output.Succeeded);
        Assert.True(Guid.TryParse(output.Value, out _));
        var withArgument = Output("guid", "hello");
        Assert.False(withArgument.Succeeded);
        Assert.Contains("argument", withArgument.Error);
    }

    [Theory]
    [InlineData("md5", "", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("md5", "abc", "900150983cd24fb0d6963f7d28e17f72")]
    [InlineData("sha1", "abc", "a9993e364706816aba3e25717850c26c9cd0d89d")]
    [InlineData("sha256", "abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void HashesMatchKnownVectors(string tool, string text, string expected) => Assert.Equal(expected, Value(tool, text));

    [Fact]
    public void JsonFormatAndMinifyPreserveData()
    {
        const string compact = "{\"a\":1,\"b\":[true,null],\"name\":\"世界\"}";
        string formatted = Value("json-format", compact);
        Assert.Contains("\n", formatted);
        Assert.Contains("世界", formatted);
        using (JsonDocument.Parse(formatted)) { }
        Assert.Equal(compact, Value("json-minify", formatted));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("{\"a\":1,}")]
    public void JsonErrorsAreSpecific(string input)
    {
        var output = Output("json-format", input);
        Assert.False(output.Succeeded);
        Assert.Contains("JSON", output.Error);
    }

    [Fact]
    public void UnixTimestampConvertsBothDirections()
    {
        var epoch = Output("unix-to-iso", "0");
        Assert.True(epoch.Succeeded);
        Assert.Equal("1970-01-01T00:00:00Z", Assert.Single(epoch.Details).Value);
        Assert.Equal(DateTimeOffset.UnixEpoch, DateTimeOffset.Parse(epoch.Value, CultureInfo.InvariantCulture));

        var reverse = Output("iso-to-unix", "1970-01-01T00:00:00Z");
        Assert.True(reverse.Succeeded);
        Assert.Equal("0", reverse.Value);

        string expected = DateTimeOffset.Parse("2026-11-23T10:00:00+02:00", CultureInfo.InvariantCulture).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        Assert.Equal(expected, Value("iso-to-unix", "2026-11-23T10:00:00+02:00"));
    }

    [Fact]
    public void UnixTimestampExtremesAreAcceptedAndOutOfRangeRejected()
    {
        var max = Output("unix-to-iso", "253402300799");
        Assert.True(max.Succeeded);
        Assert.Equal("9999-12-31T23:59:59Z", Assert.Single(max.Details).Value);
        var min = Output("unix-to-iso", "-62135596800");
        Assert.True(min.Succeeded);
        Assert.Equal("0001-01-01T00:00:00Z", Assert.Single(min.Details).Value);
        Assert.False(Output("unix-to-iso", "253402300800").Succeeded);
        Assert.False(Output("unix-to-iso", "-62135596801").Succeeded);
        Assert.False(Output("unix-to-iso", "tomorrow").Succeeded);
        Assert.False(Output("iso-to-unix", "not a date").Succeeded);
    }

    [Fact]
    public void TimestampParsingIgnoresCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("0", Value("iso-to-unix", "1970-01-01T00:00:00Z"));
            Assert.True(Output("unix-to-iso", "0").Succeeded);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Theory]
    [InlineData("upper", "Hello world", "HELLO WORLD")]
    [InlineData("lower", "Hello WORLD", "hello world")]
    [InlineData("title", "helloWorld", "Hello World")]
    [InlineData("title", "HTTP server response", "Http Server Response")]
    [InlineData("title", "  foo__bar--baz  ", "Foo Bar Baz")]
    [InlineData("title", "don't stop", "Don't Stop")]
    [InlineData("camel", "hello world", "helloWorld")]
    [InlineData("camel", "HTTP server", "httpServer")]
    [InlineData("snake", "helloWorld", "hello_world")]
    [InlineData("snake", "HTTP server response", "http_server_response")]
    [InlineData("snake", "foo-bar baz", "foo_bar_baz")]
    [InlineData("kebab", "helloWorld", "hello-world")]
    [InlineData("kebab", "HTTP server response", "http-server-response")]
    public void CaseConversionsHandleSeparatorsAndAcronyms(string tool, string text, string expected) =>
        Assert.Equal(expected, Value(tool, text));

    [Fact]
    public void AcronymInsideCamelCaseSplitsCorrectly()
    {
        Assert.Equal("parse_http_response", Value("snake", "parseHTTPResponse"));
        Assert.Equal("parseHttpResponse", Value("camel", "parseHTTPResponse"));
    }

    [Theory]
    [InlineData("base64 encode hello", "base64-encode", "hello")]
    [InlineData("base64 decode aGVsbG8=", "base64-decode", "aGVsbG8=")]
    [InlineData("json minify { \"a\": 1 }", "json-minify", "{ \"a\": 1 }")]
    [InlineData("json format {}", "json-format", "{}")]
    [InlineData("upper hello world", "upper", "hello world")]
    [InlineData("hash sha256 abc", "sha256", "abc")]
    [InlineData("sha-1 abc", "sha1", "abc")]
    [InlineData("date to unix 2026-11-23T10:00:00Z", "iso-to-unix", "2026-11-23T10:00:00Z")]
    [InlineData("md5 hash hello", "md5", "hello")]
    [InlineData("hash md5 hello", "md5", "hello")]
    [InlineData("sha1 hash hello", "sha1", "hello")]
    [InlineData("sha-1 hash hello", "sha1", "hello")]
    [InlineData("hash sha1 hello", "sha1", "hello")]
    [InlineData("hash sha-1 hello", "sha1", "hello")]
    [InlineData("sha256 hash hello", "sha256", "hello")]
    [InlineData("sha-256 hash hello", "sha256", "hello")]
    [InlineData("hash sha256 hello", "sha256", "hello")]
    [InlineData("hash sha-256 hello", "sha256", "hello")]
    public void ExplicitPrefixesSelectTheToolAndArgument(string query, string id, string argument)
    {
        var match = DeveloperToolbox.Match(query);
        Assert.NotNull(match);
        Assert.Equal(id, match.Tool.Id);
        Assert.Equal(argument, match.Argument);
    }

    [Fact]
    public void BareToolsAreDiscoverableNotExecuted()
    {
        Assert.Null(DeveloperToolbox.Match("base64"));
        Assert.Null(DeveloperToolbox.Match("json"));
        Assert.Null(DeveloperToolbox.Match("base64 encode"));
        Assert.Null(DeveloperToolbox.Match("base64 encode "));
        Assert.Null(DeveloperToolbox.Match("  base64 encode "));
        Assert.NotNull(DeveloperToolbox.Match("guid"));
        Assert.Empty(DeveloperToolbox.Match("guid")!.Argument);
        Assert.Empty(DeveloperToolbox.Match("guid ")!.Argument);
        Assert.Contains(DeveloperToolbox.Discover("base64"), tool => tool.Id == "base64-encode");
        Assert.Contains(DeveloperToolbox.Discover("base64"), tool => tool.Id == "base64-decode");
        Assert.Equal(2, DeveloperToolbox.Discover("json").Count);
        Assert.Equal(3, DeveloperToolbox.Discover("hash").Count);
        Assert.Equal(DeveloperToolbox.All.Count, DeveloperToolbox.Discover("").Count);
        Assert.Empty(DeveloperToolbox.Discover("zzzz"));
    }

    [Theory]
    [InlineData("base64 encode  hello ", "base64-encode", " hello ")]
    [InlineData("base64 encode hello\n", "base64-encode", "hello\n")]
    [InlineData("url encode  a b ", "url-encode", " a b ")]
    [InlineData("  md5 abc", "md5", "abc")]
    public void MatchKeepsEveryCharacterAfterTheSinglePrefixSeparator(string query, string id, string argument)
    {
        var match = DeveloperToolbox.Match(query);
        Assert.NotNull(match);
        Assert.Equal(id, match.Tool.Id);
        Assert.Equal(argument, match.Argument);
    }

    [Fact]
    public void ToolInputPreservesLeadingAndTrailingUserWhitespace()
    {
        var encoded = DeveloperToolbox.Match("base64 encode  hello ");
        Assert.NotNull(encoded);
        Assert.Equal(" hello ", encoded.Argument);
        Assert.Equal("IGhlbGxvIA==", Value("base64-encode", encoded.Argument));
        Assert.NotEqual(Value("base64-encode", "hello"), Value("base64-encode", encoded.Argument));

        var url = DeveloperToolbox.Match("url encode  a b ");
        Assert.NotNull(url);
        Assert.Equal("%20a%20b%20", Value("url-encode", url.Argument));

        var hashed = DeveloperToolbox.Match("md5 hello\n");
        Assert.NotNull(hashed);
        Assert.Equal("hello\n", hashed.Argument);
        string expected = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(
            System.Text.Encoding.UTF8.GetBytes("hello\n"))).ToLowerInvariant();
        Assert.Equal(expected, Value("md5", hashed.Argument));
        Assert.NotEqual(Value("md5", "hello"), Value("md5", hashed.Argument));
    }

    [Fact]
    public void ToolInputIsBoundedAndUnknownToolsFail()
    {
        var tooLong = Output("md5", new string('a', DeveloperToolbox.MaxInputLength + 1));
        Assert.False(tooLong.Succeeded);
        Assert.Contains("too long", tooLong.Error);
        var unknown = Output("nope", "x");
        Assert.False(unknown.Succeeded);
        Assert.NotNull(unknown.Error);
    }
}
