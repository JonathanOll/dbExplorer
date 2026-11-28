using System.Text.RegularExpressions;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Drivers;

/// <summary>Where a failure points inside the statement that was sent: a character offset and a length (at least 1).</summary>
public readonly record struct ErrorSpan(int Offset, int Length)
{
    public int End => Offset + Length;
}

/// <summary>
/// Turns what an engine says about a failure (a line, a character position, a quoted token in the message) into a range of
/// the statement text. Each driver picks the reading of its engine; the helpers here are pure so they are tested on
/// hand-written messages. Tokens are searched with <see cref="SqlLexer"/>, so a word inside a string or a comment is never
/// taken for the one the engine named.
/// </summary>
internal static partial class ErrorLocation
{
    // ---- SQL Server ----

    [GeneratedRegex(@"Incorrect syntax near (?:the keyword )?'(?<t>.+)'\.", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SqlServerNear();

    [GeneratedRegex(@"(?:Invalid object name|Invalid column name|Could not find stored procedure) '(?<t>.+?)'\.|Must declare the (?:scalar |table )?variable ""(?<t>.+?)""|The multi-part identifier ""(?<t>.+?)"" could not be bound|'(?<t>[^']+)' is not a recognized built-in function name", RegexOptions.CultureInvariant)]
    private static partial Regex SqlServerName();

    /// <summary>
    /// SQL Server: the first error that has a line (1-based, relative to the batch, which is the statement). The token the
    /// message quotes is looked for on that line; without one, the code of the whole line is marked.
    /// </summary>
    public static ErrorSpan? SqlServer(string sql, IEnumerable<(string Message, int Line)> errors)
    {
        foreach (var (message, line) in errors)
        {
            if (line <= 0) continue;
            var (from, to) = LineBounds(sql, line);
            if (from < 0) continue;
            string? token = null;
            if (SqlServerNear().Match(message) is { Success: true } near) token = near.Groups["t"].Value;
            else if (SqlServerName().Match(message) is { Success: true } name) token = name.Groups["t"].Value;
            // "Invalid object name 'dbo.missing'" for "[dbo].[missing]": the last part is enough to point at it.
            if (token is not null && (FindName(sql, token, DbKind.SqlServer, from, to) ?? FindName(sql, LastPart(token), DbKind.SqlServer, from, to)) is { } onLine)
                return onLine;
            return TrimmedLine(sql, from, to);
        }
        return null;
    }

    // ---- PostgreSQL ----

    /// <summary>
    /// PostgreSQL: <paramref name="position"/> is 1-based and counts characters (code points) of the statement. An
    /// <paramref name="internalPosition"/> points into <paramref name="internalQuery"/> (a function body, for instance): it is
    /// used when that text is part of the statement.
    /// </summary>
    public static ErrorSpan? Postgres(string sql, int position, int internalPosition = 0, string? internalQuery = null)
    {
        if (position > 0) return TokenAt(sql, FromCodePoints(sql, 0, position - 1), DbKind.Postgres);
        if (internalPosition > 0 && !string.IsNullOrEmpty(internalQuery))
        {
            var at = sql.IndexOf(internalQuery, StringComparison.Ordinal);
            // Lexed on its own: inside the statement the body is one $$ string.
            if (at >= 0 && TokenAt(internalQuery, FromCodePoints(internalQuery, 0, internalPosition - 1), DbKind.Postgres) is { } inBody)
                return new ErrorSpan(at + inBody.Offset, inBody.Length);
        }
        return null;
    }

    // UTF-16 offset of the code point number `count` after `start`.
    private static int FromCodePoints(string s, int start, int count)
    {
        var i = start;
        for (var n = 0; n < count && i < s.Length; n++)
            i += char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
        return i;
    }

    // ---- MySQL / MariaDB ----

    [GeneratedRegex(@"near '(?<t>.*)' at line (?<l>\d+)\s*$", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex MySqlNear();

    [GeneratedRegex(@"^(?:Table '(?<t>[^']+)' doesn't exist|Unknown column '(?<t>[^']+)' in|Unknown table '(?<t>[^']+)' in|FUNCTION (?<t>\S+) does not exist|PROCEDURE (?<t>\S+) does not exist)", RegexOptions.CultureInvariant)]
    private static partial Regex MySqlName();

    /// <summary>
    /// MySQL and MariaDB: a syntax error quotes the text that follows the error ("near 'FRM t' at line 2"): it starts where
    /// the parser stopped. Other errors quote the name they did not find.
    /// </summary>
    public static ErrorSpan? MySql(string sql, string message)
    {
        if (MySqlNear().Match(message) is { Success: true } near)
        {
            var text = near.Groups["t"].Value;
            var (from, to) = LineBounds(sql, int.Parse(near.Groups["l"].Value, System.Globalization.CultureInfo.InvariantCulture));
            if (from < 0) return null;
            if (text.Length == 0) return LastToken(sql, DbKind.MySql);   // the statement ended too early
            var at = sql.IndexOf(text, from, StringComparison.Ordinal);
            return at >= 0 ? TokenAt(sql, at, DbKind.MySql) : TrimmedLine(sql, from, to);
        }
        if (MySqlName().Match(message) is { Success: true } name)
        {
            var token = name.Groups["t"].Value;
            // "Table 'shop.missing' doesn't exist": the statement may name it without the database.
            return FindName(sql, token, DbKind.MySql) ?? FindName(sql, LastPart(token), DbKind.MySql);
        }
        return null;
    }

    // ---- SQLite ----

    [GeneratedRegex(@"near ""(?<t>.+?)"": syntax error|unrecognized token: ""(?<t>.+?)""|no such (?:table|column|function|index|view|collation sequence): (?<t>[^\s']+)|ambiguous column name: (?<t>[^\s']+)|has no column named (?<t>[^\s']+)", RegexOptions.CultureInvariant)]
    private static partial Regex SqliteToken();

    /// <summary>SQLite says no position, only the token: 'near "FROM": syntax error', 'no such table: x', 'no such column: t.c'.</summary>
    public static ErrorSpan? Sqlite(string sql, string message)
    {
        if (message.Contains("incomplete input", StringComparison.Ordinal)) return LastToken(sql, DbKind.Sqlite);
        if (SqliteToken().Match(message) is not { Success: true } m) return null;
        var token = m.Groups["t"].Value;
        if (message.Contains("unrecognized token", StringComparison.Ordinal))
        {
            var at = sql.IndexOf(token, StringComparison.Ordinal);   // the lexer could not read it: a raw search
            return at >= 0 ? new ErrorSpan(at, token.Length) : null;
        }
        return FindName(sql, token, DbKind.Sqlite) ?? (token.Contains('.') ? FindName(sql, LastPart(token), DbKind.Sqlite) : null);
    }

    // ---- shared helpers ----

    /// <summary>
    /// The first place, between <paramref name="from"/> and <paramref name="to"/>, where <paramref name="name"/> is written
    /// as code (a string or a comment does not count). Case is ignored; a quoted identifier ("x", [x], `x`) matches its bare
    /// name. Null when it is not written there.
    /// </summary>
    public static ErrorSpan? FindName(string sql, string name, DbKind kind, int from = 0, int to = int.MaxValue)
    {
        if (name.Length == 0) return null;
        to = Math.Min(to, sql.Length);
        var bare = Unquote(name);
        foreach (var t in SqlLexer.Tokenize(sql, SqlLexOptions.For(kind)))
        {
            if (t.Start < from) continue;
            if (t.Start >= to) break;
            if (Matches(sql, t.Start, name)) return new ErrorSpan(t.Start, name.Length);
            if (t.Kind == SqlTokenKind.Quoted && t.End - t.Start >= 2 && sql[t.Start] is '"' or '[' or '`'
                && sql.AsSpan(t.Start + 1, t.End - t.Start - 2).Equals(bare, StringComparison.OrdinalIgnoreCase))
                return new ErrorSpan(t.Start, t.End - t.Start);
        }
        return null;
    }

    // `name` is at `at`, and a word does not go on after it ("order" is not found in "orders").
    private static bool Matches(string sql, int at, string name)
    {
        if (at + name.Length > sql.Length || !sql.AsSpan(at, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)) return false;
        var end = at + name.Length;
        return end == sql.Length || !SqlLexer.IsWordChar(name[^1]) || !SqlLexer.IsWordChar(sql[end]);
    }

    private static string Unquote(string name) =>
        name.Length >= 2 && (name[0], name[^1]) is ('"', '"') or ('[', ']') or ('`', '`') or ('\'', '\'') ? name[1..^1] : name;

    private static string LastPart(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name;
    }

    /// <summary>The token that holds <paramref name="offset"/>, or the next one; the last token past the end of the code.</summary>
    public static ErrorSpan? TokenAt(string sql, int offset, DbKind kind)
    {
        if (sql.Length == 0) return null;
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        foreach (var t in tokens)
            if (t.End > offset) return new ErrorSpan(t.Start, t.End - t.Start);
        return LastToken(tokens) ?? (offset < sql.Length ? new ErrorSpan(offset, 1) : null);
    }

    private static ErrorSpan? LastToken(string sql, DbKind kind) => LastToken(SqlLexer.Tokenize(sql, SqlLexOptions.For(kind)));

    private static ErrorSpan? LastToken(List<SqlToken> tokens) =>
        tokens.Count == 0 ? null : new ErrorSpan(tokens[^1].Start, tokens[^1].End - tokens[^1].Start);

    /// <summary>Start (inclusive) and end (exclusive, before the line break) of the 1-based <paramref name="line"/>; (-1, -1) past the text.</summary>
    public static (int From, int To) LineBounds(string sql, int line)
    {
        var start = 0;
        for (var l = 1; l < line; l++)
        {
            var eol = sql.IndexOf('\n', start);
            if (eol < 0) return (-1, -1);
            start = eol + 1;
        }
        var end = sql.IndexOf('\n', start);
        if (end < 0) end = sql.Length;
        if (end > start && sql[end - 1] == '\r') end--;
        return (start, end);
    }

    // The line without its indentation and trailing blanks; null for a blank line.
    private static ErrorSpan? TrimmedLine(string sql, int from, int to)
    {
        while (from < to && char.IsWhiteSpace(sql[from])) from++;
        while (to > from && char.IsWhiteSpace(sql[to - 1])) to--;
        return to > from ? new ErrorSpan(from, to - from) : null;
    }
}
