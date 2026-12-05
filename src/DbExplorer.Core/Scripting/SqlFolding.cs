using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>What a fold range stands for.</summary>
public enum SqlFoldKind : byte
{
    /// <summary>A statement written on several lines.</summary>
    Statement,

    /// <summary>BEGIN ... END, CASE ... END, IF ... END IF, LOOP ... END LOOP, WHILE / REPEAT (MySQL).</summary>
    Block,

    /// <summary>Parentheses over several lines: a sub-query, a CTE body, a column list.</summary>
    Parentheses,

    /// <summary>A block comment over several lines, or a run of line comments.</summary>
    Comment,

    /// <summary>A PostgreSQL dollar-quoted body (<c>$$ ... $$</c>).</summary>
    Body,

    /// <summary>The lines between <c>-- region</c> and <c>-- endregion</c>.</summary>
    Region,
}

/// <summary>
/// One fold range, ready for the editor: <paramref name="Start"/> is the end of the first line of the construct (the first
/// line stays visible), <paramref name="End"/> where the hidden text stops (a closing <c>)</c>, <c>END</c> or <c>$$</c> stays
/// visible after the fold; a statement's <c>;</c> too).
/// </summary>
public readonly record struct SqlFold(int Start, int End, SqlFoldKind Kind);

/// <summary>
/// The fold ranges of a script, from the lexer of its engine (strings, quoted identifiers and comments never open or close
/// a block). Pure and single-pass apart from the statement split: a few milliseconds for thousands of lines.
/// </summary>
public static class SqlFolding
{
    /// <summary>Line comments that follow each other fold from this many lines on.</summary>
    public const int MinCommentRun = 3;

    private enum Open : byte { Paren, Begin, Case, If, Loop, While, Repeat }

    // The words after BEGIN that make it a transaction (or a Service Broker command), not a block.
    private static readonly string[] NotBlockAfterBegin =
        ["TRANSACTION", "TRAN", "WORK", "DISTRIBUTED", "DEFERRED", "IMMEDIATE", "EXCLUSIVE", "ISOLATION", "READ", "DIALOG", "CONVERSATION"];

    /// <summary>The fold ranges of <paramref name="text"/>, sorted by start; at most one per first line (the widest).</summary>
    public static IReadOnlyList<SqlFold> Compute(string text, DbKind kind)
    {
        if (text.Length == 0) return [];
        var lines = new LineIndex(text);
        var raw = new List<(int Start, int Tail, SqlFoldKind Kind)>();
        Collect(text, 0, text.Length, kind, raw, depth: 0);

        // A statement that opens with its own block ("BEGIN ... END") folds as that block, which leaves its END visible.
        var opens = new HashSet<int>(raw.Where(r => r.Kind != SqlFoldKind.Statement).Select(r => r.Start));
        var folds = new List<SqlFold>(raw.Count);
        foreach (var (start, tail, foldKind) in raw)
        {
            if (foldKind == SqlFoldKind.Statement && opens.Contains(start)) continue;
            var foldStart = lines.LineEnd(start);
            if (tail <= foldStart || !HasText(text, foldStart, tail)) continue;
            folds.Add(new SqlFold(foldStart, tail, foldKind));
        }
        folds.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        var result = new List<SqlFold>(folds.Count);
        foreach (var fold in folds)
            if (result.Count == 0 || result[^1].Start != fold.Start) result.Add(fold);
        return result;
    }

    // The constructs of text[from..to) (a dollar body is lexed again, as the SQL it usually holds).
    private static void Collect(string text, int from, int to, DbKind kind, List<(int, int, SqlFoldKind)> raw, int depth)
    {
        var part = from == 0 && to == text.Length ? text : text[from..to];
        var options = SqlLexOptions.For(kind);
        var tokens = SqlLexer.Tokenize(part, options);
        Comments(part, from, tokens, options, raw);
        Blocks(text, part, from, tokens, kind, raw, depth);
        Statements(part, from, tokens, kind, raw);
    }

