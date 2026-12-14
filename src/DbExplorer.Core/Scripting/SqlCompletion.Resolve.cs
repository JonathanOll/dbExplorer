using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

// The name under a point of the script (hover card, go to definition): the same reading of the statement as the completion.
public static partial class SqlCompletion
{
    private static readonly HashSet<string> CallWords = new(StringComparer.OrdinalIgnoreCase) { "EXEC", "EXECUTE", "CALL" };

    internal static SqlSymbol? ResolveSymbol(
        string text, int offset, ICompletionSchema? schema, DbKind kind, IReadOnlyList<RoutineInfo>? routines)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var (stmtStart, stmtEnd) = StatementRange(text, offset, kind);
        var end = Math.Min(text.Length, Math.Max(stmtEnd, offset));
        if (end <= stmtStart) return null;
        var s = text[stmtStart..end];
        var tokens = SqlLexer.Tokenize(s, SqlLexOptions.For(kind));
        var local = offset - stmtStart;

        string? Id(int i) => i >= 0 && i < tokens.Count ? Unquote(tokens[i], s) : null;
        bool IsChar(int i, char c) => i >= 0 && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Other && s[tokens[i].Start] == c;
        bool IsWordToken(int i) => i >= 0 && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Word;
        string Raw(int i) => s.Substring(tokens[i].Start, tokens[i].End - tokens[i].Start);

        // The token under the point; a caret just after a name (before a '(' or a space) still points at it.
        var at = tokens.FindIndex(t => t.Start <= local && local < t.End);
        if (at >= 0 && Id(at) is null)
            at = tokens[at].Kind == SqlTokenKind.Other && at > 0 && tokens[at - 1].End == local && Id(at - 1) is not null ? at - 1 : -1;
        else if (at < 0) at = tokens.FindIndex(t => t.End == local && Unquote(t, s) is not null);
        if (at < 0) return null;

        // The dotted chain around it: sales.orders.id
        var first = at;
        while (IsChar(first - 1, '.') && Id(first - 2) is not null) first -= 2;
        var last = at;
        while (IsChar(last + 1, '.') && Id(last + 2) is not null) last += 2;
        var parts = new List<string>();
        for (var k = first; k <= last; k += 2) parts.Add(Id(k)!);
        var index = (at - first) / 2;
        var name = parts[index];
        var after = parts.Count - 1 - index + (IsChar(last + 1, '.') ? 1 : 0);   // o.* : o is still a qualifier
        var start = stmtStart + tokens[at].Start;
        var length = tokens[at].End - tokens[at].Start;
        int Script(int token) => stmtStart + tokens[token].Start;

        var tables = schema?.Tables ?? [];
        var derived = DerivedSources(tokens, s, tables, kind);
        var src = new Sources(tables, kind, derived);
        var uses = TableUses(tokens, s);
        var ctes = CteDeclarations(tokens, s);

        Derived? CteOf(TableInfo? t) => t is null ? null : derived.FirstOrDefault(d => d.IsCte && ReferenceEquals(d.Info, t));
        int? CteAt(string cte) => ctes.TryGetValue(cte, out var token) ? Script(token) : null;
        bool IsVirtual(TableInfo t) => derived.Any(d => ReferenceEquals(d.Info, t));
        SqlSymbol TableSymbol(TableInfo t) => CteOf(t) is not null
            ? new SqlSymbol(SqlSymbolKind.Cte, start, length, name, t, Declaration: CteAt(t.Ref.Name), IsVirtual: true)
            : new SqlSymbol(t.IsView ? SqlSymbolKind.View : SqlSymbolKind.Table, start, length, name, t, IsVirtual: IsVirtual(t));

