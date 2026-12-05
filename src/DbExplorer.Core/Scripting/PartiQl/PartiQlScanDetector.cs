using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>The table (and optional index) named by the first <c>FROM</c> of a statement.</summary>
public sealed record PartiQlSource(string Table, string? Index);

public enum ScanVerdict { NotASelect, Keyed, Scan, Unknown }

/// <summary>
/// Tells whether a PartiQL SELECT reads by partition key or scans the table. Conservative on purpose: a false "keyed" hides a
/// costly scan, a false "scan" is only noise, so anything that is not a plain <c>pk = value</c> / <c>pk IN [...]</c> top-level
/// conjunct counts as a scan. Lexical only; never describes a table and never throws.
/// </summary>
public static class PartiQlScanDetector
{
    private static readonly HashSet<string> ClauseWords = new(StringComparer.OrdinalIgnoreCase)
        { "WHERE", "ORDER", "LIMIT", "GROUP", "HAVING", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "ON", "UNION" };

    private sealed record Parsed(string Text, List<PartiQlToken> Tokens, PartiQlSource Source, string? Alias, int After);

    /// <summary>The table and index of the first <c>FROM</c> (an <c>EXISTS(SELECT ...)</c> wrapper is looked through), or null.</summary>
    public static PartiQlSource? SourceOf(string statement)
    {
        try { return Parse(statement)?.Source; }
        catch (Exception) { return null; }
    }

    /// <param name="statement">One statement.</param>
    /// <param name="description">The cached description of the source table, or null when unknown.</param>
    public static ScanVerdict Analyze(string statement, TableDescription? description)
    {
        try
        {
            var t = PartiQlLexer.Tokenize(statement);
            if (SelectStart(statement, t) < 0) return ScanVerdict.NotASelect;
            if (description is null) return ScanVerdict.Unknown;
            if (t.Any(x => x.Unterminated)) return ScanVerdict.Unknown;
            var p = Parse(statement);
            if (p is null) return ScanVerdict.Unknown;

            IReadOnlyList<KeyAttribute> keys = description.Keys;
            if (p.Source.Index is not null)
            {
                var index = description.Indexes.FirstOrDefault(i => string.Equals(i.Name, p.Source.Index, StringComparison.Ordinal));
                if (index is null) return ScanVerdict.Unknown;
                keys = index.Keys;
            }
            var pk = keys.FirstOrDefault(k => k.Role == KeyRole.Partition)?.Name;
            if (pk is null) return ScanVerdict.Unknown;

            return HasKeyedConjunct(p, pk) ? ScanVerdict.Keyed : ScanVerdict.Scan;
        }
        catch (Exception)
        {
            return ScanVerdict.Unknown;
        }
    }

    /// <summary>Index of the first token after an optional <c>EXISTS (</c> when the text is a SELECT, else -1.</summary>
    private static int SelectStart(string text, List<PartiQlToken> t)
    {
        if (t.Count == 0) return -1;
        if (IsWord(text, t[0], "SELECT")) return 0;
        if (t.Count >= 3 && IsWord(text, t[0], "EXISTS") && Is(text, t[1], '(') && IsWord(text, t[2], "SELECT")) return 2;
        return -1;
    }

    private static Parsed? Parse(string text)
    {
        var t = PartiQlLexer.Tokenize(text);
        var start = Math.Max(SelectStart(text, t), 0);
        var depth = 0;
        for (var i = start; i < t.Count; i++)
        {
            var tok = t[i];
            if (tok.Kind == PartiQlTokenKind.Semicolon) return null;
            if (IsOpen(text, tok)) depth++;
            else if (IsClose(text, tok))
            {
                if (--depth < 0) return null;
            }
            else if (depth == 0 && IsWord(text, tok, "FROM"))
                return ParseSource(text, t, i);
        }
        return null;
    }

