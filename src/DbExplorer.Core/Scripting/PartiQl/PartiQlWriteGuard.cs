using DbExplorer.Core.Documents;
using static DbExplorer.Core.Scripting.PartiQl.PartiQlConditions;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <param name="Refusal">Short English reason (the result card prefixes it with "Refused: "), null when allowed.</param>
/// <param name="Source">The table the statement names, when it could be read.</param>
public sealed record PartiQlWriteVerdict(bool Allowed, string? Refusal, PartiQlStatementKind Kind, PartiQlSource? Source);

/// <summary>
/// Decides whether one PartiQL statement may run when writes are possible: a SELECT as before, or an INSERT / UPDATE / DELETE of
/// the exact shapes DynamoDB takes, an UPDATE or DELETE only with the full primary key in WHERE and an UPDATE never assigning a
/// key attribute. Every rule works on tokens, never on raw text. Lexical only: a safety net against accidents, the IAM policy
/// is the boundary.
/// </summary>
public static class PartiQlWriteGuard
{
    private const string ReadOnlyText = "this connection is read-only, only SELECT and EXISTS statements run.";
    private const string NotSelectText = "this text is not a SELECT or EXISTS statement.";
    private const string UnsupportedText = "this statement is not supported for DynamoDB (INSERT, UPDATE, DELETE and SELECT run).";
    private const string KeyText = "UPDATE and DELETE need the full primary key in WHERE (pk = ... AND sk = ...).";
    private const string KeyChangeText = "a key attribute cannot be changed by UPDATE.";
    private const string InsertShapeText = "INSERT needs INSERT INTO \"table\" VALUE {...}.";
    private const string UpdateShapeText = "UPDATE needs UPDATE \"table\" SET a = ... (or REMOVE a) WHERE <full key>.";
    private const string DeleteShapeText = "DELETE needs DELETE FROM \"table\" WHERE <full key>.";
    private const string ReturningText = "RETURNING is not supported.";
    private const string UnknownTableText = "the table has not been described, so its key cannot be checked.";
    private const string OtherTableText = "the table description is for another table than the statement's.";

    private static readonly string[] WriteWords = ["INSERT", "UPDATE", "DELETE", "REPLACE", "UPSERT", "REMOVE"];

    /// <param name="table">The description of the statement's table; required for UPDATE and DELETE.</param>
    /// <param name="allowWrites">False on a read-only connection or while editing is off: every write kind is refused.</param>
    public static PartiQlWriteVerdict Check(string statementText, TableDescription? table, bool allowWrites)
    {
        statementText ??= "";
        var kind = PartiQlGuard.Classify(statementText);
        if (statementText.Contains('\0')) return Refuse(kind, "the text contains a NUL character.");

        var lex = PartiQlLexer.Lex(statementText);
        var t = lex.Tokens;
        if (lex.OpenComment || t.Any(x => x.Unterminated)) return Refuse(kind, "unterminated string or quoted name.");
        if (t.Count == 0 || t.All(x => x.Kind == PartiQlTokenKind.Semicolon)) return Refuse(kind, NotSelectText);
        var semi = t.FindIndex(x => x.Kind == PartiQlTokenKind.Semicolon);
        if (semi >= 0 && t.Skip(semi + 1).Any(x => x.Kind != PartiQlTokenKind.Semicolon))
            return Refuse(kind, "run one statement at a time.");

        if (kind == PartiQlStatementKind.Select) return CheckSelect(statementText, t);

        if (!allowWrites)
            return Refuse(kind, WriteWords.Any(w => IsWord(statementText, t[0], w)) ? ReadOnlyText : NotSelectText);
        if (t.Any(x => x.Kind == PartiQlTokenKind.Parameter)) return Refuse(kind, "parameters (?) are not supported yet.");

        return kind switch
        {
            PartiQlStatementKind.Insert => CheckInsert(statementText, t, table),
            PartiQlStatementKind.Update => CheckUpdate(statementText, t, table),
            PartiQlStatementKind.Delete => CheckDelete(statementText, t, table),
            _ => Refuse(kind, UnsupportedText),
        };
    }

    private static PartiQlWriteVerdict CheckSelect(string text, List<PartiQlToken> t)
    {
        var verdict = PartiQlGuard.Check(text);
        if (!verdict.Allowed)
            return Refuse(PartiQlStatementKind.Select, verdict.Refusal is { } hint ? NotSelectText + " " + hint : NotSelectText);
        if (t.Any(x => x.Kind == PartiQlTokenKind.Parameter))
            return Refuse(PartiQlStatementKind.Select, "parameters (?) are not supported yet.");
        return new PartiQlWriteVerdict(true, null, PartiQlStatementKind.Select, PartiQlScanDetector.SourceOf(text));
    }

    private static PartiQlWriteVerdict CheckInsert(string text, List<PartiQlToken> t, TableDescription? table)
    {
        const PartiQlStatementKind kind = PartiQlStatementKind.Insert;
        var end = t.Count - 1;
        while (end >= 0 && t[end].Kind == PartiQlTokenKind.Semicolon) end--;
        if (end < 4 || !IsWord(text, t[1], "INTO") || NameOf(text, t[2]) is not { } name
            || !IsWord(text, t[3], "VALUE") || !Is(text, t[4], '{'))
            return Refuse(kind, InsertShapeText);
        if (!BracketsCloseAt(text, t, 4, end)) return Refuse(kind, InsertShapeText);
        if (table is not null && !string.Equals(table.Name, name, StringComparison.Ordinal)) return Refuse(kind, OtherTableText, name);
        return new PartiQlWriteVerdict(true, null, kind, new PartiQlSource(name, null));
    }

