using System.Text.RegularExpressions;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// What a completion item is. <see cref="Join"/> is a whole join (<c>customers AS c ON c.id = o.customer_id</c>) or an ON
/// condition built from a foreign key; <see cref="Expansion"/> replaces a <c>*</c> by the column list; a <see cref="Snippet"/>'s
/// text is a template with tab stops (<see cref="SqlSnippets.Parse"/>).
/// </summary>
public enum CompletionKind { Keyword, Table, View, Column, Schema, Alias, Function, Join, Expansion, Snippet, Parameter }

/// <param name="Text">What replaces the typed text: already quoted for the dialect when needed.</param>
/// <param name="Label">What the list shows.</param>
/// <param name="Detail">A column's type and key flags, a table's schema, an alias's table; null when there is nothing to add.</param>
/// <param name="ReplaceStart">Offset in the script where the replaced text starts (on the opening quote when one was typed).</param>
/// <param name="ReplaceLength">Length of the replaced text, up to the caret.</param>
/// <param name="FilterText">What the typed prefix is matched against when it is not <paramref name="Label"/> (a qualified column).</param>
public sealed record CompletionItem(
    string Text, string Label, CompletionKind Kind, string? Detail, int ReplaceStart, int ReplaceLength, string? FilterText = null)
{
    public string Filter => FilterText ?? Label;

    /// <summary>The detail pane: a title line, then a few lines (type, keys, signature). Null when there is nothing to tell.</summary>
    public string? Description { get; init; }
}

/// <summary>The tables, views and routines the completion may offer: what is already loaded, never fetched while typing.</summary>
public interface ICompletionSchema
{
    IReadOnlyList<TableInfo> Tables { get; }

    /// <summary>The user's procedures and functions once loaded; empty before (and on engines without routines).</summary>
    IReadOnlyList<RoutineInfo> Routines => [];

    /// <summary>How often the table was used lately on this connection (query history): frequent tables lead the list.</summary>
    int UsageOf(TableRef table) => 0;

    /// <summary>The tables are placeholders built from the names cached at the last connect (no types, keys or comments).</summary>
    bool IsFromCache => false;
}

/// <param name="usage">Recent use count per table name (case-insensitive keys), from <see cref="TableUsage"/>.</param>
public sealed class TableListSchema(
    IReadOnlyList<TableInfo> tables, IReadOnlyDictionary<string, int>? usage = null, IReadOnlyList<RoutineInfo>? routines = null)
    : ICompletionSchema
{
    public IReadOnlyList<TableInfo> Tables { get; } = tables;

    public IReadOnlyList<RoutineInfo> Routines { get; } = routines ?? [];

    public int UsageOf(TableRef table) => usage?.GetValueOrDefault(table.Name) ?? 0;
}

/// <summary>
/// SQL autocomplete as a pure function of the script text, the caret, the loaded schema and the dialect. Only the statement
/// under the caret is analysed (the splitting rules of Ctrl+Enter). Nothing is offered inside a string literal or a comment.
/// Knows the columns of CTEs and derived tables that have an explicit select list, proposes joins and ON conditions from the
/// foreign keys, expands a <c>*</c>, offers the user's functions in expressions and procedures after EXEC / CALL.
/// Limit: a sub-query sees the tables of the whole statement.
/// </summary>
public static partial class SqlCompletion
{
    public const int MaxItems = 200;

    private enum Clause { Object, Column, Other }

    // Boosts inside a group: a whole join first, then the tables a foreign key relates to the statement, then the frequent ones.
    private const int JoinBoost = 2_000_000, RelatedBoost = 1_000_000;

    private sealed record Cand(
        string Text, string Label, CompletionKind Kind, string? Detail, string Filter, int Group, int Tie,
        int Boost = 0, Func<string?>? Doc = null);

    private static readonly HashSet<string> ObjectWords = new(StringComparer.OrdinalIgnoreCase)
        { "FROM", "JOIN", "UPDATE", "INTO", "TABLE", "TRUNCATE" };

