using DbExplorer.Core.Metadata;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// How well a typed prefix matches a completion candidate, best first: the name starts with it, it is made of the starts of
/// the name's words ("oi" or "ordit" for order_items, "OD" for OrderDetails), it occurs inside the name, or its letters only
/// appear in order (fuzzy). Null when it does not match at all.
/// </summary>
public static class CompletionMatch
{
    public const int Prefix = 0, WordStart = 1, Substring = 2, Fuzzy = 3;

    /// <summary>The tier and, for the fuzzy tier, the <see cref="FuzzyMatcher"/> score (higher is better).</summary>
    public static (int Tier, int Score)? Of(string typed, string candidate)
    {
        if (typed.Length == 0 || candidate.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return (Prefix, 0);
        if (typed.Length > candidate.Length) return null;
        if (IsWordStart(typed, candidate)) return (WordStart, 0);
        if (candidate.Contains(typed, StringComparison.OrdinalIgnoreCase)) return (Substring, 0);
        return FuzzyMatcher.Score(typed, candidate) is { } score ? (Fuzzy, score) : null;
    }

    /// <summary>True when <paramref name="typed"/> is a run of prefixes of successive words of <paramref name="candidate"/> (words may be skipped).</summary>
    public static bool IsWordStart(string typed, string candidate)
    {
        if (typed.Length > 16) return false;   // the search backtracks: keep it to what a person types as an abbreviation
        Span<int> starts = stackalloc int[Math.Min(candidate.Length, 64)];
        var count = 0;
        for (var i = 0; i < candidate.Length && count < starts.Length; i++)
            if (StartsWord(candidate, i)) starts[count++] = i;
        return Match(typed, 0, candidate, starts[..count], 0);
    }

    private static bool StartsWord(string s, int i)
    {
        var c = s[i];
        if (!char.IsLetterOrDigit(c)) return false;
        if (i == 0) return true;
        var p = s[i - 1];
        return !char.IsLetterOrDigit(p)
               || (char.IsUpper(c) && char.IsLower(p))
               || (char.IsDigit(c) != char.IsDigit(p));
    }

    private static bool Match(string q, int qi, string s, ReadOnlySpan<int> starts, int wi)
    {
        if (qi == q.Length) return true;
        for (var w = wi; w < starts.Length; w++)
        {
            var end = w + 1 < starts.Length ? starts[w + 1] : s.Length;
            var common = 0;
            while (qi + common < q.Length && starts[w] + common < end
                   && char.ToLowerInvariant(q[qi + common]) == char.ToLowerInvariant(s[starts[w] + common]))
                common++;
            for (var take = common; take >= 1; take--)
                if (Match(q, qi + take, s, starts, w + 1)) return true;
        }
        return false;
    }
}
