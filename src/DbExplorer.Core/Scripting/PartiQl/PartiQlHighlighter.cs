namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>
/// Line-by-line PartiQL colouring. Same rules as <see cref="PartiQlLexer"/> (<c>'..'</c> strings and <c>".."</c> names with
/// doubled-quote escapes, <c>--</c> and non-nested <c>/* */</c> comments) but one line at a time from a <see cref="SqlLineState"/>,
/// so it plugs into the editor's per-line cache.
/// </summary>
public sealed class PartiQlHighlighter : ILineHighlighter
{
    public static PartiQlHighlighter Instance { get; } = new();

    private PartiQlHighlighter() { }

    public SqlLineState Highlight(ReadOnlySpan<char> line, SqlLineState state, List<SqlSyntaxSpan>? spans, SqlBodyLanguage? languageAfter = null)
    {
        var i = 0;
        if (state.Mode != SqlLineMode.Code)
        {
            var (end, next) = Continue(line, 0, state);
            Add(spans, 0, end, state.Mode switch
            {
                SqlLineMode.BlockComment => SqlSyntax.Comment,
                SqlLineMode.QuotedIdentifier => SqlSyntax.Identifier,
                _ => SqlSyntax.String,
            });
            if (next.Mode != SqlLineMode.Code) return next;
            i = end;
        }

        while (i < line.Length)
        {
            var c = line[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;

            if (c == '-' && Peek(line, i + 1) == '-')
            {
                Add(spans, start, line.Length, SqlSyntax.Comment);
                return default;
            }
            if (c == '/' && Peek(line, i + 1) == '*')
            {
                var (end, next) = Continue(line, i + 2, new SqlLineState(SqlLineMode.BlockComment, Depth: 1));
                Add(spans, start, end, SqlSyntax.Comment);
                if (next.Mode != SqlLineMode.Code) return next;
                i = end;
                continue;
            }
            if (c is '\'' or '"')
            {
                var isString = c == '\'';
                var (end, next) = Continue(line, i + 1,
                    new SqlLineState(isString ? SqlLineMode.String : SqlLineMode.QuotedIdentifier, c));
                Add(spans, start, end, isString ? SqlSyntax.String : SqlSyntax.Identifier);
                if (next.Mode != SqlLineMode.Code) return next;
                i = end;
                continue;
            }
            if (c == '?')
            {
                i++;
                Add(spans, start, i, SqlSyntax.Variable);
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
                while (i < line.Length && IsWordChar(line[i])) i++;
                // A qualified name (t.size) is a name, whatever its last part spells.
                if (start > 0 && line[start - 1] == '.') continue;
                var word = line[start..i];
                if (PartiQlVocabulary.FunctionSet.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word) && NextIsParenthesis(line, i))
                    Add(spans, start, i, SqlSyntax.Function);
                else if (PartiQlVocabulary.KeywordSet.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word))
                    Add(spans, start, i, SqlSyntax.Keyword);
                continue;
            }
            if (IsOperator(c))
            {
                i++;
                while (i < line.Length && IsOperator(line[i])
                       && !(line[i] == '-' && Peek(line, i + 1) == '-') && !(line[i] == '/' && Peek(line, i + 1) == '*')) i++;
                Add(spans, start, i, SqlSyntax.Operator);
                continue;
            }
            i++;   // brackets, commas, dots, semicolons stay plain
        }
        return default;
    }

    // Where the string, name or comment closes (a doubled quote is an escaped quote), or the line end with the state left open.
    private static (int End, SqlLineState Next) Continue(ReadOnlySpan<char> line, int i, SqlLineState state)
    {
        if (state.Mode == SqlLineMode.BlockComment)
        {
            var close = line[Math.Min(i, line.Length)..].IndexOf("*/".AsSpan(), StringComparison.Ordinal);
            return close < 0 ? (line.Length, state) : (i + close + 2, default);
        }
        while (i < line.Length)
        {
            if (line[i] == state.Quote)
            {
                if (Peek(line, i + 1) == state.Quote) { i += 2; continue; }
                return (i + 1, default);
            }
            i++;
        }
        return (line.Length, state);
    }

    private static int SkipNumber(ReadOnlySpan<char> line, int i)
    {
        while (i < line.Length && (char.IsAsciiDigit(line[i]) || line[i] == '.')) i++;
        if (i < line.Length && line[i] is 'e' or 'E')
        {
            var j = i + 1;
            if (j < line.Length && line[j] is '+' or '-') j++;
            if (j < line.Length && char.IsAsciiDigit(line[j]))
            {
                while (j < line.Length && char.IsAsciiDigit(line[j])) j++;
                i = j;
            }
        }
        return i;
    }

    private static bool NextIsParenthesis(ReadOnlySpan<char> line, int i)
    {
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        return i < line.Length && line[i] == '(';
    }

    private static bool IsOperator(char c) => c is '=' or '<' or '>' or '!' or '+' or '-' or '*' or '/' or '%';
    private static bool IsWordStart(char c) => char.IsAsciiLetter(c) || c == '_' || c > 0x7F;
    private static bool IsWordChar(char c) => IsWordStart(c) || char.IsAsciiDigit(c);
    private static char Peek(ReadOnlySpan<char> line, int i) => i < line.Length ? line[i] : '\0';

    private static void Add(List<SqlSyntaxSpan>? spans, int start, int end, SqlSyntax kind)
    {
        if (spans is not null && end > start) spans.Add(new SqlSyntaxSpan(start, end - start, kind));
    }
}
