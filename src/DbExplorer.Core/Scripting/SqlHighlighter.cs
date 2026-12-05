using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>What a coloured run of SQL is. Plain identifiers and punctuation get no span.</summary>
public enum SqlSyntax : byte
{
    Keyword,
    Function,
    Type,
    Number,
    /// <summary>String literal, including its prefix (N'', E'', X'') and a dollar-quoted body.</summary>
    String,
    Comment,
    Operator,
    /// <summary>@variable, @@global, $1, :name, ?1.</summary>
    Variable,
    /// <summary>Quoted identifier: "name", [name], `name`.</summary>
    Identifier,
}

/// <param name="Start">Offset in the line.</param>
public readonly record struct SqlSyntaxSpan(int Start, int Length, SqlSyntax Kind);

/// <summary>What a line starts inside of, left open by the lines before it.</summary>
public enum SqlLineMode : byte
{
    Code,
    BlockComment,
    String,
    QuotedIdentifier,
    DollarQuote,
}

/// <summary>
/// The lexer state at a line boundary: everything a line's colours depend on besides its own text. Two equal states give the
/// same colours to the same line, so a caller can stop re-highlighting once the state after an edit matches the old one.
/// </summary>
/// <param name="Quote">The closing character of the open string or identifier (<c>'</c>, <c>"</c>, <c>`</c>, <c>]</c>).</param>
/// <param name="Depth">Nesting depth of the open block comment.</param>
/// <param name="Escapes">The open string reads backslash escapes.</param>
/// <param name="Tag">The delimiter of the open dollar quote (<c>$$</c>, <c>$body$</c>).</param>
/// <param name="Body">
/// The delimiter of the PostgreSQL function or DO body the line is inside (lexed as SQL); the other fields then describe
/// the state inside that body.
/// </param>
/// <param name="Context">What the statement said so far that decides whether a dollar quote is code (AS, DO, LANGUAGE).</param>
public readonly record struct SqlLineState(SqlLineMode Mode, char Quote = '\0', int Depth = 0, bool Escapes = false, string? Tag = null,
    string? Body = null, SqlBodyContext Context = default)
{
    public static SqlLineState Start => default;
}

/// <summary>Where a PostgreSQL statement stands for its dollar-quoted body: the word before, the language named.</summary>
/// <param name="AfterAs">The last word was AS or DO: a dollar quote now is a body.</param>
/// <param name="AfterLanguage">The last word was LANGUAGE: the next one names it.</param>
/// <param name="ForeignLanguage">LANGUAGE named something else than sql or plpgsql (plpython3u...): bodies stay strings.</param>
/// <param name="SqlLanguage">LANGUAGE sql or plpgsql was named.</param>
public readonly record struct SqlBodyContext(bool AfterAs = false, bool AfterLanguage = false, bool ForeignLanguage = false, bool SqlLanguage = false);

/// <summary>
/// The language named after a body that closes on a later line (<c>$$ LANGUAGE plpython3u</c>), or null when none is:
/// lets the caller look ahead in the document. <paramref name="bodyStart"/> is the offset in the line after the opening tag.
/// </summary>
public delegate string? SqlBodyLanguage(int bodyStart, string tag);

/// <summary>
/// Line-by-line SQL syntax colouring for one engine. Follows the same lexing rules as <see cref="SqlLexer"/> (comments, quotes,
/// dollar quotes, word characters), but one line at a time from a <see cref="SqlLineState"/>, so an editor only colours the
/// lines it shows.
/// </summary>
public sealed class SqlHighlighter : ILineHighlighter
{
    // Built over the relational kinds only: a kind without a dialect makes SqlLexOptions.For throw, which in a type initialiser
    // would take every engine down with it.
    private static readonly SqlHighlighter?[] ByKind = BuildAll();

    private readonly DbKind _kind;
    private readonly SqlLexOptions _o;
    private readonly SqlHighlightVocabulary.Vocabulary _words;

    private SqlHighlighter(DbKind kind)
    {
        _kind = kind;
        _o = SqlLexOptions.For(kind);
        _words = SqlHighlightVocabulary.For(kind);
    }