    private static Parsed? ParseSource(string text, List<PartiQlToken> t, int from)
    {
        var i = from + 1;
        if (i >= t.Count || NameOf(text, t[i]) is not { } table) return null;
        i++;
        string? index = null;
        if (i + 1 < t.Count && Is(text, t[i], '.') && NameOf(text, t[i + 1]) is { } idx) { index = idx; i += 2; }

        string? alias = null;
        if (i + 1 < t.Count && IsWord(text, t[i], "AS") && NameOf(text, t[i + 1]) is { } a1) { alias = a1; i += 2; }
        else if (i < t.Count && NameOf(text, t[i]) is { } a2 && !(t[i].Kind == PartiQlTokenKind.Word && ClauseWords.Contains(a2))) { alias = a2; i++; }
        return new Parsed(text, t, new PartiQlSource(table, index), alias, i);
    }

    private static bool HasKeyedConjunct(Parsed p, string pk)
    {
        var text = p.Text;
        var t = p.Tokens;
        var i = p.After;
        // Only a WHERE right after the source is understood; anything else counts as a scan.
        if (i >= t.Count || !IsWord(text, t[i], "WHERE")) return false;
        i++;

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
            if (IsWord(text, tok, "OR")) return false;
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
        return conjuncts.Any(c => IsKeyCondition(p, c.From, c.To, pk));
    }

    private static bool IsKeyCondition(Parsed p, int from, int to, string pk)
    {
        var text = p.Text;
        var t = p.Tokens;
        // pk = value, pk IN [...]
        var after = MatchName(p, from, to, pk);
        if (after >= 0 && after < to)
        {
            if (Is(text, t[after], '=') && IsLiteral(text, t, after + 1, to)) return true;
            if (IsWord(text, t[after], "IN") && after + 1 < to)
            {
                var open = t[after + 1];
                var close = Is(text, open, '[') ? ']' : Is(text, open, '(') ? ')' : '\0';
                if (close != '\0' && Is(text, t[to - 1], close) && IsLiteral(text, t, after + 2, to - 1, allowComma: true)) return true;
            }
        }
        // value = pk
        for (var eq = from; eq < to; eq++)
        {
            if (!Is(text, t[eq], '=')) continue;
            if (eq > from && (Is(text, t[eq - 1], '<') || Is(text, t[eq - 1], '>') || Is(text, t[eq - 1], '!'))) continue;
            if (IsLiteral(text, t, from, eq) && MatchName(p, eq + 1, to, pk) == to) return true;
            break;
        }
        return false;
    }

    /// <summary>Matches an optionally alias-prefixed key name at <paramref name="from"/>; returns the index after it, or -1.</summary>
    private static int MatchName(Parsed p, int from, int to, string pk)
    {
        var text = p.Text;
        var t = p.Tokens;
        var i = from;
        if (i + 2 < to && Is(text, t[i + 1], '.') && NameOf(text, t[i]) is { } prefix
            && (prefix == p.Alias || (p.Alias is null && prefix == p.Source.Table)) && NameOf(text, t[i + 2]) is not null)
            i += 2;
        if (i >= to || NameOf(text, t[i]) is not { } name || !string.Equals(name, pk, StringComparison.Ordinal)) return -1;
        // A name followed by "." is a nested path, not the key.
        if (i + 1 < to && Is(text, t[i + 1], '.')) return -1;
        return i + 1;
    }

    /// <summary>True when the tokens in the range are a non-empty literal: strings, parameters, numbers; no name or word.</summary>
    private static bool IsLiteral(string text, List<PartiQlToken> t, int from, int to, bool allowComma = false)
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

    private static string? NameOf(string text, PartiQlToken tok) => tok.Kind switch
    {
        PartiQlTokenKind.Word => text[tok.Start..tok.End],
        PartiQlTokenKind.QuotedName when !tok.Unterminated => text[(tok.Start + 1)..(tok.End - 1)].Replace("\"\"", "\""),
        _ => null,
    };

    private static bool Is(string text, PartiQlToken tok, char c) => tok.Kind is PartiQlTokenKind.Other && text[tok.Start] == c;

    private static bool IsOpen(string text, PartiQlToken tok) => Is(text, tok, '(') || Is(text, tok, '[') || Is(text, tok, '{');

    private static bool IsClose(string text, PartiQlToken tok) => Is(text, tok, ')') || Is(text, tok, ']') || Is(text, tok, '}');

    private static bool IsWord(string text, PartiQlToken tok, string word) =>
        tok.Kind == PartiQlTokenKind.Word && tok.End - tok.Start == word.Length
        && string.Compare(text, tok.Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;
}
