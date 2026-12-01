using System.Globalization;

namespace FlowDesk.Core.Focus;

/// <summary>
/// Website rules for Focus Mode. Domains are stored as lower-case ASCII (punycode for IDNs) without a
/// scheme, path, port or a leading "www."/"*.". Pure and UI-free so it is easy to test.
/// </summary>
public static class FocusSites
{
    private static readonly IdnMapping Idn = new();

    /// <summary>Returns the stored domain form, or null when the text is not a usable website.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        string text = input.Trim();
        if (text.Any(char.IsWhiteSpace)) return null;
        // A site rule never carries credentials or an IPv6 literal.
        if (text.Contains('@') || text.Contains('[')) return null;

        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) text = text[(scheme + 3)..];
        else if (text.StartsWith("//", StringComparison.Ordinal)) text = text[2..];

        int cut = text.IndexOfAny(['/', '?', '#']);
        if (cut >= 0) text = text[..cut];

        // Drop a port; a colon left in the host itself is not a valid domain.
        int colon = text.LastIndexOf(':');
        if (colon > 0) text = text[..colon];
        if (text.Contains(':')) return null;

        text = text.Trim().TrimEnd('.').TrimStart('.');
        while (text.StartsWith("*.", StringComparison.Ordinal)) text = text[2..];
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = text[4..];
        text = text.TrimStart('.');
        if (text.Length == 0 || text.Contains("..", StringComparison.Ordinal)) return null;

        string ascii;
        try { ascii = Idn.GetAscii(text).ToLowerInvariant(); }
        catch (ArgumentException) { return null; }

        string[] labels = ascii.Split('.');
        if (labels.Length < 2) return null;
        foreach (string label in labels)
            if (!IsLabel(label)) return null;
        // An address made of numbers only is not a website rule (and avoids blocking by IP).
        if (labels[^1].All(char.IsAsciiDigit)) return null;
        return ascii;
    }

    private static bool IsLabel(string label) =>
        label.Length is > 0 and <= 63 &&
        label[0] != '-' && label[^1] != '-' &&
        label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>Host part of an address-bar value, in stored form; null when it has no usable host.</summary>
    public static string? HostFromUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string text = value.Trim();
        if (text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        try
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
            if (uri.Scheme is not ("http" or "https")) return null;
            if (string.IsNullOrEmpty(uri.Host)) return null;
            return Normalize(uri.IdnHost);
        }
        catch (UriFormatException) { return null; }
    }

    /// <summary>True when the host is the domain itself or a subdomain of it.</summary>
    public static bool Matches(string? host, string? domain)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(domain)) return false;
        string h = host.Trim().TrimEnd('.').ToLowerInvariant();
        string d = domain.Trim().TrimEnd('.').ToLowerInvariant();
        if (d.Length == 0 || h.Length == 0) return false;
        return h == d || h.EndsWith("." + d, StringComparison.Ordinal);
    }

    /// <summary>Normalizes, drops invalid entries and de-duplicates while keeping the first order.</summary>
    public static List<string> NormalizeAll(IEnumerable<string?> values)
    {
        var result = new List<string>();
        foreach (string? value in values)
            if (Normalize(value) is { } domain && !result.Contains(domain, StringComparer.Ordinal))
                result.Add(domain);
        return result;
    }
}
