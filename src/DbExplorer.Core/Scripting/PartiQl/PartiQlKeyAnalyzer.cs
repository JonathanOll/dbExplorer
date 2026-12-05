using DbExplorer.Core.Documents;
using static DbExplorer.Core.Scripting.PartiQl.PartiQlConditions;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>FullKey: every key attribute is matched by an equality; Partial: some; NotKeyed: none (or no usable WHERE); Unknown: cannot tell.</summary>
public enum KeyVerdict { FullKey, Partial, NotKeyed, Unknown }

/// <param name="Found">Key attributes matched by a top-level <c>name = literal</c> conjunct.</param>
/// <param name="Missing">Key attributes of the table (or index) with no such conjunct.</param>
public sealed record KeyAnalysis(KeyVerdict Verdict, IReadOnlyList<string> Found, IReadOnlyList<string> Missing);

/// <summary>
/// Tells whether the WHERE of an UPDATE / DELETE (or SELECT) pins every key attribute with an equality. Strict on purpose: a
/// write on a guess could touch the wrong item, so IN, ranges, OR, NOT, name-to-name comparisons and nested paths do not count.
/// Lexical only; never describes a table and never throws.
/// </summary>
public static class PartiQlKeyAnalyzer
{
    private static readonly KeyAnalysis Unknown = new(KeyVerdict.Unknown, [], []);

    /// <param name="statement">One statement.</param>
    /// <param name="table">The description of the statement's table; null gives <see cref="KeyVerdict.Unknown"/>.</param>
    /// <param name="index">An index whose keys are checked instead of the table's (SELECT only).</param>
    public static KeyAnalysis IsFullKey(string statement, TableDescription? table, string? index = null)
    {
        try { return Analyze(statement ?? "", table, index); }
        catch (Exception) { return Unknown; }
    }

    /// <summary>The table of a statement, with its alias and the token index after them.</summary>
    internal sealed record Target(PartiQlStatementKind Kind, string Table, string? Alias, int After);

    private static KeyAnalysis Analyze(string text, TableDescription? table, string? index)
    {
        if (table is null) return Unknown;
        var lex = PartiQlLexer.Lex(text);
        var t = lex.Tokens;
        if (lex.OpenComment || t.Any(x => x.Unterminated)) return Unknown;
        var semi = t.FindIndex(x => x.Kind == PartiQlTokenKind.Semicolon);
        if (semi >= 0 && t.Skip(semi + 1).Any(x => x.Kind != PartiQlTokenKind.Semicolon)) return Unknown;
        if (LocateTarget(text, t) is not { } target) return Unknown;

        IReadOnlyList<KeyAttribute> keys = table.Keys;
        if (index is not null)
        {
            var idx = table.Indexes.FirstOrDefault(i => string.Equals(i.Name, index, StringComparison.Ordinal));
            if (idx is null) return Unknown;
            keys = idx.Keys;
        }
        if (keys.Count == 0) return Unknown;

        var where = target.Kind == PartiQlStatementKind.Update
            ? FindWhere(text, t, target.After)
            : target.After < t.Count && IsWord(text, t[target.After], "WHERE") ? target.After : -1;
        if (where < 0) return new KeyAnalysis(KeyVerdict.NotKeyed, [], keys.Select(k => k.Name).ToList());

        var conjuncts = SplitConjuncts(text, t, where + 1);
        var found = new List<string>();
        var missing = new List<string>();
        foreach (var key in keys)
        {
            var hit = conjuncts is not null
                && conjuncts.Any(c => IsEquality(text, t, c.From, c.To, key.Name, target.Alias, target.Table));
            (hit ? found : missing).Add(key.Name);
        }
        var verdict = found.Count == 0 ? KeyVerdict.NotKeyed : missing.Count == 0 ? KeyVerdict.FullKey : KeyVerdict.Partial;
        return new KeyAnalysis(verdict, found, missing);
    }

    /// <summary>Index of the first top-level <c>WHERE</c> at or after <paramref name="from"/>, or -1.</summary>
    internal static int FindWhere(string text, List<PartiQlToken> t, int from)
    {
        var depth = 0;
        for (var i = from; i < t.Count; i++)
        {
            if (IsOpen(text, t[i])) depth++;
            else if (IsClose(text, t[i])) { if (--depth < 0) return -1; }
            else if (depth == 0 && IsWord(text, t[i], "WHERE")) return i;
        }
        return -1;
    }

    /// <summary>The table of an UPDATE, DELETE or SELECT, with its alias; null when the shape is not recognised.</summary>
    internal static Target? LocateTarget(string text, List<PartiQlToken> t)
    {
        if (t.Count < 2) return null;
        if (IsWord(text, t[0], "UPDATE"))
            return TableName(text, t[1]) is { } name ? new Target(PartiQlStatementKind.Update, name, null, 2) : null;
        if (IsWord(text, t[0], "DELETE"))
            return IsWord(text, t[1], "FROM") && t.Count > 2 && TableName(text, t[2]) is { } name2
                ? WithAlias(text, t, PartiQlStatementKind.Delete, name2, 3) : null;
        if (IsWord(text, t[0], "SELECT") || IsWord(text, t[0], "EXISTS"))
        {
            var depth = 0;
            for (var i = 0; i < t.Count; i++)
            {
                if (IsOpen(text, t[i]) && !(i == 1 && Is(text, t[i], '('))) depth++;
                else if (IsClose(text, t[i])) depth--;
                else if (depth == 0 && IsWord(text, t[i], "FROM"))
                {
                    if (i + 1 >= t.Count || TableName(text, t[i + 1]) is not { } name3) return null;
                    var after = i + 2;
                    if (after + 1 < t.Count && Is(text, t[after], '.') && NameOf(text, t[after + 1]) is not null) after += 2;
                    return WithAlias(text, t, PartiQlStatementKind.Select, name3, after);
                }
            }
        }
        return null;
    }

    /// <summary>A table name: quoted, or a plain word that is not a clause keyword (so <c>DELETE FROM WHERE ...</c> has no table).</summary>
    private static string? TableName(string text, PartiQlToken tok) =>
        tok.Kind == PartiQlTokenKind.Word && (ClauseWord(text, tok) || IsWord(text, tok, "SET") || IsWord(text, tok, "REMOVE")
            || IsWord(text, tok, "VALUE") || IsWord(text, tok, "FROM"))
            ? null : NameOf(text, tok);

    private static Target WithAlias(string text, List<PartiQlToken> t, PartiQlStatementKind kind, string table, int i)
    {
        string? alias = null;
        if (i + 1 < t.Count && IsWord(text, t[i], "AS") && NameOf(text, t[i + 1]) is { } a1) { alias = a1; i += 2; }
        else if (i < t.Count && t[i].Kind == PartiQlTokenKind.Word && !ClauseWord(text, t[i])) { alias = NameOf(text, t[i]); i++; }
        return new Target(kind, table, alias, i);
    }

    private static bool ClauseWord(string text, PartiQlToken tok) =>
        new[] { "WHERE", "ORDER", "LIMIT", "GROUP", "HAVING", "RETURNING" }.Any(w => IsWord(text, tok, w));
}
