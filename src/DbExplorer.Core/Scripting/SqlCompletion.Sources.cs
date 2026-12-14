using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

// The tables a statement uses, and the columns of its CTEs and derived tables (read from their select lists).
public static partial class SqlCompletion
{
    /// <param name="Pos">Offset of the name in the statement: tells the tables before the caret from the later ones.</param>
    private sealed record Use(string? Schema, string Name, string? Alias, int Pos);

    /// <summary>A CTE or a derived table, as a table of its own: its columns are the names of its select list.</summary>
    private sealed record Derived(TableInfo Info, bool IsCte, IReadOnlyDictionary<string, int>? ColumnTokens = null);

    /// <summary>The schema's tables plus the statement's own CTEs and derived tables, which hide a table of the same name.</summary>
    private sealed class Sources(IReadOnlyList<TableInfo> tables, DbKind kind, List<Derived> derived)
    {
        public IReadOnlyList<TableInfo> Tables => tables;
        public DbKind Kind => kind;
        public List<Derived> Derived => derived;

        public TableInfo? Find(string? schema, string name)
        {
            if (schema is null)
                for (var i = derived.Count - 1; i >= 0; i--)
                    if (string.Equals(derived[i].Info.Ref.Name, name, StringComparison.OrdinalIgnoreCase)) return derived[i].Info;
            return FindTable(tables, schema, name, kind);
        }
    }

    private static readonly HashSet<string> SelectListEnd = new(StringComparer.OrdinalIgnoreCase)
        { "FROM", "INTO", "WHERE", "GROUP", "ORDER", "HAVING", "LIMIT", "UNION", "INTERSECT", "EXCEPT", "WINDOW", "OFFSET", "FETCH", "FOR" };

    private static List<Use> TableUses(List<SqlToken> tokens, string s, int from = 0, int to = int.MaxValue)
    {
        to = Math.Min(to, tokens.Count);
        var uses = new List<Use>();
        string Raw(SqlToken t) => s.Substring(t.Start, t.End - t.Start);
        string? Ident(int i) => i < to ? Unquote(tokens[i], s) : null;
        bool IsKeyword(int i, string w) => i < to && tokens[i].Kind == SqlTokenKind.Word && string.Equals(Raw(tokens[i]), w, StringComparison.OrdinalIgnoreCase);
        bool IsChar(int i, char c) => i < to && tokens[i].Kind == SqlTokenKind.Other && s[tokens[i].Start] == c;
        bool IsReservedWord(int i) => tokens[i].Kind == SqlTokenKind.Word && SqlCompletionVocabulary.Reserved.Contains(Raw(tokens[i]));

        // MERGE names its source after USING (elsewhere USING lists columns: JOIN b USING (id)) and its target right after MERGE.
        var merge = false;
        for (var k = from; k < to && !merge; k++) merge = IsKeyword(k, "MERGE");

        for (var i = from; i < to; i++)
        {
            if (tokens[i].Kind != SqlTokenKind.Word) continue;
            // T-SQL "CROSS / OUTER APPLY (SELECT ...) alias": a derived table, a source of the statement like a JOIN's.
            var applyDerived = IsKeyword(i, "APPLY") && IsChar(i + 1, '(');
            if (!applyDerived && !ObjectWords.Contains(Raw(tokens[i])) && !(merge && (IsKeyword(i, "MERGE") || IsKeyword(i, "USING")))) continue;
            if (NamesNoTable(tokens, s, i)) continue;
            var allowAlias = !IsKeyword(i, "TABLE");
            var list = IsKeyword(i, "FROM");

            var j = i + 1;
            // PostgreSQL "FROM ONLY t", "UPDATE ONLY t", "TRUNCATE ONLY t": ONLY is a modifier, not the table.
            if (IsKeyword(j, "ONLY") && (IsChar(j + 1, '(') || Ident(j + 1) is not null && !IsChar(j + 1, ',') && !IsReservedWord(j + 1))) j++;
            while (j < to)
            {
                if (IsChar(j, '(') && (list || applyDerived || IsKeyword(i, "JOIN") || IsKeyword(i, "USING")))
                {
                    // A derived table: known by its alias only (its columns come from DerivedSources).
                    var close = Matching(tokens, s, j);
                    if (close < 0 || close + 1 >= to) break;
                    j = close;
                    string? alias = null;
                    if (IsKeyword(j + 1, "AS") && Ident(j + 2) is { } named) { alias = named; j += 2; }
                    else if (Ident(j + 1) is { } bare && !IsReservedWord(j + 1)) { alias = bare; j++; }
                    if (alias is null) break;
                    uses.Add(new Use(null, alias, null, tokens[j].Start));
                }
                else if (Ident(j) is { } first && !IsReservedWord(j))
                {
                    var pos = tokens[j].Start;
                    var parts = new List<string> { first };
                    while (IsChar(j + 1, '.'))
                    {
                        // T-SQL "db..t": the schema is left out, not "db".
                        if (IsChar(j + 2, '.') && Ident(j + 3) is { } skipped) { parts.Clear(); parts.Add(skipped); j += 3; }
                        else if (Ident(j + 2) is { } next) { parts.Add(next); j += 2; }
                        else break;
                    }
                    string? alias = null;
                    if (allowAlias)
                    {
                        if (IsKeyword(j + 1, "AS") && Ident(j + 2) is { } named) { alias = named; j += 2; }
                        else if (Ident(j + 1) is { } bare && !IsReservedWord(j + 1)) { alias = bare; j++; }
                    }
                    uses.Add(new Use(parts.Count > 1 ? parts[^2] : null, parts[^1], alias, pos));
                }
                else break;
                if (!list || !IsChar(j + 1, ',')) break;
                j += 2;
            }
        }
        return uses;
    }