    private static void Statements(string text, int shift, List<SqlToken> tokens, DbKind kind, List<(int, int, SqlFoldKind)> raw)
    {
        if (tokens.Count == 0) return;
        // Whole constructs (IF ... BEGIN ...; END ELSE ...), not the pieces between their ';': the folds must nest.
        foreach (var statement in ScriptSplitter.SplitKeepingConstructs(text, kind))
        {
            // The comments in front of a statement belong to it, but they fold on their own: the statement starts at its code.
            var first = FirstTokenAtOrAfter(tokens, statement.Start);
            if (first < 0 || tokens[first].Start >= statement.End) continue;
            raw.Add((shift + tokens[first].Start, shift + ClosingEndStart(text, tokens, statement.End), SqlFoldKind.Statement));
        }
    }

    // A T-SQL construct ends with its END (END TRY / END CATCH): that line stays visible when folded, as for a block.
    private static int ClosingEndStart(string text, List<SqlToken> tokens, int end)
    {
        var last = FirstTokenAtOrAfter(tokens, end) is var after and >= 0 ? after - 1 : tokens.Count - 1;
        if (last > 0 && tokens[last].Kind == SqlTokenKind.Word && (Is(Word(text, tokens[last]), "TRY") || Is(Word(text, tokens[last]), "CATCH"))
            && tokens[last - 1].Kind == SqlTokenKind.Word && Is(Word(text, tokens[last - 1]), "END")) last--;
        return last >= 0 && tokens[last].Kind == SqlTokenKind.Word && Is(Word(text, tokens[last]), "END") && !SqlLexer.IsNamePart(text, tokens, last)
            ? tokens[last].Start : end;
    }

