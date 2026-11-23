using System.Globalization;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class ColorConverterTests
{
    private static ColorFormats Convert(string text)
    {
        Assert.True(ColorConverter.TryConvert(text, out var formats, out string? error), error);
        return formats!;
    }

    [Fact]
    public void HexRgbAndHslParseToTheSameColour()
    {
        var fromHex = Convert("#F00");
        Assert.Equal("#FF0000", fromHex.Hex);
        Assert.Equal("rgb(255, 0, 0)", fromHex.Rgb);
        Assert.Equal("hsl(0, 100%, 50%)", fromHex.Hsl);
        Assert.Equal("#FF0000", fromHex.Swatch);

        var fromRgb = Convert("rgb(0, 128, 255)");
        Assert.Equal("#0080FF", fromRgb.Hex);
        Assert.Equal("rgb(0, 128, 255)", fromRgb.Rgb);
        AssertHslClose("#0080FF", fromRgb.Hsl);

        var fromHsl = Convert("hsl(120, 100%, 25%)");
        Assert.Equal("#008000", fromHsl.Hex);
        Assert.Equal("rgb(0, 128, 0)", fromHsl.Rgb);
    }

    [Fact]
    public void AlphaIsRenderedConsistently()
    {
        var fromHex = Convert("#FF000080");
        Assert.Equal("#FF000080", fromHex.Hex);
        Assert.Equal("rgba(255, 0, 0, 0.502)", fromHex.Rgb);
        Assert.StartsWith("hsla(", fromHex.Hsl);

        var fromRgba = Convert("rgba(255, 0, 0, 0.5)");
        Assert.Equal("#FF000080", fromRgba.Hex);
        var fromHsla = Convert("hsla(0, 100%, 50%, 25%)");
        Assert.Equal("#FF000040", fromHsla.Hex);
    }

    [Fact]
    public void HslOutputUsesWholeNumbers()
    {
        Assert.Equal("hsl(210, 100%, 56%)", Convert("#1E90FF").Hsl);
        Assert.Equal("hsl(0, 0%, 50%)", Convert("#808080").Hsl);
        Assert.Matches(@"^hsla?\(\d+, \d+%, \d+%(, [\d.]+)?\)$", Convert("#FF000080").Hsl);
        Assert.True(ColorConverter.TryConvert("hsl(126.316, 90.476%, 41.176%)", out _, out _));
    }

    [Fact]
    public void GrayscaleIsMinimalHueAndZeroSaturation()
    {
        var gray = Convert("#808080");
        Assert.Equal("rgb(128, 128, 128)", gray.Rgb);
        Assert.Equal("hsl(0, 0%, 50%)", gray.Hsl);
        AssertHslClose("#808080", gray.Hsl);
    }

    [Theory]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#808080")]
    [InlineData("#1E90FF")]
    [InlineData("#123456")]
    [InlineData("#ABCDEF")]
    [InlineData("#FF000080")]
    public void EveryTextualFormRoundTrips(string hex)
    {
        var formats = Convert(hex);
        Assert.Equal(hex, Convert(formats.Hex).Hex);
        Assert.Equal(hex, Convert(formats.Rgb).Hex);
        // Whole-number hsl() output is CSS-style and may lose up to a rounding step per channel.
        AssertHslClose(hex, formats.Hsl);
    }

    private static void AssertHslClose(string hex, string hsl)
    {
        var expected = Convert(hex).Color;
        var actual = Convert(hsl).Color;
        Assert.InRange(Math.Abs(expected.R - actual.R), 0, 2);
        Assert.InRange(Math.Abs(expected.G - actual.G), 0, 2);
        Assert.InRange(Math.Abs(expected.B - actual.B), 0, 2);
        Assert.Equal(expected.A, actual.A);
    }

    [Theory]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(256, 0, 0)")]
    [InlineData("rgb(-1, 0, 0)")]
    [InlineData("rgb(1, 2)")]
    [InlineData("rgb(1,,2,3)")]
    [InlineData("rgb(1, 2, 3,)")]
    [InlineData("rgb(,1,2,3)")]
    [InlineData("rgb(1, 2,, 3)")]
    [InlineData("hsl(0,,50%,50%)")]
    [InlineData("hsl(,0,50%,50%)")]
    [InlineData("hsl(0, 50%, 50%,)")]
    [InlineData("hsl(0, 101%, 50%)")]
    [InlineData("hsl(0, 50, 50)")]
    [InlineData("hsla(0, 50%, 50%, 1.5)")]
    [InlineData("rgba(1, 2, 3, -0.1)")]
    [InlineData("not a colour")]
    [InlineData("")]
    public void InvalidValuesAreRejectedWithAnError(string input)
    {
        Assert.False(ColorConverter.TryConvert(input, out var formats, out string? error));
        Assert.Null(formats);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void CommaAndSpaceOnlySeparatorsStillParse()
    {
        Assert.Equal("#0C2238", Convert("rgb(12, 34, 56)").Hex);
        Assert.Equal("#0C2238", Convert("rgb(12 34 56)").Hex);
        Assert.Equal("#008000", Convert("hsl(120 100% 25%)").Hex);
        Assert.Equal("#FF000080", Convert("rgba(255, 0, 0 , 0.5)").Hex);
    }

    [Fact]
    public void HueWrapsAndRangesAreValidated()
    {
        Assert.Equal("#FF0000", Convert("hsl(360, 100%, 50%)").Hex);
        Assert.Equal("#0000FF", Convert("hsl(-120, 100%, 50%)").Hex);
        Assert.True(ColorConverter.TryConvert("hsl(720, 100%, 50%)", out _, out _));
        Assert.True(ColorConverter.TryConvert("hsl(210, 50%, 40%)", out _, out _));
        Assert.True(ColorConverter.TryConvert("rgb(100%, 0%, 50%)", out var percent, out _));
        Assert.Equal("#FF0080", percent!.Hex);
    }

    [Fact]
    public void ParsingIgnoresCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("#0C2238", Convert("rgb(12, 34, 56)").Hex);
            Assert.Equal("#0C2238", Convert("#0C2238").Hex);
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public void InputLengthIsBounded()
    {
        Assert.False(ColorConverter.TryConvert(new string('#', ColorConverter.MaxInputLength + 1), out _, out _));
    }
}