    private static SqlHighlighter?[] BuildAll()
    {
        var all = new SqlHighlighter?[Enum.GetValues<DbKind>().Max(k => (int)k) + 1];
        foreach (var kind in DbKinds.Relational) all[(int)kind] = new SqlHighlighter(kind);
        return all;
    }

    public static SqlHighlighter For(DbKind kind) =>
        (uint)(int)kind < (uint)ByKind.Length && ByKind[(int)kind] is { } highlighter ? highlighter : throw DbKinds.NotRelational(kind);

    public DbKind Kind => _kind;

    /// <summary>Colours one line (without its line break) and returns the state the next line starts in.</summary>
    /// <param name="spans">Receives the spans in order; null only computes the state.</param>
    /// <param name="languageAfter">Looks past the line for the LANGUAGE of a body that opens here; null: unknown (lexed as SQL).</param>
    public SqlLineState Highlight(ReadOnlySpan<char> line, SqlLineState state, List<SqlSyntaxSpan>? spans, SqlBodyLanguage? languageAfter = null)
    {
        var ctx = state.Context;
        if (state.Body is not { } body) return Run(line, 0, state, spans, ref ctx, languageAfter) with { Context = ctx };

        // Inside a function body: SQL up to its closing tag, wherever that is (even inside a quote of the body).
        var close = line.IndexOf(body.AsSpan(), StringComparison.Ordinal);
        var inner = state with { Body = null, Context = default };
        var none = default(SqlBodyContext);
        if (close < 0) return Run(line, 0, inner, spans, ref none, null, inBody: true) with { Body = body, Context = ctx };
        Run(line[..close], 0, inner, spans, ref none, null, inBody: true);
        Add(spans, close, close + body.Length, SqlSyntax.Operator);
        ctx = default;
        return Run(line, close + body.Length, default, spans, ref ctx, languageAfter) with { Context = ctx };
    }