    // FROM / UPDATE / INTO that is not followed by a table: "x IS DISTINCT FROM y", "EXTRACT(f FROM x)", "SUBSTRING(s FROM 1)",
    // "TRIM(BOTH ' ' FROM s)", "FOR UPDATE", "ON DUPLICATE KEY UPDATE a = ...", "INTO OUTFILE 'f'".
    private static bool NamesNoTable(List<SqlToken> tokens, string s, int i)
    {
        bool Word(int k, string w) => k >= 0 && k < tokens.Count && tokens[k].Kind == SqlTokenKind.Word
            && string.Equals(s.Substring(tokens[k].Start, tokens[k].End - tokens[k].Start), w, StringComparison.OrdinalIgnoreCase);
        if (Word(i, "UPDATE")) return Word(i - 1, "FOR") || Word(i - 1, "KEY");
        if (Word(i, "INTO")) return Word(i + 1, "OUTFILE") || Word(i + 1, "DUMPFILE");
        if (!Word(i, "FROM")) return false;
        if (Word(i - 1, "DISTINCT")) return true;
        // The '(' that encloses this FROM, if it belongs to one of the functions with a FROM argument.
        var depth = 0;
        for (var k = i - 1; k >= 0; k--)
        {
            if (tokens[k].Kind != SqlTokenKind.Other) continue;
            var c = s[tokens[k].Start];
            if (c == ')') depth++;
            else if (c == '(' && depth-- == 0)
                return Word(k - 1, "EXTRACT") || Word(k - 1, "SUBSTRING") || Word(k - 1, "SUBSTR") || Word(k - 1, "TRIM") || Word(k - 1, "OVERLAY");
        }
        return false;
    }

    /// <summary>Index of the ')' closing the '(' at <paramref name="open"/>; -1 when it is not closed.</summary>
    private static int Matching(List<SqlToken> tokens, string s, int open)
    {
        var depth = 0;
        for (var k = open; k < tokens.Count; k++)
        {
            if (tokens[k].Kind != SqlTokenKind.Other) continue;
            var c = s[tokens[k].Start];
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return k;
        }
        return -1;
    }

    /// <summary>The name a Word or a quoted identifier stands for; null for a string literal and anything else.</summary>
    private static string? Unquote(SqlToken t, string s)
    {
        var raw = s.Substring(t.Start, t.End - t.Start);
        if (t.Kind == SqlTokenKind.Word) return raw;
        if (t.Kind != SqlTokenKind.Quoted || raw.Length < 2) return null;
        return raw[0] switch
        {
            '"' when raw[^1] == '"' => raw[1..^1].Replace("\"\"", "\""),
            '[' when raw[^1] == ']' => raw[1..^1].Replace("]]", "]"),
            '`' when raw[^1] == '`' => raw[1..^1].Replace("``", "`"),
            _ => null,
        };
    }

