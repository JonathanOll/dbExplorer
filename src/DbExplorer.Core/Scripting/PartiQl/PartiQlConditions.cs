namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>
/// Token helpers shared by the scan detector, the write guard and the key analyser: the one WHERE conjunct splitter and the
/// one "name = literal" matcher. Lexical only, never throws on well-formed token lists.
/// </summary>
internal static class PartiQlConditions
{
    /// <summary>
    /// Splits the tokens from <paramref name="i"/> (just after <c>WHERE</c>) into top-level <c>AND</c> conjuncts (half-open token
    /// ranges). Null when a top-level <c>OR</c> is found. Stops at <c>;</c>, an unmatched closing bracket, <c>ORDER</c>, <c>LIMIT</c>
    /// or <c>GROUP</c>. The <c>AND</c> of a <c>BETWEEN x AND y</c> does not split.
    /// </summary>
    public static List<(int From, int To)>? SplitConjuncts(string text, List<PartiQlToken> t, int i)
    {
        var conjuncts = new List<(int From, int To)>();
        var depth = 0;
        var from = i;
        var pendingBetween = false;
        for (; i < t.Count; i++)
        {
            var tok = t[i];
            if (tok.Kind == PartiQlTokenKind.Semicolon) break;
            if (IsOpen(text, tok)) { depth++; continue; }
            if (IsClose(text, tok))
            {
                if (--depth < 0) break;   // closes the EXISTS wrapper
                continue;
            }
            if (depth != 0 || tok.Kind != PartiQlTokenKind.Word) continue;
            if (IsWord(text, tok, "OR")) return null;
            if (IsWord(text, tok, "ORDER") || IsWord(text, tok, "LIMIT") || IsWord(text, tok, "GROUP")) break;
            if (IsWord(text, tok, "BETWEEN")) pendingBetween = true;
            else if (IsWord(text, tok, "AND"))
            {
                if (pendingBetween) { pendingBetween = false; continue; }
                conjuncts.Add((from, i));
                from = i + 1;
            }
        }
        conjuncts.Add((from, i));
        return conjuncts;
    }

    /// <summary>Matches an optionally alias-prefixed name at <paramref name="from"/>; returns the index after it, or -1.</summary>
    public static int MatchName(string text, List<PartiQlToken> t, int from, int to, string name, string? alias, string table)
    {
        var i = from;
        if (i + 2 < to && Is(text, t[i + 1], '.') && NameOf(text, t[i]) is { } prefix
            && (prefix == alias || (alias is null && prefix == table)) && NameOf(text, t[i + 2]) is not null)
            i += 2;
        if (i >= to || NameOf(text, t[i]) is not { } found || !string.Equals(found, name, StringComparison.Ordinal)) return -1;
        // A name followed by "." is a nested path, not the key.
        if (i + 1 < to && Is(text, t[i + 1], '.')) return -1;
        return i + 1;
    }

    /// <summary>True when the conjunct is <c>name = literal</c> or <c>literal = name</c> (equality only).</summary>
    public static bool IsEquality(string text, List<PartiQlToken> t, int from, int to, string name, string? alias, string table)
    {
        var after = MatchName(text, t, from, to, name, alias, table);
        if (after >= 0 && after < to && Is(text, t[after], '=') && IsLiteral(text, t, after + 1, to)) return true;
        return IsReversedEquality(text, t, from, to, name, alias, table);
    }

    /// <summary><c>literal = name</c>.</summary>
    public static bool IsReversedEquality(string text, List<PartiQlToken> t, int from, int to, string name, string? alias, string table)
    {
        for (var eq = from; eq < to; eq++)
        {
            if (!Is(text, t[eq], '=')) continue;
            if (eq > from && (Is(text, t[eq - 1], '<') || Is(text, t[eq - 1], '>') || Is(text, t[eq - 1], '!'))) continue;
            if (IsLiteral(text, t, from, eq) && MatchName(text, t, eq + 1, to, name, alias, table) == to) return true;
            break;
        }
        return false;
    }

    /// <summary>True when the tokens in the range are a non-empty literal: strings, parameters, numbers; no name or word.</summary>
    public static bool IsLiteral(string text, List<PartiQlToken> t, int from, int to, bool allowComma = false)
    {
        if (from >= to) return false;
        for (var i = from; i < to; i++)
        {
            var tok = t[i];
            switch (tok.Kind)
            {
                case PartiQlTokenKind.String:
                case PartiQlTokenKind.Parameter:
                    break;
                case PartiQlTokenKind.Other:
                    if (Is(text, tok, ',') && !allowComma) return false;
                    if (Is(text, tok, '=') || Is(text, tok, '<') || Is(text, tok, '>') || Is(text, tok, '!')) return false;
                    break;
                case PartiQlTokenKind.Word:
                    // Only the exponent of a number (1E+125): glued to a digit.
                    if (i > from && t[i - 1].End == tok.Start && char.IsDigit(text[t[i - 1].Start])) break;
                    return false;
                default:
                    return false;
            }
        }
        return true;
    }

    public static string? NameOf(string text, PartiQlToken tok) => tok.Kind switch
    {
        PartiQlTokenKind.Word => text[tok.Start..tok.End],
        PartiQlTokenKind.QuotedName when !tok.Unterminated => text[(tok.Start + 1)..(tok.End - 1)].Replace("\"\"", "\""),
        _ => null,
    };

    public static bool Is(string text, PartiQlToken tok, char c) => tok.Kind is PartiQlTokenKind.Other && text[tok.Start] == c;

    public static bool IsOpen(string text, PartiQlToken tok) => Is(text, tok, '(') || Is(text, tok, '[') || Is(text, tok, '{');

    public static bool IsClose(string text, PartiQlToken tok) => Is(text, tok, ')') || Is(text, tok, ']') || Is(text, tok, '}');

    public static bool IsWord(string text, PartiQlToken tok, string word) =>
        tok.Kind == PartiQlTokenKind.Word && tok.End - tok.Start == word.Length
        && string.Compare(text, tok.Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;
}
