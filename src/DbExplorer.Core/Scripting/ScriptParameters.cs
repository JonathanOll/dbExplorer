using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <param name="End">Exclusive end offset.</param>
public readonly record struct ParameterSpan(int Start, int End)
{
    public int Length => End - Start;
}

/// <summary>A parameter of a statement, with every place it is written.</summary>
/// <param name="Name">What identifies it and what the prompt shows, sigil included: <c>@id</c>, <c>:id</c>, <c>$1</c>, <c>?2</c>.
/// An anonymous <c>?</c> is named after its position.</param>
/// <param name="Number">Its position for the engine when it has one (<c>$n</c>, <c>?NNN</c>, an anonymous <c>?</c>, any
/// SQLite parameter); null for a plain named one.</param>
public sealed record ScriptParameter(string Name, IReadOnlyList<ParameterSpan> Occurrences, int? Number = null);

/// <summary>
/// Finds the parameters a statement expects, as each engine writes them. Strings, comments, quoted identifiers and
/// PostgreSQL dollar bodies are never looked into (the <see cref="SqlLexer"/> tokens are). Per engine:
/// <list type="bullet">
/// <item>SQL Server: <c>@name</c>, minus the variables DECLAREd in the same text, <c>@@</c> system functions, the argument
/// names of an EXEC (<c>@arg = ...</c>), and nothing at all in a CREATE / ALTER of a procedure, function or trigger.</item>
/// <item>PostgreSQL: <c>$1..$n</c> and psql-style <c>:name</c> (not a <c>::type</c> cast, not <c>:=</c>, not an array
/// slice <c>a[1:n]</c>); nothing in a PREPARE, which declares its own.</item>
/// <item>MySQL / MariaDB: <c>?</c> and <c>:name</c>. <c>@name</c> is a user variable there, never a parameter.</item>
/// <item>SQLite: <c>?</c>, <c>?NNN</c>, <c>:name</c>, <c>@name</c>, <c>$name</c>, numbered as SQLite numbers them.</item>
/// </list>
/// </summary>
public static class ScriptParameters
{
    private static readonly HashSet<string> RoutineWords = new(StringComparer.OrdinalIgnoreCase)
        { "PROC", "PROCEDURE", "FUNCTION", "TRIGGER" };