    /// <summary>The CTEs (<c>WITH c [(a, b)] AS (SELECT ...)</c>) and derived tables (<c>FROM (SELECT ...) d</c>) of the statement.</summary>
    private static List<Derived> DerivedSources(List<SqlToken> tokens, string s, IReadOnlyList<TableInfo> tables, DbKind kind)
    {
        var result = new List<Derived>();
        var src = new Sources(tables, kind, result);
        string Raw(int i) => s.Substring(tokens[i].Start, tokens[i].End - tokens[i].Start);
        bool IsKeyword(int i, string w) => i >= 0 && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Word && string.Equals(Raw(i), w, StringComparison.OrdinalIgnoreCase);
        bool IsChar(int i, char c) => i >= 0 && i < tokens.Count && tokens[i].Kind == SqlTokenKind.Other && s[tokens[i].Start] == c;
        string? Name(int i) => i < tokens.Count && !(tokens[i].Kind == SqlTokenKind.Word && SqlCompletionVocabulary.Reserved.Contains(Raw(i)))
            ? Unquote(tokens[i], s) : null;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (IsKeyword(i, "WITH"))
            {
                var j = i + 1;
                if (IsKeyword(j, "RECURSIVE")) j++;
                while (Name(j) is { } name)
                {
                    var k = j + 1;
                    List<string>? names = null;
                    var nameTokens = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    if (IsChar(k, '('))
                    {
                        var closeNames = Matching(tokens, s, k);
                        if (closeNames < 0) break;
                        names = [];
                        for (var n = k + 1; n < closeNames; n++)
                            if (Unquote(tokens[n], s) is { } col) { names.Add(col); nameTokens.TryAdd(col, n); }
                        k = closeNames + 1;
                    }
                    if (!IsKeyword(k, "AS")) break;
                    k++;
                    if (IsKeyword(k, "NOT")) k++;
                    if (IsKeyword(k, "MATERIALIZED")) k++;
                    if (!IsChar(k, '(')) break;
                    var close = Matching(tokens, s, k);
                    var end = close < 0 ? tokens.Count : close;
                    var columnTokens = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var columns = SelectList(tokens, s, k + 1, end, src, columnTokens);
                    if (names is not null)
                    {
                        columns = names.Select((n, x) => new ColumnInfo(n, x < columns.Count ? columns[x].DataType : "", typeof(object), true, false, x)).ToList();
                        columnTokens = nameTokens;   // the column list names the columns, not the select list
                    }
                    result.Add(new Derived(Virtual(name, columns), true, columnTokens));
                    if (close < 0 || !IsChar(close + 1, ',')) break;
                    j = close + 2;
                }
            }
            else if (IsChar(i, '(') && IsKeyword(i + 1, "SELECT")
                     && (IsKeyword(i - 1, "FROM") || IsKeyword(i - 1, "JOIN") || IsKeyword(i - 1, "USING") || IsKeyword(i - 1, "APPLY") || IsKeyword(i - 1, "LATERAL") || IsChar(i - 1, ',')))
            {
                var close = Matching(tokens, s, i);
                if (close < 0) continue;
                var a = close + 1;
                if (IsKeyword(a, "AS")) a++;
                if (Name(a) is not { } alias) continue;
                var tokensOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                result.Add(new Derived(Virtual(alias, SelectList(tokens, s, i + 1, close, src, tokensOf)), false, tokensOf));
            }
        }
        return result;
    }

    private static TableInfo Virtual(string name, IReadOnlyList<ColumnInfo> columns) => new(new TableRef(null, name), false, columns, [], []);

    /// <summary>The output columns of the first SELECT in [start, end): aliases, plain and qualified columns, and stars of known tables.</summary>
    private static List<ColumnInfo> SelectList(
        List<SqlToken> tokens, string s, int start, int end, Sources src, Dictionary<string, int>? nameTokens = null)
    {
        string Raw(int i) => s.Substring(tokens[i].Start, tokens[i].End - tokens[i].Start);
        bool IsKeyword(int i, string w) => i < end && tokens[i].Kind == SqlTokenKind.Word && string.Equals(Raw(i), w, StringComparison.OrdinalIgnoreCase);
        bool IsChar(int i, char c) => i < end && tokens[i].Kind == SqlTokenKind.Other && s[tokens[i].Start] == c;

        var select = -1;
        var depth = 0;
        for (var k = start; k < end; k++)
        {
            if (IsChar(k, '(')) depth++;
            else if (IsChar(k, ')')) depth--;
            else if (depth == 0 && IsKeyword(k, "SELECT")) { select = k; break; }
        }
        if (select < 0) return [];

        var p = select + 1;
        if (IsKeyword(p, "DISTINCT") || IsKeyword(p, "ALL"))
        {
            p++;
            if (IsKeyword(p, "ON") && IsChar(p + 1, '(')) p = Math.Max(p, Matching(tokens, s, p + 1)) + 1;
        }
        if (IsKeyword(p, "TOP"))
        {
            p++;
            if (IsChar(p, '(')) p = Math.Max(p, Matching(tokens, s, p)) + 1;
            else while (p < end && tokens[p].Kind == SqlTokenKind.Other && char.IsDigit(s[tokens[p].Start])) p++;
            if (IsKeyword(p, "PERCENT")) p++;
            if (IsKeyword(p, "WITH") && IsKeyword(p + 1, "TIES")) p += 2;
        }

        var inner = TableUses(tokens, s, select, end);
        var resolved = inner.Select(u => (Use: u, Info: src.Find(u.Schema, u.Name))).Where(x => x.Info is not null).ToList();
        TableInfo? Source(string qualifier) => resolved.FirstOrDefault(x =>
            string.Equals(x.Use.Alias ?? x.Use.Name, qualifier, StringComparison.OrdinalIgnoreCase)).Info;
        string TypeOf(string? qualifier, string column)
        {
            var candidates = qualifier is null ? resolved.Select(x => x.Info!) : Source(qualifier) is { } one ? [one] : [];
            foreach (var t in candidates)
                foreach (var c in t.Columns)
                    if (string.Equals(c.Name, column, StringComparison.OrdinalIgnoreCase)) return c.DataType;
            return "";
        }

        var columns = new List<ColumnInfo>();
        void Add(string name, string type)
        {
            if (columns.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) return;
            columns.Add(new ColumnInfo(name, type, typeof(object), true, false, columns.Count));
        }

        var itemStart = p;
        depth = 0;
        for (var k = p; k <= end; k++)
        {
            var atEnd = k == end || (depth == 0 && tokens[k].Kind == SqlTokenKind.Word && SelectListEnd.Contains(Raw(k)));
            if (!atEnd && IsChar(k, '(')) { depth++; continue; }
            if (!atEnd && IsChar(k, ')')) { depth--; continue; }
            if (!atEnd && !(depth == 0 && IsChar(k, ','))) continue;

            var n = k - itemStart;
            if (n > 0)
            {
                var last = k - 1;
                // T-SQL "name = expression": the name leads the item, whatever the expression ends on (END, ')', a literal).
                // A select item cannot be a bare comparison, so a leading "name =" is always an alias.
                if (n >= 3 && IsChar(itemStart + 1, '=') && !IsChar(itemStart + 2, '=')
                    && (tokens[itemStart].Kind == SqlTokenKind.Word || tokens[itemStart].Kind == SqlTokenKind.Quoted)
                    && Unquote(tokens[itemStart], s) is { } assigned)
                {
                    var before = columns.Count;
                    Add(assigned, "");
                    if (columns.Count > before) nameTokens?.TryAdd(assigned, itemStart);
                }
                else if (IsChar(last, '*'))
                {
                    if (n == 1) foreach (var (_, info) in resolved) foreach (var c in info!.Columns) Add(c.Name, c.DataType);
                    else if (n == 3 && Unquote(tokens[itemStart], s) is { } q && Source(q) is { } t) foreach (var c in t.Columns) Add(c.Name, c.DataType);
                }
                else if (Unquote(tokens[last], s) is { } id
                         && !(tokens[last].Kind == SqlTokenKind.Word && SqlCompletionVocabulary.Reserved.Contains(id)))
                {
                    var before = columns.Count;
                    if (n == 1) Add(id, TypeOf(null, id));
                    else if (n == 3 && IsChar(itemStart + 1, '.') && Unquote(tokens[itemStart], s) is { } q) Add(id, TypeOf(q, id));
                    else if (!IsChar(last - 1, '.')) Add(id, "");   // expression AS name, or expression name
                    if (columns.Count > before) nameTokens?.TryAdd(id, last);
                }
            }
            if (atEnd) break;
            itemStart = k + 1;
        }
        return columns;
    }
}