    private static int FirstTokenAtOrAfter(List<SqlToken> tokens, int offset)
    {
        int lo = 0, hi = tokens.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            if (tokens[mid].Start >= offset) { found = mid; hi = mid - 1; }
            else lo = mid + 1;
        }
        return found;
    }

    private static void Blocks(string whole, string text, int shift, List<SqlToken> tokens, DbKind kind, List<(int, int, SqlFoldKind)> raw, int depth)
    {
        var plsql = kind is DbKind.Postgres or DbKind.MySql;   // END IF / END LOOP / END CASE exist there
        var stack = new List<(Open Kind, int Start)>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == SqlTokenKind.Other)
            {
                var c = text[token.Start];
                if (c == '(') stack.Add((Open.Paren, token.Start));
                else if (c == ')' && PopTo(stack, k => k == Open.Paren) is { } start)
                    raw.Add((shift + start, shift + token.Start, SqlFoldKind.Parentheses));
                continue;
            }
            if (token.Kind == SqlTokenKind.Quoted)
            {
                if (kind == DbKind.Postgres && text[token.Start] == '$') DollarBody(whole, text, shift, token, kind, raw, depth);
                continue;
            }
            if (token.Kind != SqlTokenKind.Word) continue;

            var word = Word(text, token);
            if (SqlLexer.IsNamePart(text, tokens, i)) continue;   // @end, @case: variables
            if (Is(word, "CASE")) stack.Add((Open.Case, token.Start));
            else if (Is(word, "BEGIN"))
            {
                if (IsBlockBegin(text, tokens, i)) stack.Add((Open.Begin, token.Start));
            }
            else if (plsql && Is(word, "IF"))
            {
                if (AtStatementStart(text, tokens, i)) stack.Add((Open.If, token.Start));
            }
            else if (plsql && Is(word, "LOOP"))
            {
                stack.Add((Open.Loop, token.Start));   // after END, LOOP is taken with it below
            }
            else if (kind == DbKind.MySql && (Is(word, "WHILE") || Is(word, "REPEAT")))
            {
                if (AtStatementStart(text, tokens, i)) stack.Add((Is(word, "WHILE") ? Open.While : Open.Repeat, token.Start));
            }
            else if (Is(word, "END"))
            {
                var next = i + 1 < tokens.Count && tokens[i + 1].Kind == SqlTokenKind.Word ? Word(text, tokens[i + 1]) : default;
                if (Is(next, "CONVERSATION")) continue;   // T-SQL END CONVERSATION is a statement
                Open? closes = !plsql || next.IsEmpty ? null
                    : Is(next, "IF") ? Open.If : Is(next, "LOOP") ? Open.Loop : Is(next, "CASE") ? Open.Case
                    : Is(next, "WHILE") ? Open.While : Is(next, "REPEAT") ? Open.Repeat : null;
                int? start;
                if (closes is { } wanted)
                {
                    start = PopTo(stack, k => k == wanted);
                    i++;   // the word after END is part of it
                }
                else start = PopTo(stack, k => k is Open.Begin or Open.Case);
                if (start is { } s) raw.Add((shift + s, shift + token.Start, SqlFoldKind.Block));
            }
        }
    }

    // A PostgreSQL body: folds between its quotes, and what it holds folds too (one level of nesting is plenty).
    private static void DollarBody(string whole, string text, int shift, SqlToken token, DbKind kind, List<(int, int, SqlFoldKind)> raw, int depth)
    {
        var tagEnd = text.IndexOf('$', token.Start + 1);
        if (tagEnd < 0 || tagEnd >= token.End) return;
        var tagLength = tagEnd - token.Start + 1;
        var closed = token.End - token.Start >= 2 * tagLength
                     && string.CompareOrdinal(text, token.End - tagLength, text, token.Start, tagLength) == 0;
        var innerEnd = closed ? token.End - tagLength : token.End;
        raw.Add((shift + token.Start, shift + innerEnd, SqlFoldKind.Body));
        if (depth < 2 && innerEnd > token.Start + tagLength)
            Collect(whole, shift + token.Start + tagLength, shift + innerEnd, kind, raw, depth + 1);
    }

    private static void Comments(string text, int shift, List<SqlToken> tokens, SqlLexOptions options, List<(int, int, SqlFoldKind)> raw)
    {
        var regions = new Stack<int>();
        int runStart = -1, runEnd = -1, runCount = 0, runLastLine = -2;
        var lines = new LineIndex(text);

        void EndRun()
        {
            if (runCount >= MinCommentRun) raw.Add((shift + runStart, shift + runEnd, SqlFoldKind.Comment));
            runCount = 0;
            runLastLine = -2;
        }

        var gapStart = 0;
        for (var t = 0; t <= tokens.Count; t++)
        {
            var gapEnd = t < tokens.Count ? tokens[t].Start : text.Length;
            var j = gapStart;
            while (j < gapEnd)
            {
                if (text[j] is ' ' or '\t' or '\r' or '\n' or '\f' or '\v' || !SqlLexer.TrySkipComment(text, j, options, out var end))
                {
                    j++;
                    continue;
                }
                var commentEnd = end > j && text[end - 1] == '\r' ? end - 1 : end;
                var isLine = text[j] != '/';
                if (!isLine)
                {
                    EndRun();
                    raw.Add((shift + j, shift + commentEnd, SqlFoldKind.Comment));
                }
                else if (RegionMarker(text, j, commentEnd) is { } opens)
                {
                    EndRun();
                    if (opens) regions.Push(j);
                    else if (regions.Count > 0) raw.Add((shift + regions.Pop(), shift + commentEnd, SqlFoldKind.Region));
                }
                else
                {
                    var line = lines.LineOf(j);
                    var alone = lines.IsBlankBefore(j);
                    if (!alone || line != runLastLine + 1) EndRun();
                    if (alone)
                    {
                        if (runCount == 0) runStart = j;
                        runCount++;
                        runEnd = commentEnd;
                        runLastLine = line;
                    }
                }
                j = Math.Max(end, j + 1);
            }
            if (t < tokens.Count)
            {
                // Code between two comments ends the run.
                if (runCount > 0) EndRun();
                gapStart = tokens[t].End;
            }
        }
        EndRun();
    }

    // "-- region name" opens (true), "-- endregion" closes (false); "#region" (and MySQL's "# region") too.
    private static bool? RegionMarker(string text, int start, int end)
    {
        var body = text.AsSpan(start, end - start).TrimStart("-#/").TrimStart().TrimStart('#');
        bool Starts(ReadOnlySpan<char> s, string word) =>
            s.StartsWith(word, StringComparison.OrdinalIgnoreCase) && (s.Length == word.Length || char.IsWhiteSpace(s[word.Length]));
        if (Starts(body, "region")) return true;
        if (Starts(body, "endregion") || Starts(body, "end region")) return false;
        return null;
    }

    private static bool IsBlockBegin(string text, List<SqlToken> tokens, int i)
    {
        if (i + 1 >= tokens.Count) return false;
        var next = tokens[i + 1];
        if (next.Kind == SqlTokenKind.Semicolon) return false;   // BEGIN; starts a transaction
        if (next.Kind != SqlTokenKind.Word) return true;
        var word = Word(text, next);
        foreach (var w in NotBlockAfterBegin)
            if (Is(word, w)) return false;
        return true;
    }

    // IF / WHILE / REPEAT as a statement of a procedural body, not IF EXISTS of a DDL nor the IF() / REPEAT() functions.
    private static bool AtStatementStart(string text, List<SqlToken> tokens, int i)
    {
        if (i + 1 < tokens.Count && tokens[i + 1].Kind == SqlTokenKind.Other && text[tokens[i + 1].Start] == '(' &&
            !Is(Word(text, tokens[i]), "IF")) return false;
        if (i == 0) return true;
        var previous = tokens[i - 1];
        if (previous.Kind == SqlTokenKind.Semicolon) return true;
        if (previous.Kind == SqlTokenKind.Other) return text[previous.Start] == ':';   // a label
        if (previous.Kind != SqlTokenKind.Word) return false;
        var word = Word(text, previous);
        return Is(word, "THEN") || Is(word, "ELSE") || Is(word, "BEGIN") || Is(word, "LOOP") || Is(word, "DO");
    }

    // Pops the entries down to the nearest one matching (unclosed ones above it are dropped); null when there is none.
    private static int? PopTo(List<(Open Kind, int Start)> stack, Func<Open, bool> matches)
    {
        for (var k = stack.Count - 1; k >= 0; k--)
        {
            if (!matches(stack[k].Kind)) continue;
            var start = stack[k].Start;
            stack.RemoveRange(k, stack.Count - k);
            return start;
        }
        return null;
    }

    private static ReadOnlySpan<char> Word(string text, SqlToken token) => text.AsSpan(token.Start, token.End - token.Start);

    private static bool Is(ReadOnlySpan<char> word, string keyword) => word.Equals(keyword, StringComparison.OrdinalIgnoreCase);

    private static bool HasText(string text, int from, int to)
    {
        for (var i = from; i < to; i++)
            if (!char.IsWhiteSpace(text[i])) return true;
        return false;
    }

    /// <summary>Line starts of a text, for the line of an offset and the end of its line.</summary>
    private sealed class LineIndex
    {
        private readonly string _text;
        private readonly List<int> _starts = [0];

        public LineIndex(string text)
        {
            _text = text;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') _starts.Add(i + 1);
                else if (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')) _starts.Add(i + 1);
            }
        }

        public int LineOf(int offset)
        {
            var index = _starts.BinarySearch(offset);
            return index >= 0 ? index : ~index - 1;
        }

        /// <summary>The offset of the line break that ends the line of <paramref name="offset"/> (or the end of the text).</summary>
        public int LineEnd(int offset)
        {
            var line = LineOf(offset);
            if (line + 1 >= _starts.Count) return _text.Length;
            var end = _starts[line + 1] - 1;
            if (end > 0 && _text[end] == '\n' && _text[end - 1] == '\r') end--;
            return end;
        }

        /// <summary>Only blanks between the start of its line and <paramref name="offset"/>.</summary>
        public bool IsBlankBefore(int offset)
        {
            for (var i = _starts[LineOf(offset)]; i < offset; i++)
                if (_text[i] is not (' ' or '\t')) return false;
            return true;
        }
    }
}
