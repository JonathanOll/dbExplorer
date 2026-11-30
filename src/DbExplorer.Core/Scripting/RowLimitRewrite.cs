using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// Puts the script's row limit into a plain SELECT (SQL Server <c>TOP (n)</c>, the others <c>LIMIT n</c>) so the server knows
/// only n rows are wanted: the optimizer gets a row goal and an ORDER BY / GROUP BY over a big table stops early, instead of
/// doing all its work before the client cancels it. Anything not plainly a single read (set operators, an existing limit,
/// SELECT INTO, locking clauses, variable assignments, data-modifying CTEs...) is left alone: sending it as written and
/// cancelling at the limit is always safe, so any doubt returns null.
/// </summary>
internal static class RowLimitRewrite
{
    /// <param name="Text">The statement to send.</param>
    /// <param name="At">Where the limit was inserted in the original text.</param>
    /// <param name="Inserted">How many characters were inserted there.</param>
    internal sealed record Rewritten(string Text, int At, int Inserted)
    {
        /// <summary>
        /// Maps a span of <see cref="Text"/> back to the original statement; null when it touches the inserted text, which the
        /// user never wrote.
        /// </summary>
        public ErrorSpan? MapBack(ErrorSpan span)
        {
            if (span.End <= At) return span;
            if (span.Offset >= At + Inserted) return span with { Offset = span.Offset - Inserted };
            return null;
        }
    }

    // At the top level after the main SELECT, each of these means the statement is more than a plain read, or already limited.
    private static readonly HashSet<string> Blockers = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNION", "INTERSECT", "EXCEPT", "MINUS",                // the limit would bind to the last branch only
        "TOP", "LIMIT", "OFFSET", "FETCH",                      // the user already limits
        "INTO",                                                 // SELECT INTO creates or fills something
        "FOR", "LOCK", "PROCEDURE", "COMPUTE",                  // locking, FOR XML / JSON / BROWSE / SYSTEM_TIME, MySQL odds
        "SQL_CALC_FOUND_ROWS",                                  // FOUND_ROWS() would count differently
        "SELECT",                                               // a second statement without a separator
    };

    // Anywhere, even inside parentheses: a data-modifying CTE must run as written.
    private static readonly HashSet<string> Writes = new(StringComparer.OrdinalIgnoreCase) { "INSERT", "UPDATE", "DELETE", "MERGE" };

    /// <summary>
    /// The statement with <paramref name="limit"/> sent to the server, or null when <paramref name="sql"/> is not a single plain
    /// SELECT (optionally behind a WITH) that can take one.
    /// </summary>
    public static Rewritten? Apply(string sql, DbKind kind, int limit)
    {
        if (limit <= 0) return null;
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        var first = 0;
        // T-SQL habit: ";WITH" ends whatever came before the CTE.
        if (kind == DbKind.SqlServer)
            while (first < tokens.Count && tokens[first].Kind == SqlTokenKind.Semicolon) first++;
        var last = tokens.Count - 1;
        while (last >= first && tokens[last].Kind == SqlTokenKind.Semicolon) last--;
        if (last < first) return null;

        var leading = Text(sql, tokens[first]);
        if (tokens[first].Kind != SqlTokenKind.Word || !(Is(leading, "SELECT") || Is(leading, "WITH"))) return null;

        var depth = 0;
        var main = -1;
        var inSelectList = false;
        var hasFrom = false;
        for (var i = first; i <= last; i++)
        {
            var t = tokens[i];
            var text = Text(sql, t);
            switch (t.Kind)
            {
                case SqlTokenKind.Semicolon or SqlTokenKind.Executable or SqlTokenKind.Directive:
                    return null;
                case SqlTokenKind.Other when text is "(":
                    depth++;
                    continue;
                case SqlTokenKind.Other when text is ")":
                    if (--depth < 0) return null;
                    continue;
                // SQL Server "SELECT @x = col", MySQL "SELECT @x := col": a limit changes what the variable ends up holding.
                case SqlTokenKind.Other when depth == 0 && inSelectList && text is "@" && kind is DbKind.SqlServer or DbKind.MySql:
                    return null;
                case SqlTokenKind.Other when depth == 0 && kind == DbKind.MySql && text is ":" && i < last && Text(sql, tokens[i + 1]) is "=":
                    return null;
                case SqlTokenKind.Word:
                    if (Writes.Contains(text)) return null;
                    if (depth > 0) continue;
                    if (main < 0)
                    {
                        if (Is(text, "SELECT")) { main = i; inSelectList = true; }
                        continue;
                    }
                    if (Blockers.Contains(text)) return null;
                    if (Is(text, "FROM")) { inSelectList = false; hasFrom = true; }
                    continue;
            }
        }
        // Without FROM there is no table to stop reading early (one row; a PostgreSQL set-returning function keeps the cancel).
        if (depth != 0 || main < 0 || !hasFrom) return null;

        if (kind == DbKind.SqlServer)
        {
            // TOP follows SELECT and its DISTINCT / ALL.
            var after = main;
            if (after < last && tokens[after + 1].Kind == SqlTokenKind.Word
                && (Is(Text(sql, tokens[after + 1]), "DISTINCT") || Is(Text(sql, tokens[after + 1]), "ALL"))) after++;
            return Insert(sql, tokens[after].End, $" TOP ({limit})");
        }
        // After the last real token: a trailing semicolon, "-- comment" or blank must not swallow it.
        return Insert(sql, tokens[last].End, $" LIMIT {limit}");
    }

    private static Rewritten Insert(string sql, int at, string text) => new(sql.Insert(at, text), at, text.Length);

    private static string Text(string sql, SqlToken t) => sql[t.Start..t.End];

    private static bool Is(string word, string keyword) => string.Equals(word, keyword, StringComparison.OrdinalIgnoreCase);
}