        // Where each alias of the statement is declared, and whether a use is a derived table's alias (FROM (SELECT ...) d).
        var aliases = new List<(Use Use, int Token)>();
        foreach (var use in uses)
        {
            var p = tokens.FindIndex(t => t.Start == use.Pos);
            if (p < 0) continue;
            if (use.Alias is null)
            {
                if (IsChar(p - 1, ')') || (IsWordToken(p - 1) && Raw(p - 1).Equals("AS", StringComparison.OrdinalIgnoreCase) && IsChar(p - 2, ')')))
                    aliases.Add((use, p));
                continue;
            }
            while (IsChar(p + 1, '.') && Id(p + 2) is not null) p += 2;
            p++;
            if (IsWordToken(p) && Raw(p).Equals("AS", StringComparison.OrdinalIgnoreCase)) p++;
            if (string.Equals(Id(p), use.Alias, StringComparison.OrdinalIgnoreCase)) aliases.Add((use, p));
        }
        TableInfo? AliasTable(Use use) => use.Alias is null ? src.Find(null, use.Name) : src.Find(use.Schema, use.Name);
        SqlSymbol AliasSymbol((Use Use, int Token) a)
        {
            var t = AliasTable(a.Use);
            return new SqlSymbol(SqlSymbolKind.Alias, start, length, name, t, Declaration: Script(a.Token),
                IsVirtual: t is not null && IsVirtual(t));
        }

        // A declaration: an alias, a derived table's name, a CTE's name.
        if (aliases.FirstOrDefault(a => a.Token == at) is { Use: not null } declared) return AliasSymbol(declared);
        if (ctes.TryGetValue(name, out var cteToken) && cteToken == at && src.Find(null, name) is { } declaredCte)
            return new SqlSymbol(SqlSymbolKind.Cte, start, length, name, declaredCte, Declaration: start, IsVirtual: true);

        // A table where the statement names one (FROM, JOIN, UPDATE, INTO...).
        if (uses.FirstOrDefault(u => u.Pos == tokens[first].Start) is { } objectUse)
        {
            if (after != 0) return null;   // its schema
            return src.Find(objectUse.Schema, objectUse.Name) is { } t ? TableSymbol(t) : null;
        }

        // A call: a built-in function or a routine of the schema.
        var call = after == 0 && IsChar(last + 1, '(');
        var executed = after == 0 && IsWordToken(first - 1) && CallWords.Contains(Raw(first - 1));
        if (call || executed)
        {
            var routineSchema = parts.Count > 1 ? parts[^2] : null;
            if (call && parts.Count == 1 && SqlFunctionDocs.Describe(name, kind) is { } doc)
            {
                var cut = doc.IndexOf('\n');
                return new SqlSymbol(SqlSymbolKind.Function, start, length, name)
                    { Signature = cut < 0 ? doc : doc[..cut], Doc = cut < 0 ? null : doc[(cut + 1)..] };
            }
            if (FindRoutine(routines, routineSchema, name, kind) is { } routine)
                return new SqlSymbol(SqlSymbolKind.Routine, start, length, name, Routine: routine);
            if (call && parts.Count == 1 && SqlCompletionVocabulary.Functions(kind).Contains(name, StringComparer.OrdinalIgnoreCase))
                return new SqlSymbol(SqlSymbolKind.Function, start, length, name);
            if (call) return null;
        }

        TableInfo? Qualifier(string? qSchema, string q)
        {
            if (qSchema is not null) return src.Find(qSchema, q);
            var use = uses.FirstOrDefault(u => u.Alias is not null && string.Equals(u.Alias, q, StringComparison.OrdinalIgnoreCase))
                      ?? uses.FirstOrDefault(u => string.Equals(u.Name, q, StringComparison.OrdinalIgnoreCase));
            return use is null ? src.Find(null, q) : src.Find(use.Schema, use.Name);
        }
        SqlSymbol? ColumnSymbol(TableInfo? t)
        {
            var column = t?.Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (column is null) return null;
            // A column of a CTE or derived table is defined in its select list (or in the CTE's column list).
            var defined = derived.FirstOrDefault(d => ReferenceEquals(d.Info, t))?.ColumnTokens;
            int? declaration = defined is not null && defined.TryGetValue(column.Name, out var token) ? Script(token) : null;
            return new SqlSymbol(SqlSymbolKind.Column, start, length, name, t, column, Declaration: declaration, IsVirtual: IsVirtual(t!));
        }
        (Use Use, int Token)? AliasNamed(string alias) =>
            aliases.Where(a => string.Equals(a.Use.Alias ?? a.Use.Name, alias, StringComparison.OrdinalIgnoreCase))
                .Select(a => ((Use, int)?)a).FirstOrDefault();

