using System.Globalization;
using System.Text.RegularExpressions;

namespace FlowDesk.Core.Palette;

/// <summary>Opaque or translucent sRGB colour. Alpha is 0-255, matching CSS 8-digit hex order #RRGGBBAA.</summary>
public readonly record struct RgbaColor(byte R, byte G, byte B, byte A)
{
    public bool IsOpaque => A == 255;
}

/// <summary>All textual equivalents of one colour. <see cref="Swatch"/> is the value an App can paint.</summary>
public sealed record ColorFormats(string Hex, string Rgb, string Hsl, RgbaColor Color)
{
    /// <summary>Hex value for a preview swatch; the App draws the rectangle, Core only supplies the value.</summary>
    public string Swatch => Hex;
}

/// <summary>
/// Parses <c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>, <c>rgb()/rgba()</c> and <c>hsl()/hsla()</c>.
/// All functions are pure and culture-invariant; invalid ranges return a specific error instead of a guess.
/// </summary>
public static class ColorConverter
{
    public const int MaxInputLength = 64;
    private static readonly Regex RgbPattern = new(@"^rgba?\s*\((.*)\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex HslPattern = new(@"^hsla?\s*\((.*)\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryConvert(string text, out ColorFormats? formats, out string? error)
    {
        if (!TryParse(text, out var color, out error)) { formats = null; return false; }
        formats = new(ToHex(color), ToRgb(color), ToHsl(color), color);
        return true;
    }

    public static bool TryParse(string? text, out RgbaColor color, out string? error)
    {
        color = default;
        text = (text ?? "").Trim();
        if (text.Length == 0) { error = "Enter a colour as #RRGGBB, rgb(0-255, 0-255, 0-255) or hsl(0-360, 0-100%, 0-100%)."; return false; }
        if (text.Length > MaxInputLength) { error = "Colour input is too long."; return false; }
        error = null;
        if (text[0] == '#') return TryHex(text, out color, out error);

        if (RgbPattern.Match(text) is { Success: true } rgb)
        {
            string inner = rgb.Groups[1].Value;
            if (HasEmptyCommaItem(inner)) { error = "RGB needs a value for every channel; remove the empty value around the comma."; return false; }
            string[] parts = Split(inner);
            if (parts.Length is not (3 or 4)) { error = "RGB needs 3 channels, plus optional alpha: rgb(12, 34, 56)."; return false; }
            if (!TryChannel(parts[0], out int r) || !TryChannel(parts[1], out int g) || !TryChannel(parts[2], out int b))
            { error = "RGB channels must be 0-255 or 0%-100%."; return false; }
            byte alpha = 255;
            if (parts.Length == 4 && !TryAlpha(parts[3], out alpha)) { error = "Alpha must be 0-1 or 0%-100%."; return false; }
            color = new((byte)r, (byte)g, (byte)b, alpha);
            return true;
        }

        if (HslPattern.Match(text) is { Success: true } hsl)
        {
            string inner = hsl.Groups[1].Value;
            if (HasEmptyCommaItem(inner)) { error = "HSL needs a value for every channel; remove the empty value around the comma."; return false; }
            string[] parts = Split(inner);
            if (parts.Length is not (3 or 4)) { error = "HSL needs hue, saturation and lightness, plus optional alpha: hsl(210, 50%, 40%)."; return false; }
            if (!TryHue(parts[0], out double hue)) { error = "Hue must be a number of degrees, for example 210."; return false; }
            if (!TryPercent(parts[1], out double saturation)) { error = "HSL saturation must be 0%-100%."; return false; }
            if (!TryPercent(parts[2], out double lightness)) { error = "HSL lightness must be 0%-100%."; return false; }
            byte alpha = 255;
            if (parts.Length == 4 && !TryAlpha(parts[3], out alpha)) { error = "Alpha must be 0-1 or 0%-100%."; return false; }
            color = FromHsl(hue, saturation, lightness, alpha);
            return true;
        }

        error = "Use #RGB, #RRGGBB, rgb(0-255, 0-255, 0-255) or hsl(0-360, 0-100%, 0-100%).";
        return false;
    }

    public static string ToHex(RgbaColor color) => color.IsOpaque
        ? $"#{color.R:X2}{color.G:X2}{color.B:X2}"
        : $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}";

    public static string ToRgb(RgbaColor color) => color.IsOpaque
        ? $"rgb({color.R}, {color.G}, {color.B})"
        : $"rgba({color.R}, {color.G}, {color.B}, {Number(color.A / 255.0)})";

    public static string ToHsl(RgbaColor color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double lightness = (max + min) / 2.0, hue = 0, saturation = 0;
        if (max != min)
        {
            double delta = max - min;
            saturation = lightness > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
            hue = max == r ? (g - b) / delta + (g < b ? 6 : 0) : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
            hue *= 60;
        }
        string body = $"{Whole(hue)}, {Whole(saturation * 100)}%, {Whole(lightness * 100)}%";
        return color.IsOpaque ? $"hsl({body})" : $"hsla({body}, {Number(color.A / 255.0)})";
    }

    private static bool TryHex(string text, out RgbaColor color, out string? error)
    {
        color = default;
        string body = text[1..];
        if (body.Length is not (3 or 4 or 6 or 8) || !body.All(Uri.IsHexDigit))
        {
            error = "Hex colours need 3, 4, 6 or 8 hex digits, for example #1E90FF.";
            return false;
        }
        byte[] parts = [0, 0, 0, 255];
        if (body.Length is 3 or 4)
        {
            for (int i = 0; i < body.Length; i++) parts[i] = (byte)(Convert.ToInt32(body[i].ToString(), 16) * 17);
        }
        else
        {
            for (int i = 0; i < body.Length / 2; i++) parts[i] = Convert.ToByte(body.Substring(i * 2, 2), 16);
        }
        color = new(parts[0], parts[1], parts[2], parts[3]);
        error = null;
        return true;
    }

    private static bool TryChannel(string part, out int value)
    {
        value = 0;
        if (part.EndsWith('%'))
        {
            if (!TryPercent(part, out double percent)) return false;
            value = Scale(percent);
            return true;
        }
        if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number) || number < 0 || number > 255) return false;
        value = (int)Math.Round(number, MidpointRounding.AwayFromZero);
        return true;
    }

    private static bool TryAlpha(string part, out byte alpha)
    {
        alpha = 255;
        if (part.EndsWith('%'))
        {
            if (!TryPercent(part, out double percent)) return false;
            alpha = Scale(percent);
            return true;
        }
        if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number) || number < 0 || number > 1) return false;
        alpha = (byte)Math.Clamp((int)Math.Round(number * 255, MidpointRounding.AwayFromZero), 0, 255);
        return true;
    }

    private static bool TryPercent(string part, out double value)
    {
        value = 0;
        if (!part.EndsWith('%')) return false;
        return double.TryParse(part[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            double.IsFinite(value) && value is >= 0 and <= 100;
    }

    private static bool TryHue(string part, out double value)
    {
        value = 0;
        if (part.EndsWith("deg", StringComparison.OrdinalIgnoreCase)) part = part[..^3];
        else if (part.EndsWith('°')) part = part[..^1];
        if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)) return false;
        value = ((value % 360) + 360) % 360;
        return true;
    }

    /// <summary>True for comma lists with a missing value: a leading/trailing comma or two commas with only space between.</summary>
    private static bool HasEmptyCommaItem(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed[0] == ',' || trimmed[^1] == ',') return true;
        return Regex.IsMatch(trimmed, @",\s*,", RegexOptions.CultureInvariant);
    }

    private static string[] Split(string text) => text.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static byte Scale(double percent) => (byte)Math.Clamp((int)Math.Round(percent * 255 / 100, MidpointRounding.AwayFromZero), 0, 255);

    private static RgbaColor FromHsl(double hue, double saturation, double lightness, byte alpha)
    {
        double h = (((hue % 360) + 360) % 360) / 360.0, s = saturation / 100, l = lightness / 100;
        if (s == 0)
        {
            byte gray = ToByte(l);
            return new(gray, gray, gray, alpha);
        }
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        return new(ToByte(Hue(p, q, h + 1.0 / 3)), ToByte(Hue(p, q, h)), ToByte(Hue(p, q, h - 1.0 / 3)), alpha);
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255, MidpointRounding.AwayFromZero), 0, 255);

    private static string Number(double value)
    {
        if (Math.Abs(value) < 0.0005) value = 0;
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>CSS hsl() channels are whole numbers; round half away from zero and never render "-0".</summary>
    private static string Whole(double value)
    {
        double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return (rounded == 0 ? 0 : rounded).ToString("0", CultureInfo.InvariantCulture);
    }
}