    private static readonly HashSet<string> ColumnWords = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "WHERE", "ON", "HAVING", "SET", "RETURNING", "OUTPUT", "BY" };

    private static readonly HashSet<string> OtherWords = new(StringComparer.OrdinalIgnoreCase)
        { "VALUES", "CREATE", "ALTER", "DROP", "EXPLAIN", "LIMIT", "OFFSET", "UNION", "INTERSECT", "EXCEPT", "INSERT", "DELETE", "WITH" };

    // Reserved words that are fine as names in practice: quoting them would only add noise.
    private static readonly HashSet<string> LooseWords = new(StringComparer.OrdinalIgnoreCase)
        { "KEY", "COLUMN", "ADD", "PARTITION", "WINDOW", "OUTPUT", "APPLY", "GO", "VIEW", "TOP", "LATERAL", "TRUNCATE", "RETURNING", "NATURAL", "FETCH" };

    private static readonly Regex BlankLine = new(@"\n[ \t\r]*\n", RegexOptions.Compiled);
    private static readonly Regex GoLine = new(@"(?im)^[ \t]*GO[ \t]*\r?$", RegexOptions.Compiled);

    /// <param name="snippets">Also offer the <see cref="SqlSnippets"/> where they fit.</param>
    public static IReadOnlyList<CompletionItem> Complete(
        string text, int caret, ICompletionSchema? schema, DbKind kind, int max = MaxItems, bool snippets = false)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var options = SqlLexOptions.For(kind);
        var (stmtStart, stmtEnd) = StatementRange(text, caret, kind);
        var before = text[stmtStart..caret];
        var caretInStmt = before.Length;

        // A sentinel after the caret tells where the caret is: it becomes its own token, unless a string, a quoted identifier
        // or a comment is still open at the caret (then it is swallowed).
        var tokens = SqlLexer.Tokenize(before + "\0", options);
        var open = !(tokens.Count > 0 && tokens[^1] is { Kind: SqlTokenKind.Other } sentinel && sentinel.Start == caretInStmt);
        int replaceStart;
        string prefix;
        var quoted = false;
        if (open)
        {
            // Only a quoted identifier being typed ("Ord) is completed, never a string literal or a comment.
            // An identifier never spans lines here: a stray quote further up must not make the following lines the replaced text.
            if (tokens.Count == 0 || tokens[^1] is not { Kind: SqlTokenKind.Quoted } q || q.End <= caretInStmt || before[q.Start] != QuoteChar(kind)
                || before.IndexOf('\n', q.Start) >= 0)
                return [];
            replaceStart = q.Start;
            prefix = before[(q.Start + 1)..];
            quoted = true;
        }
        else
        {
            var ws = before.Length;
            while (ws > 0 && IsIdentChar(before[ws - 1])) ws--;
            prefix = before[ws..];
            replaceStart = ws;
            if (prefix.Length > 0 && char.IsDigit(prefix[0])) return [];
            if (IsParameterSigil(before, ws, kind)) return ParameterItems(text, stmtStart + ws - 1, caret, prefix, kind, max);
            if (ws > 0 && before[ws - 1] is '@' or '#') return [];
            // The lexer leaves an unclosed '[' as a lone character; one inside a string or a comment is not a token at all.
            if (kind == DbKind.SqlServer
                && tokens.FindLastIndex(t => t.Kind == SqlTokenKind.Other && t.Start < before.Length && before[t.Start] == '[') is >= 0 and var at
                && tokens[at].Start is var bracket && before.IndexOf(']', bracket) < 0 && before.IndexOf('\n', bracket) < 0)
            {
                replaceStart = bracket;   // [Order D: the identifier is still open
                prefix = before[(bracket + 1)..];
                quoted = true;
            }
        }
        var ctx = tokens.Where(t => t.End <= replaceStart).ToList();
        string Word(SqlToken t) => before.Substring(t.Start, t.End - t.Start);
        bool IsChar(SqlToken t, char c) => t.Kind == SqlTokenKind.Other && before[t.Start] == c;
        bool IsWord(SqlToken t, string w) => t.Kind == SqlTokenKind.Word && string.Equals(Word(t), w, StringComparison.OrdinalIgnoreCase);

        // The whole statement (aliases are often declared after the caret), without the word being typed.
        var all = text[stmtStart..Math.Max(stmtEnd, caret)];
        if (quoted)
        {
            all = all[..replaceStart] + " " + all[(replaceStart + 1)..];
            // So does a quote already closing it at the caret, which would otherwise open a string over the rest.
            if (caretInStmt < all.Length && all[caretInStmt] == QuoteChar(kind)) all = all[..caretInStmt] + " " + all[(caretInStmt + 1)..];
        }
        var stmtTokens = SqlLexer.Tokenize(all, options);
        // A dollar-quoted body is only recognised with its closing delimiter, which lies after the caret.
        if (kind == DbKind.Postgres && stmtTokens.Any(t => t.Kind == SqlTokenKind.Quoted && all[t.Start] == '$' && t.Start < caretInStmt && caretInStmt < t.End))
            return [];
        stmtTokens = stmtTokens
            .Where(t => !(t.Kind is SqlTokenKind.Word or SqlTokenKind.Quoted && t.Start < caretInStmt && t.End >= caretInStmt)).ToList();

        // ---- where in the statement the caret is ----
        var clause = Clause.Other;
        string? clauseWord = null;
        var stack = new Stack<(Clause, string?)>();
        string? objectWord = null;
        for (var i = 0; i < ctx.Count; i++)
        {
            var t = ctx[i];
            if (t.Kind == SqlTokenKind.Word)
            {
                var w = Word(t);
                if (ObjectWords.Contains(w)) { clause = Clause.Object; objectWord = w; clauseWord = w; }
                else if (ColumnWords.Contains(w)) { clause = Clause.Column; clauseWord = w; }
                else if (OtherWords.Contains(w)) { clause = Clause.Other; clauseWord = w; }
            }
            else if (IsChar(t, '('))
            {
                var introducesColumns = clause == Clause.Object && string.Equals(objectWord, "INTO", StringComparison.OrdinalIgnoreCase)
                    && i > 0 && ctx[i - 1].Kind is SqlTokenKind.Word or SqlTokenKind.Quoted;
                stack.Push((clause, clauseWord));
                clause = introducesColumns ? Clause.Column : Clause.Other;
                clauseWord = null;
            }
            else if (IsChar(t, ')') && stack.Count > 0) (clause, clauseWord) = stack.Pop();
        }

        var tables = schema?.Tables ?? [];
        var routines = schema?.Routines ?? [];
        var src = new Sources(tables, kind, DerivedSources(stmtTokens, all, tables, kind));
        var uses = TableUses(stmtTokens, all);
        // Everything above counts from the start of the statement; the items speak of the whole script.
        var scriptStart = stmtStart + replaceStart;
        var length = caret - scriptStart;
        var cands = new List<Cand>();

        // SELECT *| or SELECT o.*|: the explicit column list.
        if (ctx.Count >= 2 && prefix.Length == 0 && !quoted && IsChar(ctx[^1], '*') && clause == Clause.Column
            && string.Equals(clauseWord, "SELECT", StringComparison.OrdinalIgnoreCase))
        {
            var p = ctx[^2];
            int from;
            string? qualifier = null;
            if (IsChar(p, '.') && ctx.Count >= 3 && Unquote(ctx[^3], before) is { } q)
            {
                from = ctx[^3].Start;
                qualifier = q;
            }
            else if (IsWord(p, "SELECT") || IsWord(p, "DISTINCT") || IsWord(p, "ALL") || IsChar(p, ',')) from = ctx[^1].Start;
            else return [];
            Expansion(cands, src, uses, qualifier, qualifier is null ? null : before[ctx[^3].Start..ctx[^3].End]);
            var start = stmtStart + from;
            return Rank(cands, "", start, caret - start, max, objectsFirst: false);
        }

        if (ctx.Count > 0 && IsChar(ctx[^1], '.'))
        {
            var qualifiers = Qualifiers(ctx, before);
            if (qualifiers.Count == 0) return [];
            // EXEC sales.|: the procedures of that schema.
            var head = ctx.Count - 2 * qualifiers.Count - 1;
            if (qualifiers.Count == 1 && head >= 0 && IsProcedureCall(ctx[head], Word, kind))
            {
                AddProcedures(cands, routines, kind, quoted, qualifiers[0]);
                return Rank(cands, prefix, scriptStart, length, max, objectsFirst: false);
            }
            Qualified(cands, qualifiers, clause == Clause.Object, src, uses, quoted);
            if (qualifiers.Count == 1 && clause != Clause.Object) AddFunctions(cands, routines, kind, quoted, 0, qualifiers[0]);
            return Rank(cands, prefix, scriptStart, length, max, objectsFirst: false);
        }

        if (ctx.Count == 0)
        {
            foreach (var k in SqlCompletionVocabulary.StatementKeywords(kind)) cands.Add(Keyword(k, 0));
            if (snippets) AddSnippets(cands, kind, SnippetPlace.Statement, 1);
            return Rank(cands, prefix, scriptStart, length, max, objectsFirst: false);
        }

        var previous = ctx[^1];
        if (IsProcedureCall(previous, Word, kind))
        {
            AddProcedures(cands, routines, kind, quoted, null);
            foreach (var k in SqlCompletionVocabulary.Keywords(kind)) cands.Add(Keyword(k, 2));
            return Rank(cands, prefix, scriptStart, length, max, objectsFirst: true);
        }
        var expectsName = (previous.Kind == SqlTokenKind.Word && ObjectWords.Contains(Word(previous)))
                          || (IsChar(previous, ',') && clause == Clause.Object);
        if (clause == Clause.Object && expectsName)
        {
            var related = new HashSet<TableInfo>(ReferenceEqualityComparer.Instance);
            if (IsWord(previous, "JOIN"))
                JoinItems(cands, src, uses.Where(u => u.Pos < replaceStart).ToList(), uses, quoted, related);
            AddObjects(cands, src, schema, quoted, related);
            foreach (var k in SqlCompletionVocabulary.Keywords(kind)) cands.Add(Keyword(k, 2));
            return Rank(cands, prefix, scriptStart, length, max, objectsFirst: true);
        }

        if (clause == Clause.Column)
        {
            if (IsWord(previous, "ON")) OnConditions(cands, src, uses, previous.Start);
            AddColumns(cands, src, uses, quoted);
            AddFunctions(cands, routines, kind, quoted, 2, null);
            foreach (var f in SqlCompletionVocabulary.Functions(kind)) cands.Add(Function(f, 2, kind));
            if (snippets) AddSnippets(cands, kind, SnippetPlace.Expression, 4);
        }
        else if (clause == Clause.Other)
        {
            AddFunctions(cands, routines, kind, quoted, 1, null);
            foreach (var f in SqlCompletionVocabulary.Functions(kind)) cands.Add(Function(f, 1, kind));
            if (snippets) AddSnippets(cands, kind, SnippetPlace.Expression, 4);
        }
        else if (snippets) AddSnippets(cands, kind, SnippetPlace.AfterTable, 4);
        foreach (var k in SqlCompletionVocabulary.Keywords(kind)) cands.Add(Keyword(k, 3));
        return Rank(cands, prefix, scriptStart, length, max, objectsFirst: false);
    }

    /// <summary>The names of the tables a statement reads or writes (FROM, JOIN, UPDATE, INTO...), as written.</summary>
    public static IReadOnlyList<string> TablesIn(string sql, DbKind kind)
    {
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        var ctes = new HashSet<string>(DerivedSources(tokens, sql, [], kind).Where(d => d.IsCte).Select(d => d.Info.Ref.Name),
            StringComparer.OrdinalIgnoreCase);
        return TableUses(tokens, sql).Where(u => u.Schema is not null || !ctes.Contains(u.Name)).Select(u => u.Name).ToList();
    }

    // ---- the statement under the caret ----

    internal static (int Start, int End) StatementRange(string text, int caret, DbKind kind)
    {
        ScriptStatement? current = null;
        foreach (var s in ScriptSplitter.SplitAtBlankLines(text, kind))
        {
            if (s.Start > caret) break;
            current = s;
        }
        if (current is null) return (caret, caret);
        if (caret <= current.End) return (current.Start, current.End);

        // Past the end of the statement: still inside it (a new line of the same statement), unless a separator lies between.
        var gap = text.Substring(current.End, caret - current.End);
        var separated = SqlLexer.Tokenize(gap, SqlLexOptions.For(kind)).Any(t => t.Kind == SqlTokenKind.Semicolon)
            || BlankLine.IsMatch(gap)
            || (kind == DbKind.SqlServer && GoLine.IsMatch(gap));
        return separated ? (caret, caret) : (current.Start, caret);
    }

    // The qualifier chain in front of the caret's dot, last part first: "o." gives [o], "sales.orders." gives [orders, sales].
    private static List<string> Qualifiers(List<SqlToken> ctx, string s)
    {
        var parts = new List<string>();
        var i = ctx.Count - 2;
        while (i >= 0 && parts.Count < 2 && Unquote(ctx[i], s) is { } name)
        {
            parts.Add(name);
            if (i >= 2 && ctx[i - 1].Kind == SqlTokenKind.Other && s[ctx[i - 1].Start] == '.') i -= 2;
            else break;
        }
        return parts;
    }

    // ---- candidates ----

    private static Cand Keyword(string k, int group) => new(k, k, CompletionKind.Keyword, null, k, group, 0);

    private static Cand Function(string f, int group, DbKind kind) =>
        new(f + "(", f, CompletionKind.Function, "function", f, group, 0, Doc: () => SqlFunctionDocs.Describe(f, kind));

    private static void AddSnippets(List<Cand> cands, DbKind kind, SnippetPlace place, int group)
    {
        foreach (var s in SqlSnippets.For(kind))
            if (s.Place == place)
                cands.Add(new Cand(s.Template, s.Trigger, CompletionKind.Snippet, s.Title, s.Trigger, group, 0,
                    Doc: () => "Snippet: " + s.Title + "\n" + SqlSnippets.Preview(s.Template)));
    }

    private static string DefaultSchema(DbKind kind) => kind switch { DbKind.Postgres => "public", DbKind.SqlServer => "dbo", DbKind.Sqlite or DbKind.MySql => "", _ => throw DbKinds.NotRelational(kind) };

    private static TableInfo? FindTable(IReadOnlyList<TableInfo> tables, string? schema, string name, DbKind kind)
    {
        TableInfo? fallback = null;
        foreach (var t in tables)
        {
            if (!string.Equals(t.Ref.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (schema is not null)
            {
                if (string.Equals(t.Ref.Schema, schema, StringComparison.OrdinalIgnoreCase)) return t;
                continue;
            }
            if (t.Ref.Schema is null || string.Equals(t.Ref.Schema, DefaultSchema(kind), StringComparison.OrdinalIgnoreCase)) return t;
            fallback ??= t;
        }
        return fallback;
    }

    /// <summary>How a table is written in a FROM: bare in the default schema, qualified elsewhere.</summary>
    private static string ObjectText(TableInfo t, DbKind kind, bool force)
    {
        var schema = t.Ref.Schema;
        var plain = schema is null || string.Equals(schema, DefaultSchema(kind), StringComparison.OrdinalIgnoreCase);
        return plain ? Fmt(t.Ref.Name, kind, force) : Fmt(schema!, kind, force) + "." + Fmt(t.Ref.Name, kind, force);
    }

    private static void AddObjects(List<Cand> cands, Sources src, ICompletionSchema? schema, bool force, HashSet<TableInfo> related)
    {
        var kind = src.Kind;
        var schemas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in src.Tables)
        {
            var boost = (related.Contains(t) ? RelatedBoost : 0) + Math.Min(schema?.UsageOf(t.Ref) ?? 0, RelatedBoost - 1);
            var table = t;
            cands.Add(new Cand(ObjectText(t, kind, force), t.Ref.Name, t.IsView ? CompletionKind.View : CompletionKind.Table, t.Ref.Schema,
                t.Ref.Name, 0, 0, boost, () => TableDoc(table, src)));
            if (t.Ref.Schema is { } s && schemas.Add(s))
                cands.Add(new Cand(Fmt(s, kind, force), s, CompletionKind.Schema, "schema", s, 1, 0, Doc: () => SchemaDoc(s, src.Tables)));
        }
        foreach (var d in src.Derived)
        {
            if (!d.IsCte) continue;
            var info = d.Info;
            cands.Add(new Cand(Fmt(info.Ref.Name, kind, force), info.Ref.Name, CompletionKind.Table, "CTE", info.Ref.Name, 0, 0,
                RelatedBoost, () => TableDoc(info, src, "common table expression")));
        }
    }

    private static void Qualified(List<Cand> cands, List<string> q, bool objectContext, Sources src, List<Use> uses, bool force)
    {
        var kind = src.Kind;
        void TablesOf(string schema)
        {
            foreach (var t in src.Tables)
                if (string.Equals(t.Ref.Schema, schema, StringComparison.OrdinalIgnoreCase))
                {
                    var table = t;
                    cands.Add(new Cand(Fmt(t.Ref.Name, kind, force), t.Ref.Name, t.IsView ? CompletionKind.View : CompletionKind.Table,
                        t.Ref.Schema, t.Ref.Name, 0, 0, Doc: () => TableDoc(table, src)));
                }
        }

        var name = q[0];
        if (objectContext)
        {
            TablesOf(name);
            return;
        }

        TableInfo? table;
        if (q.Count > 1) table = src.Find(q[1], name);
        else
        {
            var use = uses.FirstOrDefault(u => u.Alias is not null && string.Equals(u.Alias, name, StringComparison.OrdinalIgnoreCase))
                      ?? uses.FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
            table = use is null ? src.Find(null, name) : src.Find(use.Schema, use.Name);
        }
        if (table is not null) AddColumnsOf(cands, table, null, kind, force, 0);
        else if (q.Count == 1) TablesOf(name);
    }

    /// <summary>The statement's tables that resolve, each under the name it is referred to by (its alias when it has one).</summary>
    private static List<(TableInfo Info, string Name, Use Use)> Resolve(Sources src, List<Use> uses)
    {
        var resolved = new List<(TableInfo Info, string Name, Use Use)>();
        foreach (var use in uses)
        {
            var table = src.Find(use.Schema, use.Name);
            if (table is null) continue;
            var name = use.Alias ?? use.Name;
            if (!resolved.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))) resolved.Add((table, name, use));
        }
        return resolved;
    }

    private static void AddColumns(List<Cand> cands, Sources src, List<Use> uses, bool force)
    {
        var kind = src.Kind;
        var resolved = Resolve(src, uses);

        // A column name several tables of the statement share is offered once per table, qualified.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (info, _, _) in resolved)
            foreach (var c in info.Columns) counts[c.Name] = counts.GetValueOrDefault(c.Name) + 1;

        for (var i = 0; i < resolved.Count; i++)
        {
            var (info, name, _) = resolved[i];
            AddColumnsOf(cands, info, c => counts[c.Name] > 1 ? Fmt(name, kind, false) + "." : null, kind, force, i);
            cands.Add(new Cand(Fmt(name, kind, force), name, CompletionKind.Alias, info.Ref.ToString(), name, 1, i,
                Doc: () => AliasDoc(name, info)));
        }
    }

    private static void AddColumnsOf(
        List<Cand> cands, TableInfo table, Func<ColumnInfo, string?>? qualifier, DbKind kind, bool force, int tableIndex)
    {
        var foreign = new HashSet<string>(table.ForeignKeys.SelectMany(f => f.Columns), StringComparer.OrdinalIgnoreCase);
        foreach (var c in table.Columns)
        {
            var detail = c.DataType;
            if (c.IsPrimaryKey) detail += " · PK";
            else if (foreign.Contains(c.Name)) detail += " · FK";
            var qualified = qualifier?.Invoke(c);
            var column = c;
            cands.Add(new Cand(
                (qualified ?? "") + Fmt(c.Name, kind, force), qualified is null ? c.Name : qualified + c.Name,
                CompletionKind.Column, detail.Length == 0 ? null : detail, c.Name, 0, tableIndex * 10_000 + c.Ordinal,
                Doc: () => ColumnDoc(table, column)));
        }
    }

    private static void Expansion(List<Cand> cands, Sources src, List<Use> uses, string? qualifier, string? typedQualifier)
    {
        var kind = src.Kind;
        List<(TableInfo Info, string Name)> parts;
        bool qualify;
        if (qualifier is not null)
        {
            var use = uses.FirstOrDefault(u => u.Alias is not null && string.Equals(u.Alias, qualifier, StringComparison.OrdinalIgnoreCase))
                      ?? uses.FirstOrDefault(u => string.Equals(u.Name, qualifier, StringComparison.OrdinalIgnoreCase));
            var table = use is null ? src.Find(null, qualifier) : src.Find(use.Schema, use.Name);
            if (table is null) return;
            parts = [(table, typedQualifier!)];
            qualify = true;
        }
        else
        {
            var resolved = Resolve(src, uses);
            parts = resolved.Select(r => (r.Info, Fmt(r.Name, kind, false))).ToList();
            qualify = resolved.Count > 1 || resolved.Any(r => r.Use.Alias is not null);
        }
        var columns = parts.SelectMany(p => p.Info.Columns.Select(c => (qualify ? p.Name + "." : "") + Fmt(c.Name, kind, false))).ToList();
        if (columns.Count == 0) return;

        var star = qualifier is null ? "*" : typedQualifier + ".*";
        var text = string.Join(", ", columns);
        var label = $"{star} → {Shorten(text, 60)}";
        var detail = columns.Count == 1 ? "1 column" : $"{columns.Count} columns";
        cands.Add(new Cand(text, label, CompletionKind.Expansion, detail, star, 0, 0,
            Doc: () => $"Expand {star} to {detail}\n" + string.Join(",\n", columns)));
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // ---- ranking ----

    private static IReadOnlyList<CompletionItem> Rank(
        List<Cand> cands, string prefix, int replaceStart, int replaceLength, int max, bool objectsFirst)
    {
        var scored = new List<(Cand C, int Tier, int Score)>(cands.Count);
        foreach (var c in cands)
            if (CompletionMatch.Of(prefix, c.Filter) is { } m) scored.Add((c, m.Tier, m.Score));

        // Where the context expects objects, the kind of item leads (tables, then schemas, then keywords); elsewhere the match does:
        // prefix first, then the starts of words, then a substring, then fuzzy. Inside that, joins and related or frequent tables lead.
        var ordered = objectsFirst
            ? scored.OrderBy(x => x.C.Group).ThenBy(x => x.Tier)
            : scored.OrderBy(x => x.Tier).ThenBy(x => x.C.Group);
        var items = new List<CompletionItem>();
        var seen = new HashSet<(string, CompletionKind)>();
        foreach (var (c, _, _) in ordered.ThenByDescending(x => x.C.Boost).ThenByDescending(x => x.Score).ThenBy(x => x.C.Tie)
                     .ThenBy(x => x.C.Filter, StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add((c.Text, c.Kind))) continue;
            items.Add(new CompletionItem(c.Text, c.Label, c.Kind, c.Detail, replaceStart, replaceLength, c.Filter == c.Label ? null : c.Filter)
            {
                Description = c.Doc?.Invoke(),
            });
            if (items.Count >= max) break;
        }
        return items;
    }

    // ---- quoting ----

    // The quote that opens an identifier being typed (MySQL reads a double quote as a string).
    private static char QuoteChar(DbKind kind) => kind == DbKind.MySql ? '`' : '"';

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>The identifier as the dialect wants it written: quoted only when it has to be (or when the user already opened a quote).</summary>
    private static string Fmt(string name, DbKind kind, bool force)
    {
        if (!force && !NeedsQuotes(name, kind)) return name;
        return kind switch
        {
            DbKind.SqlServer => "[" + name.Replace("]", "]]") + "]",
            DbKind.MySql => "`" + name.Replace("`", "``") + "`",
            DbKind.Postgres or DbKind.Sqlite => "\"" + name.Replace("\"", "\"\"") + "\"",
            _ => throw DbKinds.NotRelational(kind),
        };
    }

    internal static bool NeedsQuotes(string name, DbKind kind)
    {
        if (name.Length == 0) return true;
        if (!(char.IsLetter(name[0]) || name[0] == '_')) return true;
        foreach (var c in name)
        {
            if (!IsIdentChar(c)) return true;
            if (kind == DbKind.Postgres && char.IsUpper(c)) return true;   // PostgreSQL folds unquoted names to lower case
        }
        if (kind == DbKind.MySql && SqlCompletionVocabulary.MySqlReserved.Contains(name)) return true;
        return SqlCompletionVocabulary.Reserved.Contains(name) && !LooseWords.Contains(name);
    }
}