        switch (after)
        {
            case 0 when parts.Count > 1:   // o.total, orders.total, sales.orders.total
                return ColumnSymbol(Qualifier(parts.Count > 2 ? parts[^3] : null, parts[^2]));
            case 1:   // o. / orders. / sales.orders.
                if (index > 0) return src.Find(parts[index - 1], name) is { } qualified ? TableSymbol(qualified) : null;
                if (AliasNamed(name) is { } alias) return AliasSymbol(alias);
                return Qualifier(null, name) is { } table ? TableSymbol(table) : null;
            case 0:
                break;
            default:
                return null;   // a schema or a database
        }

        // A bare name: a column of exactly one table of the statement, else an alias, a CTE or a table.
        if (tokens[at].Kind == SqlTokenKind.Word && SqlCompletionVocabulary.Reserved.Contains(name) && !LooseWords.Contains(name)) return null;
        var owners = Resolve(src, uses).Select(r => r.Info).Distinct()
            .Where(t => t.Columns.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (owners.Count == 1) return ColumnSymbol(owners[0]);
        if (owners.Count > 1) return null;   // ambiguous: the database would refuse it too
        if (AliasNamed(name) is { } bare) return AliasSymbol(bare);
        return src.Find(null, name) is { } named ? TableSymbol(named) : null;
    }

    private static RoutineInfo? FindRoutine(IReadOnlyList<RoutineInfo>? routines, string? schema, string name, DbKind kind)
    {
        if (routines is null) return null;
        RoutineInfo? fallback = null;
        foreach (var r in routines)
        {
            if (!string.Equals(r.Ref.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (schema is not null)
            {
                if (string.Equals(r.Ref.Schema, schema, StringComparison.OrdinalIgnoreCase)) return r;
                continue;
            }
            if (r.Ref.Schema is null || string.Equals(r.Ref.Schema, DefaultSchema(kind), StringComparison.OrdinalIgnoreCase)) return r;
            fallback ??= r;
        }
        return fallback;
    }

    /// <summary>The token of each CTE name (<c>WITH name [(...)] AS (...)</c>), by name.</summary>
    private static Dictionary<string, int> CteDeclarations(List<SqlToken> tokens, string s)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string Raw(int i) => s.Substring(tokens[i].Start, tokens[i].End - tokens[i].Start);
        bool IsKeyword(int i, string w) => i < tokens.Count && tokens[i].Kind == SqlTokenKind.Word && string.Equals(Raw(i), w, StringComparison.OrdinalIgnoreCase);
        bool IsChar(int i, char c) => i < tokens.Count && tokens[i].Kind == SqlTokenKind.Other && s[tokens[i].Start] == c;
        string? Name(int i) => i < tokens.Count && !(tokens[i].Kind == SqlTokenKind.Word && SqlCompletionVocabulary.Reserved.Contains(Raw(i)))
            ? Unquote(tokens[i], s) : null;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsKeyword(i, "WITH")) continue;
            var j = i + 1;
            if (IsKeyword(j, "RECURSIVE")) j++;
            while (Name(j) is { } name)
            {
                var k = j + 1;
                if (IsChar(k, '('))
                {
                    var names = Matching(tokens, s, k);
                    if (names < 0) break;
                    k = names + 1;
                }
                if (!IsKeyword(k, "AS")) break;
                result.TryAdd(name, j);
                k++;
                if (IsKeyword(k, "NOT")) k++;
                if (IsKeyword(k, "MATERIALIZED")) k++;
                if (!IsChar(k, '(')) break;
                var close = Matching(tokens, s, k);
                if (close < 0 || !IsChar(close + 1, ',')) break;
                j = close + 2;
            }
        }
        return result;
    }
}