    private static PartiQlWriteVerdict CheckDelete(string text, List<PartiQlToken> t, TableDescription? table)
    {
        const PartiQlStatementKind kind = PartiQlStatementKind.Delete;
        if (PartiQlKeyAnalyzer.LocateTarget(text, t) is not { Kind: kind } target) return Refuse(kind, DeleteShapeText);
        if (HasReturning(text, t)) return Refuse(kind, ReturningText, target.Table);
        if (table is null) return Refuse(kind, UnknownTableText, target.Table);
        if (!string.Equals(table.Name, target.Table, StringComparison.Ordinal)) return Refuse(kind, OtherTableText, target.Table);
        if (PartiQlKeyAnalyzer.IsFullKey(text, table).Verdict != KeyVerdict.FullKey) return Refuse(kind, KeyText, target.Table);
        return new PartiQlWriteVerdict(true, null, kind, new PartiQlSource(target.Table, null));
    }

    private static PartiQlWriteVerdict CheckUpdate(string text, List<PartiQlToken> t, TableDescription? table)
    {
        const PartiQlStatementKind kind = PartiQlStatementKind.Update;
        if (t.Count < 3 || PartiQlKeyAnalyzer.LocateTarget(text, t) is not { Kind: kind } target
            || !(IsWord(text, t[2], "SET") || IsWord(text, t[2], "REMOVE")))
            return Refuse(kind, UpdateShapeText);
        if (HasReturning(text, t)) return Refuse(kind, ReturningText, target.Table);
        if (table is null) return Refuse(kind, UnknownTableText, target.Table);
        if (!string.Equals(table.Name, target.Table, StringComparison.Ordinal)) return Refuse(kind, OtherTableText, target.Table);

        var where = PartiQlKeyAnalyzer.FindWhere(text, t, 2);
        var names = AssignedNames(text, t, 2, where < 0 ? t.Count : where, target.Table);
        if (names is null) return Refuse(kind, UpdateShapeText, target.Table);
        if (names.Any(n => table.Keys.Any(k => string.Equals(k.Name, n, StringComparison.Ordinal))))
            return Refuse(kind, KeyChangeText, target.Table);

        if (PartiQlKeyAnalyzer.IsFullKey(text, table).Verdict != KeyVerdict.FullKey) return Refuse(kind, KeyText, target.Table);
        return new PartiQlWriteVerdict(true, null, kind, new PartiQlSource(target.Table, null));
    }

    /// <summary>
    /// The top-level attribute of each item of the SET / REMOVE clauses in [from, to), or null when a clause is empty or an item
    /// does not start with a name. A leading table name before a dot is looked through, so <c>SET t.pk = 1</c> names <c>pk</c> too.
    /// </summary>
    private static List<string>? AssignedNames(string text, List<PartiQlToken> t, int from, int to, string table)
    {
        var names = new List<string>();
        var depth = 0;
        var itemStart = -1;
        var clauseOpen = false;
        for (var i = from; i < to; i++)
        {
            var tok = t[i];
            if (depth == 0 && (IsWord(text, tok, "SET") || IsWord(text, tok, "REMOVE")))
            {
                if (clauseOpen && itemStart == i) return null;   // empty clause
                clauseOpen = true;
                itemStart = i + 1;
                continue;
            }
            if (depth == 0 && Is(text, tok, ',') && clauseOpen)
            {
                if (itemStart == i) return null;
                itemStart = i + 1;
                continue;
            }
            if (i == itemStart)
            {
                if (NameOf(text, tok) is not { } name) return null;
                names.Add(name);
                if (i + 2 < to && Is(text, t[i + 1], '.') && string.Equals(name, table, StringComparison.Ordinal)
                    && NameOf(text, t[i + 2]) is { } inner)
                    names.Add(inner);
            }
            if (IsOpen(text, tok)) depth++;
            else if (IsClose(text, tok) && --depth < 0) return null;
        }
        if (depth != 0 || itemStart >= to || !clauseOpen) return null;
        return names;
    }

    private static bool HasReturning(string text, List<PartiQlToken> t) => t.Any(x => IsWord(text, x, "RETURNING"));

    /// <summary>True when the bracket opened at <paramref name="open"/> is closed exactly at <paramref name="end"/>, with matching kinds.</summary>
    private static bool BracketsCloseAt(string text, List<PartiQlToken> t, int open, int end)
    {
        var stack = new Stack<char>();
        for (var i = open; i <= end; i++)
        {
            var tok = t[i];
            if (IsOpen(text, tok)) stack.Push(text[tok.Start] switch { '(' => ')', '[' => ']', _ => '}' });
            else if (IsClose(text, tok))
            {
                if (stack.Count == 0 || stack.Pop() != text[tok.Start]) return false;
                if (stack.Count == 0) return i == end;
            }
        }
        return false;
    }

    private static PartiQlWriteVerdict Refuse(PartiQlStatementKind kind, string text, string? table = null) =>
        new(false, text, kind, table is null ? null : new PartiQlSource(table, null));
}
