using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// Follows the structure of the statement a <see cref="ScriptSplitter"/> is reading, so a ';' or a blank line that sits inside
/// one construct does not cut it: parentheses, CASE ... END, a CTE before its main statement, a clause that cannot start a
/// statement (WHEN, ELSE, WHERE, UNION...). For SQL Server also BEGIN ... END blocks, the ';' before an ELSE, and the body of a
/// CREATE / ALTER PROCEDURE, FUNCTION or TRIGGER, which runs to the end of its batch.
/// </summary>
internal sealed class StatementShape(string script, IReadOnlyList<SqlToken> tokens, DbKind kind)
{
    private readonly bool _tsql = kind == DbKind.SqlServer;
    private int _paren;
    private int _depth;           // open CASE and (SQL Server) BEGIN blocks
    private bool _routine;        // inside the body of a CREATE PROCEDURE...: only GO ends it
    private bool _withPending;    // a CTE list whose main statement has not started
    private bool _batchFirst = true;
    private bool _started;
    private bool _compound;       // not T-SQL: a CREATE of a trigger / routine whose BEGIN ... END body holds ';'

    // Words that continue a statement and can never begin one.
    private static readonly HashSet<string> Continuations = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHEN", "THEN", "ELSE", "WHERE", "FROM", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "ON", "USING",
        "GROUP", "ORDER", "HAVING", "UNION", "INTERSECT", "EXCEPT", "OUTPUT", "OPTION", "FOR", "LIMIT", "OFFSET", "WINDOW",
        "RETURNING", "AND", "OR",
    };

    // Words that cannot end a statement: what follows is its continuation.
    private static readonly HashSet<string> Dangling = new(StringComparer.OrdinalIgnoreCase)
    {
        "UNION", "INTERSECT", "EXCEPT", "AND", "OR", "NOT", "ELSE", "THEN", "JOIN", "WHERE", "SELECT", "FROM", "SET", "BY",
        "CASE", "WHEN", "LIKE", "BETWEEN", "AS", "INTO",
    };

    private static readonly HashSet<string> MainVerbs = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "VALUES", "TABLE" };

    /// <summary>A GO line or a DELIMITER line: everything restarts.</summary>
    public void EndBatch()
    {
        EndStatement();
        _routine = false;
        _batchFirst = true;
    }

    /// <summary>A real cut: the statement is over.</summary>
    public void EndStatement()
    {
        _paren = 0;
        _depth = 0;
        _withPending = false;
        _started = false;
        _compound = false;
    }

    /// <summary>Token <paramref name="i"/> belongs to the current statement.</summary>
    public void Add(int i)
    {
        var t = tokens[i];
        if (!_started)
        {
            _started = true;
            _withPending = Is(i, "WITH");
            if (_tsql && _batchFirst && StartsRoutine(i)) _routine = true;
            _compound = !_tsql && StartsCompound(i);
            _batchFirst = false;
        }

        if (t.Kind == SqlTokenKind.Other)
        {
            if (script[t.Start] == '(') _paren++;
            else if (script[t.Start] == ')' && _paren > 0) _paren--;
            return;
        }
        if (t.Kind != SqlTokenKind.Word) return;

        if (_withPending && _paren == 0 && IsVerb(i)) _withPending = false;
        if (Is(i, "CASE"))
        {
            // "END CASE" closes a MySQL CASE statement: it is not a new one.
            if (!(i > 0 && Is(i - 1, "END"))) _depth++;
        }
        else if (_tsql && Is(i, "BEGIN") && !IsStatementBegin(i)) _depth++;
        else if (_compound && Is(i, "BEGIN") && (kind != DbKind.Postgres || Is(i + 1, "ATOMIC"))) _depth++;
        // END IF / LOOP / WHILE / REPEAT close a statement of the body, which never opened a level here.
        else if (_compound && Is(i, "END") && (Is(i + 1, "IF") || Is(i + 1, "LOOP") || Is(i + 1, "WHILE") || Is(i + 1, "REPEAT"))) { }
        else if (Is(i, "END") && _depth > 0 && !Is(i + 1, "CONVERSATION")) _depth--;
    }

    /// <summary>The blank line before token <paramref name="next"/> is inside the open statement, not between two.</summary>
    public bool HoldsBlankLine(int next)
    {
        if (!_started) return false;
        if (_depth > 0 || _routine || _withPending || _paren > 0 && ParenCloses(next)) return true;
        if (tokens[next].Kind == SqlTokenKind.Word && IsContinuation(next)) return true;
        return EndsDangling(next - 1) && !(tokens[next - 1].Kind == SqlTokenKind.Other && StartsStatement(next));
    }

    /// <summary>The ';' at token <paramref name="semicolon"/> does not end the open statement (T-SQL only).</summary>
    public bool HoldsSemicolon(int semicolon)
    {
        if (!_started) return false;
        // Under a custom DELIMITER the cut is the delimiter itself, never held: a body that does not balance cannot swallow it.
        if (!_tsql) return _compound && _depth > 0 && tokens[semicolon].End - tokens[semicolon].Start == 1 && script[tokens[semicolon].Start] == ';';
        if (_depth > 0 || _routine) return true;
        // "IF a SELECT 1; ELSE SELECT 2": the ELSE still belongs to the IF.
        return Is(semicolon + 1, "ELSE");
    }

    // An open '(' whose ')' never comes before the next ';' is a statement being typed: the blank line after it ends it.
    private bool ParenCloses(int from)
    {
        var depth = _paren;
        for (var i = from; i < tokens.Count && tokens[i].Kind != SqlTokenKind.Semicolon; i++)
        {
            if (tokens[i].Kind != SqlTokenKind.Other) continue;
            var c = script[tokens[i].Start];
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return true;
        }
        return false;
    }

    // A comma followed by one of these is a statement cut short while typing ("SELECT round(x," then a new SELECT).
    private bool StartsStatement(int i) =>
        Is(i, "SELECT") || Is(i, "INSERT") || Is(i, "UPDATE") || Is(i, "DELETE") || Is(i, "MERGE") || Is(i, "WITH") || Is(i, "DECLARE")
        || Is(i, "CREATE") || Is(i, "DROP") || Is(i, "ALTER") || Is(i, "EXEC") || Is(i, "EXECUTE") || Is(i, "IF") || Is(i, "USE");

    private bool IsContinuation(int i)
    {
        var t = tokens[i];
        var word = script.AsSpan(t.Start, t.End - t.Start).ToString();
        // A bare VALUES is a statement in PostgreSQL and MySQL, only the end of an INSERT in T-SQL.
        return (Continuations.Contains(word) || _tsql && word.Equals("VALUES", StringComparison.OrdinalIgnoreCase)) && !Qualified(i);
    }

    private bool EndsDangling(int last)
    {
        if (last < 0) return false;
        var t = tokens[last];
        if (t.Kind == SqlTokenKind.Other) return script[t.Start] == ',';
        if (t.Kind != SqlTokenKind.Word || Qualified(last)) return false;
        if (Is(last, "ALL")) return last > 0 && (Is(last - 1, "UNION") || Is(last - 1, "INTERSECT") || Is(last - 1, "EXCEPT"));
        return Dangling.Contains(script.AsSpan(t.Start, t.End - t.Start).ToString());
    }

    private bool IsVerb(int i)
    {
        var t = tokens[i];
        return MainVerbs.Contains(script.AsSpan(t.Start, t.End - t.Start).ToString()) && !Qualified(i);
    }

    // BEGIN TRAN[SACTION] / DISTRIBUTED / DIALOG / CONVERSATION are statements, not blocks.
    private bool IsStatementBegin(int i) =>
        Is(i + 1, "TRAN") || Is(i + 1, "TRANSACTION") || Is(i + 1, "DISTRIBUTED") || Is(i + 1, "DIALOG") || Is(i + 1, "CONVERSATION");

    private bool StartsRoutine(int i)
    {
        var at = i;
        if (Is(at, "CREATE"))
        {
            at++;
            if (Is(at, "OR") && Is(at + 1, "ALTER")) at += 2;
        }
        else if (Is(at, "ALTER")) at++;
        else return false;
        return Is(at, "PROC") || Is(at, "PROCEDURE") || Is(at, "FUNCTION") || Is(at, "TRIGGER");
    }

    // CREATE [OR REPLACE] [TEMP] [DEFINER = u] TRIGGER / PROCEDURE / FUNCTION / EVENT: its body may be BEGIN ... END (SQLite
    // trigger, MySQL / MariaDB program, PostgreSQL SQL-standard body). Other CREATEs name their object within a few words.
    private bool StartsCompound(int i)
    {
        if (!Is(i, "CREATE")) return false;
        for (var k = i + 1; k < tokens.Count && k <= i + 16 && tokens[k].Kind != SqlTokenKind.Semicolon; k++)
        {
            if (Is(k, "PROCEDURE") || Is(k, "FUNCTION") || Is(k, "TRIGGER") || Is(k, "EVENT")) return true;
            if (Is(k, "TABLE") || Is(k, "VIEW") || Is(k, "INDEX") || Is(k, "DATABASE") || Is(k, "SCHEMA") || Is(k, "SEQUENCE")
                || Is(k, "TYPE") || Is(k, "USER") || Is(k, "ROLE") || Is(k, "SERVER")) return false;
        }
        return false;
    }

    /// <summary>A part of a name (<c>@begin</c>, <c>#end</c>, <c>t.end</c>), not a keyword.</summary>
    private bool Qualified(int i) => SqlLexer.IsNamePart(script, tokens, i);

    private bool Is(int i, string word)
    {
        if (i < 0 || i >= tokens.Count) return false;
        var t = tokens[i];
        return t.Kind == SqlTokenKind.Word && t.End - t.Start == word.Length
               && script.AsSpan(t.Start, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase) && !Qualified(i);
    }
}