    // T-SQL words that start a new statement: the end of a DECLARE list or of an EXEC's arguments without ';'.
    private static readonly HashSet<string> StatementWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "SET", "IF", "ELSE", "WHILE", "BEGIN", "END", "EXEC", "EXECUTE",
        "PRINT", "RETURN", "WITH", "DECLARE", "CREATE", "ALTER", "DROP", "TRUNCATE", "OPEN", "FETCH", "CLOSE", "DEALLOCATE",
        "RAISERROR", "THROW", "GOTO", "WAITFOR", "USE",
    };

    /// <summary>The parameters of <paramref name="sql"/>, in the order they first appear, each listed once.</summary>
    /// <param name="includeDeclared">SQL Server: also list the variables DECLAREd in the text (what completion offers).</param>
    public static IReadOnlyList<ScriptParameter> Find(string sql, DbKind kind, bool includeDeclared = false)
    {
        if (string.IsNullOrEmpty(sql)) return [];
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        var hits = kind switch
        {
            DbKind.SqlServer => SqlServerHits(sql, tokens, includeDeclared),
            DbKind.Postgres => PostgresHits(sql, tokens),
            DbKind.MySql => MySqlHits(sql, tokens),
            DbKind.Sqlite => SqliteHits(sql, tokens),
            _ => throw DbKinds.NotRelational(kind),
        };
        return Group(hits, kind == DbKind.SqlServer ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    /// <summary>
    /// <paramref name="sql"/> with every occurrence of the parameters replaced by what <paramref name="replacement"/> says
    /// (an occurrence keeps its text when the replacement is null).
    /// </summary>
    public static string Rewrite(string sql, IReadOnlyList<ScriptParameter> parameters, Func<ScriptParameter, string?> replacement)
    {
        var edits = parameters
            .SelectMany(p => replacement(p) is { } with ? p.Occurrences.Select(o => (o, with)) : [])
            .OrderBy(e => e.o.Start)
            .ToList();
        if (edits.Count == 0) return sql;
        var sb = new System.Text.StringBuilder(sql.Length + 8 * edits.Count);
        var at = 0;
        foreach (var (o, with) in edits)
        {
            sb.Append(sql, at, o.Start - at).Append(with);
            at = o.End;
        }
        return sb.Append(sql, at, sql.Length - at).ToString();
    }

    private readonly record struct Hit(string Name, int Start, int End, int? Number = null);

    private static List<ScriptParameter> Group(List<Hit> hits, StringComparer comparer)
    {
        var order = new List<string>();
        var byName = new Dictionary<string, (List<ParameterSpan> Spans, int? Number)>(comparer);
        foreach (var h in hits)
        {
            if (!byName.TryGetValue(h.Name, out var entry))
            {
                entry = ([], h.Number);
                byName[h.Name] = entry;
                order.Add(h.Name);
            }
            entry.Spans.Add(new ParameterSpan(h.Start, h.End));
        }
        // The first spelling names a SQL Server parameter written with several casings.
        return order.Select(n => new ScriptParameter(hits.First(h => comparer.Equals(h.Name, n)).Name, byName[n].Spans, byName[n].Number)).ToList();
    }

    private static char At(string s, int i) => i >= 0 && i < s.Length ? s[i] : '\0';

    private static bool IsSigil(string sql, SqlToken t, char c) => t.Kind == SqlTokenKind.Other && sql[t.Start] == c;

    private static int NameEnd(string sql, int from, Func<char, bool> isChar)
    {
        var j = from;
        while (j < sql.Length && isChar(sql[j])) j++;
        return j;
    }

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>A <c>:name</c> at <paramref name="i"/>: not a cast (<c>::</c>), not <c>:=</c>, not the end of a slice or label.</summary>
    private static bool IsColonName(string sql, int i) =>
        At(sql, i - 1) != ':' && !char.IsLetterOrDigit(At(sql, i - 1)) && At(sql, i - 1) != '_' && IsNameStart(At(sql, i + 1));

    private static Hit ColonHit(string sql, int i)
    {
        var end = NameEnd(sql, i + 1, IsNameChar);
        return new Hit(sql[i..end], i, end);
    }

    private static int DigitsEnd(string sql, int from) => NameEnd(sql, from, char.IsAsciiDigit);

    private static string Word(string sql, SqlToken t) => sql[t.Start..t.End];

    // ---- SQL Server ----

    private static List<Hit> SqlServerHits(string sql, List<SqlToken> tokens, bool includeDeclared)
    {
        var hits = new List<Hit>();
        if (DefinesRoutine(sql, tokens)) return hits;   // its @names are the routine's own parameters

        var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool inDeclare = false, expectVariable = false, inExec = false;
        var depth = 0;
        var cases = 0;   // open CASE ... END: that END closes an expression, not a statement
        for (var k = 0; k < tokens.Count; k++)
        {
            var t = tokens[k];
            if (t.Kind == SqlTokenKind.Semicolon)
            {
                inDeclare = inExec = expectVariable = false;
                depth = cases = 0;
                continue;
            }
            if (t.Kind == SqlTokenKind.Word)
            {
                var w = Word(sql, t);
                if (SqlLexer.IsNamePart(sql, tokens, k)) continue;   // @end, #case
                if (w.Equals("CASE", StringComparison.OrdinalIgnoreCase)) cases++;
                else if (cases > 0 && w.Equals("END", StringComparison.OrdinalIgnoreCase)) { cases--; continue; }
                if (depth == 0 && cases == 0 && StatementWords.Contains(w))
                {
                    inDeclare = w.Equals("DECLARE", StringComparison.OrdinalIgnoreCase);
                    expectVariable = inDeclare;
                    inExec = w.Equals("EXEC", StringComparison.OrdinalIgnoreCase) || w.Equals("EXECUTE", StringComparison.OrdinalIgnoreCase);
                }
                else expectVariable = false;
                continue;
            }
            if (t.Kind != SqlTokenKind.Other) continue;

            var c = sql[t.Start];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == ',' && depth == 0 && inDeclare) expectVariable = true;
            if (c != '@') continue;
            if (At(sql, t.Start - 1) == '@' || !IsNameStart(At(sql, t.Start + 1))) continue;   // @@ROWCOUNT

            var end = NameEnd(sql, t.Start + 1, SqlLexer.IsWordChar);
            var name = sql[t.Start..end];
            if (inDeclare && expectVariable && depth == 0)
            {
                declared.Add(name);
                expectVariable = false;
                if (!includeDeclared) continue;
            }
            else if (inExec && depth == 0 && NextSignificant(sql, end) == '=' && At(sql, NextIndex(sql, end) + 1) != '=')
                continue;   // EXEC p @arg = value: the procedure's argument name
            else if (declared.Contains(name) && !includeDeclared) continue;
            hits.Add(new Hit(name, t.Start, end));
        }
        // A variable used before its DECLARE (a later batch of the same text) is not a parameter either.
        return includeDeclared ? hits : hits.Where(h => !declared.Contains(h.Name)).ToList();
    }

    private static int NextIndex(string sql, int i)
    {
        while (i < sql.Length && char.IsWhiteSpace(sql[i])) i++;
        return i;
    }

    private static char NextSignificant(string sql, int i) => At(sql, NextIndex(sql, i));

    private static bool DefinesRoutine(string sql, List<SqlToken> tokens)
    {
        for (var k = 0; k + 1 < tokens.Count; k++)
        {
            if (tokens[k].Kind != SqlTokenKind.Word) continue;
            var w = Word(sql, tokens[k]);
            if (!w.Equals("CREATE", StringComparison.OrdinalIgnoreCase) && !w.Equals("ALTER", StringComparison.OrdinalIgnoreCase)) continue;
            var next = k + 1;
            // CREATE OR ALTER PROCEDURE
            if (next + 1 < tokens.Count && tokens[next].Kind == SqlTokenKind.Word && Word(sql, tokens[next]).Equals("OR", StringComparison.OrdinalIgnoreCase))
                next += 2;
            if (next < tokens.Count && tokens[next].Kind == SqlTokenKind.Word && RoutineWords.Contains(Word(sql, tokens[next]))) return true;
        }
        return false;
    }

    // ---- PostgreSQL ----

    private static List<Hit> PostgresHits(string sql, List<SqlToken> tokens)
    {
        var hits = new List<Hit>();
        // PREPARE name (types) AS ...: its $n are what EXECUTE gives, not ours.
        if (tokens.FirstOrDefault(t => t.Kind == SqlTokenKind.Word) is { End: > 0 } first
            && Word(sql, first).Equals("PREPARE", StringComparison.OrdinalIgnoreCase)) return hits;
        foreach (var t in tokens)
        {
            if (IsSigil(sql, t, '$') && char.IsAsciiDigit(At(sql, t.Start + 1)))
            {
                var end = DigitsEnd(sql, t.Start + 1);
                if (int.TryParse(sql.AsSpan(t.Start + 1, end - t.Start - 1), out var n) && n > 0)
                    hits.Add(new Hit("$" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), t.Start, end, n));
            }
            else if (IsSigil(sql, t, ':') && IsColonName(sql, t.Start)) hits.Add(ColonHit(sql, t.Start));
        }
        return hits;
    }

    // ---- MySQL / MariaDB ----

    private static List<Hit> MySqlHits(string sql, List<SqlToken> tokens)
    {
        var hits = new List<Hit>();
        var anonymous = 0;
        foreach (var t in tokens)
        {
            if (IsSigil(sql, t, '?'))
            {
                anonymous++;
                hits.Add(new Hit("?" + anonymous.ToString(System.Globalization.CultureInfo.InvariantCulture), t.Start, t.Start + 1, anonymous));
            }
            else if (IsSigil(sql, t, ':') && IsColonName(sql, t.Start)) hits.Add(ColonHit(sql, t.Start));
        }
        return hits;
    }

    // ---- SQLite ----

    private static List<Hit> SqliteHits(string sql, List<SqlToken> tokens)
    {
        var hits = new List<Hit>();
        // SQLite numbers its parameters: ?NNN takes NNN, a new name or an anonymous ? the largest number so far plus one.
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        var max = 0;
        foreach (var t in tokens)
        {
            if (t.Kind != SqlTokenKind.Other) continue;
            var c = sql[t.Start];
            if (c == '?')
            {
                var end = DigitsEnd(sql, t.Start + 1);
                int n;
                if (end > t.Start + 1)
                {
                    if (!int.TryParse(sql.AsSpan(t.Start + 1, end - t.Start - 1), out n) || n <= 0) continue;
                }
                else n = max + 1;
                max = Math.Max(max, n);
                hits.Add(new Hit("?" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), t.Start, end, n));
            }
            else if (c is ':' or '@' or '$' && IsNameStart(At(sql, t.Start + 1)) && (c != ':' || IsColonName(sql, t.Start)))
            {
                var end = NameEnd(sql, t.Start + 1, IsNameChar);
                var name = sql[t.Start..end];
                if (!numbers.TryGetValue(name, out var n)) numbers[name] = n = ++max;
                hits.Add(new Hit(name, t.Start, end, n));
            }
        }
        return hits;
    }
}
