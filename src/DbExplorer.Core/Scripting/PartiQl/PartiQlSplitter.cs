namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>
/// Splits a PartiQL script into statements. A statement ends at a <c>;</c> token or at a blank line outside strings, quoted names,
/// comments and open brackets. Works on lexer tokens only: it never searches the raw text for <c>;</c>.
/// </summary>
public static class PartiQlSplitter
{
    public static IReadOnlyList<ScriptStatement> Split(string text)
    {
        var result = new List<ScriptStatement>();
        if (string.IsNullOrEmpty(text)) return result;
        var tokens = PartiQlLexer.Tokenize(text);

        var regionStart = 0;     // first char after the previous boundary
        var first = -1;          // start of the current fragment's first token
        var last = 0;            // end of its last significant non-semicolon token
        var depth = 0;
        var lineHasContent = false;
        var pos = 0;

        void Flush(int nextRegionStart)
        {
            if (first >= 0)
            {
                var start = regionStart;
                while (start < first && char.IsWhiteSpace(text[start])) start++;
                result.Add(new ScriptStatement(text[start..last], start, last));
            }
            regionStart = nextRegionStart;
            first = -1;
            depth = 0;
        }

        // The gap between two tokens holds only white space and comments: a line made of white space alone ends a statement.
        void ScanGap(int end)
        {
            var i = pos;
            while (i < end)
            {
                var c = text[i];
                if (c == '-' && i + 1 < end && text[i + 1] == '-')
                {
                    lineHasContent = true;
                    while (i < end && text[i] != '\n' && text[i] != '\r') i++;
                }
                else if (c == '/' && i + 1 < end && text[i + 1] == '*')
                {
                    lineHasContent = true;
                    var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = close < 0 || close + 2 > end ? end : close + 2;
                }
                else if (c == '\n' || c == '\r')
                {
                    var next = c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? i + 2 : i + 1;
                    if (!lineHasContent && depth == 0 && first >= 0) Flush(next);
                    lineHasContent = false;
                    i = next;
                }
                else i++;
            }
        }

        foreach (var t in tokens)
        {
            ScanGap(t.Start);
            pos = t.End;
            lineHasContent = true;
            if (t.Kind == PartiQlTokenKind.Semicolon) { Flush(t.End); continue; }
            if (first < 0) first = t.Start;
            last = t.End;
            if (t.Kind == PartiQlTokenKind.Other)
            {
                var c = text[t.Start];
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}' && depth > 0) depth--;
            }
        }
        ScanGap(text.Length);
        Flush(text.Length);
        return result;
    }

    /// <summary>The statement containing the caret, else the closest one above, else the first. Null when the text has none.</summary>
    public static ScriptStatement? StatementAtCaret(string text, int offset)
    {
        var all = Split(text);
        if (all.Count == 0) return null;
        offset = Math.Clamp(offset, 0, text.Length);
        ScriptStatement? hit = null;
        foreach (var s in all)
            if (s.Start <= offset) hit = s;
        return hit ?? all[0];
    }
}