    // Lexes from i. Inside a body (inBody) a dollar quote is a string: only the outer statement opens a body.
    private SqlLineState Run(ReadOnlySpan<char> line, int i, SqlLineState state, List<SqlSyntaxSpan>? spans, ref SqlBodyContext ctx,
        SqlBodyLanguage? languageAfter, bool inBody = false)
    {
        var outer = _kind == DbKind.Postgres && !inBody;
        if (state.Mode != SqlLineMode.Code)
        {
            var (end, next) = Continue(line, 0, state);
            Add(spans, 0, end, state.Mode == SqlLineMode.BlockComment ? SqlSyntax.Comment
                : state.Mode == SqlLineMode.QuotedIdentifier ? SqlSyntax.Identifier : SqlSyntax.String);
            if (next.Mode != SqlLineMode.Code) return next;
            i = end;
        }

        while (i < line.Length)
        {
            var c = line[i];
            if (c is ' ' or '\t' || char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;

            // Comments.
            if (c == '-' && Peek(line, i + 1) == '-' && (!_o.MySqlComments || Peek(line, i + 2) is <= ' ' or '\u007f')
                || c == '#' && _o.MySqlComments)
            {
                Add(spans, start, line.Length, SqlSyntax.Comment);
                return default;
            }
            if (c == '/' && Peek(line, i + 1) == '*')
            {
                var open = new SqlLineState(SqlLineMode.BlockComment, Depth: 1);
                var (end, next) = Continue(line, i + 2, open);
                Add(spans, start, end, SqlSyntax.Comment);
                if (next.Mode != SqlLineMode.Code) return next;
                i = end;
                continue;
            }

            var before = ctx;
            ctx = ctx with { AfterAs = false, AfterLanguage = false };
            if (c == ';') ctx = default;

            // Strings and quoted identifiers.
            if (c == '\'')
            {
                if (!String(line, ref i, start, _o.BackslashEscapesInSingleQuotes, spans, out var open)) return open;
                if (before.AfterLanguage) ctx = Language(ctx, line[(start + 1)..Math.Max(start + 1, i - 1)]);   // LANGUAGE 'plpgsql'
                continue;
            }
            if (c == '"')
            {
                // MySQL reads "..." as a string (without ANSI_QUOTES).
                var mysql = _kind == DbKind.MySql;
                var (end, next) = Continue(line, i + 1, mysql
                    ? new SqlLineState(SqlLineMode.String, '"', Escapes: _o.BackslashEscapesInDoubleQuotes)
                    : new SqlLineState(SqlLineMode.QuotedIdentifier, '"'));
                Add(spans, start, end, mysql ? SqlSyntax.String : SqlSyntax.Identifier);
                if (next.Mode != SqlLineMode.Code) return next;
                i = end;
                continue;
            }
            if (c == '`' && _kind is DbKind.MySql or DbKind.Sqlite || c == '[' && _o.BracketIdentifiers)
            {
                var (end, next) = Continue(line, i + 1, new SqlLineState(SqlLineMode.QuotedIdentifier, c == '[' ? ']' : '`'));
                Add(spans, start, end, SqlSyntax.Identifier);
                if (next.Mode != SqlLineMode.Code) return next;
                i = end;
                continue;
            }

            // Dollar quotes and $1 parameters (PostgreSQL), $name (SQLite).
            if (c == '$')
            {
                if (_o.DollarQuotes && DollarTag(line, i) is { } tag)
                {
                    if (outer && before.AfterAs && IsCodeBody(before, languageAfter?.Invoke(i + tag.Length, tag)))
                    {
                        // The tags are quiet, the body between them is SQL.
                        Add(spans, start, i + tag.Length, SqlSyntax.Operator);
                        var from = i + tag.Length;
                        var close = line[from..].IndexOf(tag.AsSpan(), StringComparison.Ordinal);
                        var none = default(SqlBodyContext);
                        if (close < 0) return Run(line, from, default, spans, ref none, null, inBody: true) with { Body = tag };
                        Run(line[..(from + close)], from, default, spans, ref none, null, inBody: true);
                        i = from + close + tag.Length;
                        Add(spans, from + close, i, SqlSyntax.Operator);
                        continue;
                    }
                    var (end, next) = Continue(line, i + tag.Length, new SqlLineState(SqlLineMode.DollarQuote, Tag: tag));
                    Add(spans, start, end, SqlSyntax.String);
                    if (next.Mode != SqlLineMode.Code) return next;
                    i = end;
                    continue;
                }
                if (_kind == DbKind.Postgres && char.IsAsciiDigit(Peek(line, i + 1)) || _kind == DbKind.Sqlite && IsWordStart(Peek(line, i + 1)))
                {
                    i = SkipWord(line, i + 1);
                    Add(spans, start, i, SqlSyntax.Variable);
                    continue;
                }
            }

            // @variables and @@globals (not PostgreSQL, where '@' is an operator).
            if (c == '@' && _kind != DbKind.Postgres && (IsWordStart(Peek(line, i + 1)) || Peek(line, i + 1) == '@'))
            {
                i++;
                if (Peek(line, i) == '@') i++;
                i = SkipWord(line, i);
                Add(spans, start, i, SqlSyntax.Variable);
                continue;
            }

            // :name (psql variables, SQLite parameters) and ?NNN (SQLite); "::" is a PostgreSQL cast.
            if (c == ':' && _kind is DbKind.Postgres or DbKind.Sqlite && IsWordStart(Peek(line, i + 1)) && Peek(line, i - 1) != ':')
            {
                i = SkipWord(line, i + 1);
                Add(spans, start, i, SqlSyntax.Variable);
                continue;
            }
            if (c == '?' && _kind == DbKind.Sqlite)
            {
                i++;
                while (i < line.Length && char.IsAsciiDigit(line[i])) i++;
                Add(spans, start, i, SqlSyntax.Variable);
                continue;
            }

            // SQL Server temporary tables (#t, ##t) are names, not operators.
            if (c == '#' && _kind == DbKind.SqlServer && (IsWordStart(Peek(line, i + 1)) || Peek(line, i + 1) == '#'))
            {
                i = SkipWord(line, i + 1);
                continue;
            }

            if (char.IsAsciiDigit(c) || c == '.' && char.IsAsciiDigit(Peek(line, i + 1)))
            {
                i = SkipNumber(line, i);
                Add(spans, start, i, SqlSyntax.Number);
                continue;
            }

            if (IsWordStart(c))
            {
                i = SkipWord(line, i);
                // A string prefix: N'', E'', X'', B'' and U&''.
                if (Peek(line, i) == '\'' && IsStringPrefix(line[start..i]))
                {
                    var escapes = _o.BackslashEscapesInSingleQuotes || _o.BackslashEscapesInEStrings && line[start] is 'E' or 'e';
                    if (!String(line, ref i, start, escapes, spans, out var open)) return open;
                    continue;
                }
                if (Classify(line, start, i) is { } kind) Add(spans, start, i, kind);
                if (outer)
                {
                    var word = line[start..i];
                    if (before.AfterLanguage) ctx = Language(ctx, word);
                    else if (word.Equals("as", StringComparison.OrdinalIgnoreCase) || word.Equals("do", StringComparison.OrdinalIgnoreCase))
                        ctx = ctx with { AfterAs = true };
                    else if (word.Equals("language", StringComparison.OrdinalIgnoreCase)) ctx = ctx with { AfterLanguage = true };
                }
                continue;
            }

            if (IsOperator(c))
            {
                i++;
                while (i < line.Length && IsOperator(line[i]) && !(line[i] == '-' && Peek(line, i + 1) == '-')
                       && !(line[i] == '/' && Peek(line, i + 1) == '*')) i++;
                Add(spans, start, i, SqlSyntax.Operator);
                continue;
            }
            if (c == ':' && Peek(line, i + 1) is ':' or '=')
            {
                i += 2;
                Add(spans, start, i, SqlSyntax.Operator);
                continue;
            }
            i++;   // punctuation: parentheses, commas, dots, semicolons stay plain
        }
        return default;
    }

    private static SqlBodyContext Language(SqlBodyContext ctx, ReadOnlySpan<char> name) =>
        IsSqlLanguage(name) ? ctx with { SqlLanguage = true, ForeignLanguage = false } : ctx with { ForeignLanguage = true, SqlLanguage = false };

    private static bool IsSqlLanguage(ReadOnlySpan<char> name) =>
        name.Equals("sql", StringComparison.OrdinalIgnoreCase) || name.Equals("plpgsql", StringComparison.OrdinalIgnoreCase);

    // A body named sql / plpgsql before it is code; one named otherwise before or after it is a string; unknown: code.
    private static bool IsCodeBody(SqlBodyContext ctx, string? languageAfter) =>
        ctx.SqlLanguage || !ctx.ForeignLanguage && (languageAfter is null || IsSqlLanguage(languageAfter));

    // A string from its prefix at start and its opening quote at i; false when it stays open at the end of the line.
    private bool String(ReadOnlySpan<char> line, ref int i, int start, bool escapes, List<SqlSyntaxSpan>? spans, out SqlLineState open)
    {
        var (end, next) = Continue(line, i + 1,new SqlLineState(SqlLineMode.String, '\'', Escapes: escapes));
        Add(spans, start, end, SqlSyntax.String);
        open = next;
        i = end;
        return next.Mode == SqlLineMode.Code;
    }

    /// <summary>Scans from <paramref name="i"/> inside <paramref name="state"/>: where it closes, or the line end and the state left open.</summary>
    private (int End, SqlLineState Next) Continue(ReadOnlySpan<char> line, int i, SqlLineState state)
    {
        switch (state.Mode)
        {
            case SqlLineMode.BlockComment:
                var depth = state.Depth;
                while (i < line.Length)
                {
                    if (line[i] == '*' && Peek(line, i + 1) == '/')
                    {
                        i += 2;
                        if (--depth == 0) return (i, default);
                    }
                    else if (_o.NestedBlockComments && line[i] == '/' && Peek(line, i + 1) == '*') { depth++; i += 2; }
                    else i++;
                }
                return (line.Length, state with { Depth = depth });

            case SqlLineMode.String or SqlLineMode.QuotedIdentifier:
                while (i < line.Length)
                {
                    if (state.Escapes && line[i] == '\\') { i += 2; continue; }
                    if (line[i] == state.Quote)
                    {
                        if (Peek(line, i + 1) == state.Quote) { i += 2; continue; }
                        return (i + 1, default);
                    }
                    i++;
                }
                return (line.Length, state);

            case SqlLineMode.DollarQuote:
                var close = line.Slice(Math.Min(i, line.Length)).IndexOf(state.Tag.AsSpan(), StringComparison.Ordinal);
                return close < 0 ? (line.Length, state) : (i + close + state.Tag!.Length, default);

            default:
                return (i, default);
        }
    }

    // $$ or $tag$ at i (not a $1 parameter, not a '$' inside a word: the word scanner took that one).
    private string? DollarTag(ReadOnlySpan<char> line, int i)
    {
        var j = i + 1;
        if (j < line.Length && SqlLexer.IsPostgresWordStart(line[j]))
            while (j < line.Length && line[j] != '$' && SqlLexer.IsPostgresWordChar(line[j])) j++;
        return j < line.Length && line[j] == '$' ? line.Slice(i, j - i + 1).ToString() : null;
    }

    private SqlSyntax? Classify(ReadOnlySpan<char> line, int start, int end)
    {
        // A qualified name (t.count, dbo.date) is a name, whatever its last part spells.
        if (start > 0 && line[start - 1] == '.') return null;
        var word = line[start..end];
        if (_words.FunctionLookup.Contains(word) && NextIsParenthesis(line, end)) return SqlSyntax.Function;
        return _words.WordLookup.TryGetValue(word, out var kind) ? kind : null;
    }

    private static bool NextIsParenthesis(ReadOnlySpan<char> line, int i)
    {
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        return i < line.Length && line[i] == '(';
    }

    private bool IsStringPrefix(ReadOnlySpan<char> word) => word.Length == 1 && (char.ToUpperInvariant(word[0]) switch
    {
        'N' => _kind != DbKind.Postgres,
        'E' => _kind == DbKind.Postgres,
        'X' or 'B' => true,
        _ => false,
    });

    private bool IsWordStart(char c) => _o.PostgresWords ? SqlLexer.IsPostgresWordStart(c) : SqlLexer.IsWordStart(c);

    private int SkipWord(ReadOnlySpan<char> line, int i)
    {
        while (i < line.Length && (_o.PostgresWords ? SqlLexer.IsPostgresWordChar(line[i]) : SqlLexer.IsWordChar(line[i]))
               && !(_o.MySqlComments && line[i] == '#')) i++;
        return i;
    }

    private int SkipNumber(ReadOnlySpan<char> line, int i)
    {
        // 0x1F; SQL Server also takes an empty 0x (a zero-length binary).
        if (line[i] == '0' && Peek(line, i + 1) is 'x' or 'X' && (char.IsAsciiHexDigit(Peek(line, i + 2)) || _kind == DbKind.SqlServer))
        {
            i += 2;
            while (i < line.Length && char.IsAsciiHexDigit(line[i])) i++;
            return i;
        }
        // PostgreSQL 16 takes '_' between digits (1_000_000).
        var underscores = _kind == DbKind.Postgres;
        i = SkipDigits(line, i, underscores);
        if (Peek(line, i) == '.' && Peek(line, i + 1) != '.') i = SkipDigits(line, i + 1, underscores);
        if (Peek(line, i) is 'e' or 'E' && (char.IsAsciiDigit(Peek(line, i + 1)) || Peek(line, i + 1) is '+' or '-' && char.IsAsciiDigit(Peek(line, i + 2))))
        {
            i += 2;
            while (i < line.Length && char.IsAsciiDigit(line[i])) i++;
        }
        return i;
    }

    private static int SkipDigits(ReadOnlySpan<char> line, int i, bool underscores)
    {
        while (i < line.Length && (char.IsAsciiDigit(line[i]) || underscores && line[i] == '_' && char.IsAsciiDigit(Peek(line, i + 1)))) i++;
        return i;
    }

    private static bool IsOperator(char c) => c is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '|' or '&' or '^' or '~';

    private static char Peek(ReadOnlySpan<char> s, int i) => (uint)i < (uint)s.Length ? s[i] : '\0';

    private static void Add(List<SqlSyntaxSpan>? spans, int start, int end, SqlSyntax kind)
    {
        if (spans is not null && end > start) spans.Add(new SqlSyntaxSpan(start, end - start, kind));
    }
}
