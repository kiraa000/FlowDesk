using FlowDesk.Core.Focus;

namespace FlowDesk.Core.Tests;

public sealed class FocusSitesTests
{
    [Theory]
    [InlineData("https://www.YouTube.com/watch?x", "youtube.com")]
    [InlineData("youtube.com", "youtube.com")]
    [InlineData("*.youtube.com", "youtube.com")]
    [InlineData("WWW.Example.COM.", "example.com")]
    [InlineData("http://m.youtube.com:443/path", "m.youtube.com")]
    [InlineData("https://www.münchen.de/straße", "xn--mnchen-3ya.de")]
    [InlineData("  reddit.com  ", "reddit.com")]
    public void Normalize_accepts_common_forms(string input, string expected) =>
        Assert.Equal(expected, FocusSites.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("nodot")]
    [InlineData("has space.com")]
    [InlineData("https://")]
    [InlineData("https:///path")]
    [InlineData("127.0.0.1")]
    [InlineData("256.1.1.1")]
    [InlineData("user@youtube.com")]
    [InlineData("youtube..com")]
    [InlineData("-bad.com")]
    [InlineData("bad-.com")]
    public void Normalize_rejects_unusable_input(string? input) =>
        Assert.Null(FocusSites.Normalize(input));

    [Theory]
    [InlineData("youtube.com", "youtube.com", true)]
    [InlineData("m.youtube.com", "youtube.com", true)]
    [InlineData("M.YouTube.com", "youtube.com", true)]
    [InlineData("youtube.com.", "youtube.com", true)]
    [InlineData("notyoutube.com", "youtube.com", false)]
    [InlineData("youtube.com.evil.net", "youtube.com", false)]
    [InlineData("", "youtube.com", false)]
    [InlineData("youtube.com", "", false)]
    public void Matches_uses_exact_host_or_subdomain(string host, string domain, bool expected) =>
        Assert.Equal(expected, FocusSites.Matches(host, domain));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=1", "youtube.com")]
    [InlineData("youtube.com/watch?v=1", "youtube.com")]
    [InlineData("HTTPS://M.YOUTUBE.COM", "m.youtube.com")]
    [InlineData("https://youtube.com:443/", "youtube.com")]
    public void HostFromUrl_extracts_a_stored_host(string url, string expected) =>
        Assert.Equal(expected, FocusSites.HostFromUrl(url));

    [Theory]
    [InlineData("about:blank")]
    [InlineData("chrome://newtab")]
    [InlineData("search?q=youtube.com")]
    [InlineData("")]
    [InlineData(null)]
    public void HostFromUrl_ignores_non_web_values(string? url) =>
        Assert.Null(FocusSites.HostFromUrl(url));

    [Fact]
    public void NormalizeAll_drops_invalid_and_duplicates_keeping_order()
    {
        var result = FocusSites.NormalizeAll(["https://www.youtube.com/x", "YouTube.com", "bad", "reddit.com", ""]);
        Assert.Equal(["youtube.com", "reddit.com"], result);
    }
}
