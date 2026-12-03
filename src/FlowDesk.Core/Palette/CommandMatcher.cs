using System.Globalization;
using System.Text;

namespace FlowDesk.Core.Palette;

public static class CommandMatcher
{
    public sealed record Result(double Score, IReadOnlyList<MatchRange> Highlights);
    /// <summary>One typo at a word start beats scattered letters (100) but never a real substring (200+); two typos rank below.</summary>
    public const double TypoScore = 120, TwoTypoScore = 70;
    private sealed record Folded(string Text, int[] Starts, int[] Ends);
    private static Folded Fold(string text)
    {
        var result = new StringBuilder(); var starts = new List<int>(); var ends = new List<int>();
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement(); int start = elements.ElementIndex;
            foreach (char c in element.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
                result.Append(char.ToUpperInvariant(c)); starts.Add(start); ends.Add(start + element.Length);
            }
        }
        return new(result.ToString(), starts.ToArray(), ends.ToArray());
    }
    public static Result Match(string text, string query, bool allowFuzzy = true)
    {
        var value = Fold(text); string q = Fold(query.Trim()).Text;
        if (q.Length == 0) return new(0, []);
        string t = value.Text; var indices = new List<int>(); double score;
        bool WordStart(int i) => i == 0 || !char.IsLetterOrDigit(t[i - 1]);
        int offset = t.IndexOf(q, StringComparison.Ordinal);
        // File names/paths need actual contiguous text, not initials or scattered letters.
        if (!allowFuzzy && offset < 0) return new(0, []);
        if (offset == 0) { score = 500; indices.AddRange(Enumerable.Range(0, q.Length)); }
        else if (offset >= 0 && WordStart(offset)) { score = 400; indices.AddRange(Enumerable.Range(offset, q.Length)); }
        else
        {
            var words = Enumerable.Range(0, t.Length).Where(i => WordStart(i) && char.IsLetterOrDigit(t[i])).ToArray();
            string initials = new(words.Select(i => t[i]).ToArray());
            int acronym = initials.IndexOf(q, StringComparison.Ordinal);
            if (allowFuzzy && acronym >= 0) { score = 300; indices.AddRange(words.Skip(acronym).Take(q.Length)); }
            else if (offset >= 0) { score = 200; indices.AddRange(Enumerable.Range(offset, q.Length)); }
            else
            {
                if (!allowFuzzy) return new(0, []);
                // Typo tier: a wrong, missing, extra or swapped letter at the start of a word. One typo beats
                // letters scattered over other words; two typos rank below them.
                var typo = Typo(t, q, WordStart);
                if (typo is { Distance: 1 } one) { score = TypoScore; indices.AddRange(Enumerable.Range(one.Start, one.Length)); }
                else if (Scattered(t, q, indices)) score = 100;
                else if (typo is { } two) { indices.Clear(); score = TwoTypoScore; indices.AddRange(Enumerable.Range(two.Start, two.Length)); }
                else return new(0, []);
            }
        }
        // Small within-tier bonuses never overturn the five matching tiers.
        score += 20.0 / (1 + Math.Max(0, t.Length - q.Length)) + 10.0 / (1 + Math.Max(0, indices[^1] - indices[0] + 1 - q.Length));
        var ranges = new List<MatchRange>();
        foreach (int i in indices)
        {
            int start = value.Starts[i], end = value.Ends[i];
            if (ranges.Count > 0 && start <= ranges[^1].Start + ranges[^1].Length)
            { var last = ranges[^1]; ranges[^1] = new(last.Start, Math.Max(end, last.Start + last.Length) - last.Start); }
            else ranges.Add(new(start, end - start));
        }
        return new(score, ranges);
    }

    /// <summary>Score of a file or text name against a mistyped query; 0 when it is not a near match.</summary>
    public static Result TypoMatch(string text, string query)
    {
        var exact = Match(text, query, allowFuzzy: false);
        if (exact.Score > 0) return exact;
        var value = Fold(text); string q = Fold(query.Trim()).Text, t = value.Text;
        if (q.Length == 0 || Typo(t, q, i => i == 0 || !char.IsLetterOrDigit(t[i - 1])) is not { } typo) return new(0, []);
        int start = value.Starts[typo.Start], end = value.Ends[typo.Start + typo.Length - 1];
        return new((typo.Distance == 1 ? TypoScore : TwoTypoScore) + 20.0 / (1 + Math.Max(0, t.Length - q.Length)), [new(start, end - start)]);
    }

    private static bool Scattered(string t, string q, List<int> indices)
    {
        if (t.Length > 64) return false;
        int at = 0;
        foreach (char c in q) { int found = t.IndexOf(c, at); if (found < 0) return false; indices.Add(found); at = found + 1; }
        return indices[^1] - indices[0] + 1 <= q.Length * 3;
    }

    private static (int Start, int Length, int Distance)? Typo(string t, string q, Func<int, bool> wordStart)
    {
        int max = FuzzyText.Allowed(q.Length);
        if (max == 0 || t.Length > 256) return null;
        (int Start, int Length, int Distance)? best = null;
        for (int i = 0; i < t.Length; i++)
        {
            if (!char.IsLetterOrDigit(t[i]) || !wordStart(i)) continue;
            for (int length = Math.Max(1, q.Length - max); length <= q.Length + max && i + length <= t.Length; length++)
            {
                int distance = FuzzyText.Distance(q, t.Substring(i, length), max);
                if (distance > max) continue;
                if (best is null || distance < best.Value.Distance || distance == best.Value.Distance && Math.Abs(length - q.Length) < Math.Abs(best.Value.Length - q.Length))
                    best = (i, length, distance);
            }
        }
        return best;
    }
}
