namespace FlowDesk.Core.Palette;

/// <summary>
/// Small typo tolerance shared by the palette: one mistake from 4 characters, two from 8.
/// A mistake is a wrong, missing, extra or swapped character (optimal string alignment distance).
/// </summary>
public static class FuzzyText
{
    public const int MinLength = 4, MaxLength = 32;

    /// <summary>How many mistakes a query of this length may contain; 0 means typos are not tolerated.</summary>
    public static int Allowed(int length) => length < MinLength || length > MaxLength ? 0 : length >= 8 ? 2 : 1;

    /// <summary>Distance between two strings, or <paramref name="max"/> + 1 as soon as it is known to be larger.</summary>
    public static int Distance(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        int n = a.Length, m = b.Length;
        var previous2 = new int[m + 1];
        var previous = new int[m + 1];
        var current = new int[m + 1];
        for (int j = 0; j <= m; j++) previous[j] = j;
        for (int i = 1; i <= n; i++)
        {
            current[0] = i;
            int best = current[0];
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int value = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) value = Math.Min(value, previous2[j - 2] + 1);
                current[j] = value;
                if (value < best) best = value;
            }
            if (best > max) return max + 1;
            (previous2, previous, current) = (previous, current, previous2);
        }
        return Math.Min(previous[m], max + 1);
    }

    /// <summary>
    /// Single-word patterns that cover one mistake in <paramref name="query"/>: '?' stands for any one character.
    /// Empty for short, long or multi-word queries and for characters a search backend would treat as syntax.
    /// </summary>
    public static IReadOnlyList<string> OneMistakePatterns(string? query)
    {
        string q = (query ?? "").Trim().ToLowerInvariant();
        if (Allowed(q.Length) == 0 || !q.All(c => char.IsLetterOrDigit(c) || c is '-' or '.' or '_')) return [];
        var patterns = new List<string>();
        for (int i = 0; i < q.Length; i++)
        {
            patterns.Add(q[..i] + "?" + q[(i + 1)..]);            // wrong character
            if (q.Length - 1 >= MinLength - 1) patterns.Add(q[..i] + q[(i + 1)..]); // extra character typed
            patterns.Add(q[..i] + "?" + q[i..]);                  // character left out
            if (i + 1 < q.Length && q[i] != q[i + 1])             // two characters swapped
                patterns.Add(q[..i] + q[i + 1] + q[i] + q[(i + 2)..]);
        }
        return patterns.Distinct(StringComparer.Ordinal).Where(p => p != q).ToArray();
    }
}
