namespace DbExplorer.Core.Scripting;

/// <summary>
/// One change of the editor text: replace <see cref="Length"/> characters at <see cref="Start"/> by <see cref="Text"/>, then
/// select from <see cref="Anchor"/> to <see cref="Caret"/> (no selection when they are equal). The editor applies it as one
/// undo step.
/// </summary>
public readonly record struct EditorEdit(int Start, int Length, string Text, int Anchor, int Caret);

/// <summary>
/// The line commands of the SQL editor as pure functions of (text, selection), so they are tested without an editor.
/// A selection is an anchor and a caret (either order). A selection that ends at the very start of a line does not take
/// that line (the usual result of selecting whole lines with Shift+Down). Null: the command changes nothing.
/// </summary>
public static class LineEdits
{
    /// <summary>Shift+Alt+Down / Up: copies the lines of the selection below (the selection follows the copy) or above.</summary>
    public static EditorEdit? Duplicate(string text, int anchor, int caret, bool down)
    {
        var (start, end) = Block(text, anchor, caret);
        var block = text[start..end];
        var nl = NewLine(text);
        if (!down) return new EditorEdit(start, 0, block + nl, anchor, caret);
        var shift = nl.Length + block.Length;
        return new EditorEdit(end, 0, nl + block, anchor + shift, caret + shift);
    }

    /// <summary>Alt+Up / Down: swaps the lines of the selection with the line above or below; the selection moves with them.</summary>
    public static EditorEdit? Move(string text, int anchor, int caret, bool up)
    {
        var (start, end) = Block(text, anchor, caret);
        var block = text[start..end];
        if (up)
        {
            if (start == 0) return null;
            var prevStart = LineStart(text, start - 1);
            var prevEnd = LineEnd(text, prevStart);
            var between = text[prevEnd..start];
            var prev = text[prevStart..prevEnd];
            var shift = -(prev.Length + between.Length);
            return new EditorEdit(prevStart, end - prevStart, block + between + prev, anchor + shift, caret + shift);
        }
        if (end >= text.Length) return null;
        var nlLength = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1;
        var nextStart = end + nlLength;
        var nextEnd = LineEnd(text, nextStart);
        var next = text[nextStart..nextEnd];
        var down = next.Length + nlLength;
        return new EditorEdit(start, nextEnd - start, next + text[end..nextStart] + block, anchor + down, caret + down);
    }

    /// <summary>Ctrl+D: removes the lines of the selection with their line break; the caret goes to the start of the next line.</summary>
    public static EditorEdit? Delete(string text, int anchor, int caret)
    {
        if (text.Length == 0) return null;
        var (start, end) = Block(text, anchor, caret);
        if (end < text.Length)
        {
            var nlLength = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1;
            return new EditorEdit(start, end + nlLength - start, "", start, start);
        }
        // The last line: its line break is the one before it, and the caret lands on the line that is now last.
        if (start == 0) return new EditorEdit(0, end, "", 0, 0);
        var from = start - 1;
        if (from > 0 && text[from] == '\n' && text[from - 1] == '\r') from--;
        var target = LineStart(text, from);
        return new EditorEdit(from, end - from, "", target, target);
    }

    /// <summary>
    /// Shift+Alt+A: wraps the selection in <c>/* */</c>, or takes the markers off when the selection (or, without one, the
    /// current line without its indentation) already starts with <c>/*</c> and ends with <c>*/</c>.
    /// </summary>
    public static EditorEdit? ToggleBlockComment(string text, int anchor, int caret)
    {
        int start = Math.Min(anchor, caret), end = Math.Max(anchor, caret);
        var selected = end > start;
        if (!selected)
        {
            var lineStart = LineStart(text, start);
            var lineEnd = LineEnd(text, lineStart);
            var content = text[lineStart..lineEnd];
            if (content.Trim().Length == 0)
                return new EditorEdit(start, 0, "/*  */", start + 3, start + 3);   // an empty line: the caret between the markers
            start = lineStart + (content.Length - content.TrimStart().Length);
            end = lineEnd - (content.Length - content.TrimEnd().Length);
        }

        var inner = text[start..end];
        if (inner.Length >= 4 && inner.StartsWith("/*", StringComparison.Ordinal) && inner.EndsWith("*/", StringComparison.Ordinal))
        {
            var open = inner.Length > 4 && inner[2] == ' ' ? 3 : 2;
            var close = inner.Length - open > 2 && inner[^3] == ' ' ? 3 : 2;
            var bare = inner[open..^close];
            return selected
                ? new EditorEdit(start, inner.Length, bare, start, start + bare.Length)
                : new EditorEdit(start, inner.Length, bare, Shift(caret, start, -open, bare.Length), Shift(caret, start, -open, bare.Length));
        }

        var wrapped = "/* " + inner + " */";
        return selected
            ? new EditorEdit(start, inner.Length, wrapped, start, start + wrapped.Length)
            : new EditorEdit(start, inner.Length, wrapped, Shift(caret, start, 3, wrapped.Length), Shift(caret, start, 3, wrapped.Length));
    }

    // The caret keeps its place in the text it was in, clamped to the replaced range.
    private static int Shift(int caret, int start, int by, int length) => Math.Clamp(caret + by, start, start + length);

    /// <summary>
    /// Ctrl+F3 / Ctrl+Shift+F3: without a selection, selects the word at the caret; with one, the next (or previous) place the
    /// same text appears, ignoring case and wrapping around. Null when there is no word or no other occurrence.
    /// </summary>
    public static (int Start, int End)? NextOccurrence(string text, int anchor, int caret, bool forward)
    {
        int start = Math.Min(anchor, caret), end = Math.Max(anchor, caret);
        if (end == start)
        {
            var (ws, we) = WordAround(text, caret);
            return we > ws ? (ws, we) : null;
        }
        var needle = text[start..end];
        int found;
        if (forward)
        {
            found = text.IndexOf(needle, end, StringComparison.OrdinalIgnoreCase);
            if (found < 0) found = text.IndexOf(needle, 0, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            found = start > 0 ? text.LastIndexOf(needle, start - 1, StringComparison.OrdinalIgnoreCase) : -1;
            if (found + needle.Length > start) found = -1;   // overlaps the selection itself
            if (found < 0) found = text.LastIndexOf(needle, StringComparison.OrdinalIgnoreCase);
        }
        return found < 0 || found == start ? null : (found, found + needle.Length);
    }

    /// <summary>The identifier the caret touches (letters, digits, <c>_ @ # $</c>); an empty range when there is none.</summary>
    public static (int Start, int End) WordAround(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var s = caret;
        while (s > 0 && IsWordChar(text[s - 1])) s--;
        var e = caret;
        while (e < text.Length && IsWordChar(text[e])) e++;
        return (s, e);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';

    /// <summary>The whole lines the selection touches: from the start of the first to the end of the last (line break excluded).</summary>
    public static (int Start, int End) Block(string text, int anchor, int caret)
    {
        int min = Math.Clamp(Math.Min(anchor, caret), 0, text.Length), max = Math.Clamp(Math.Max(anchor, caret), 0, text.Length);
        var start = LineStart(text, min);
        var lastStart = LineStart(text, max);
        if (max > min && max == lastStart && max > start) lastStart = LineStart(text, max - 1);   // only touches that line
        return (start, LineEnd(text, lastStart));
    }

    private static int LineStart(string text, int pos)
    {
        var i = Math.Clamp(pos, 0, text.Length);
        while (i > 0 && text[i - 1] != '\n') i--;
        return i;
    }

    private static int LineEnd(string text, int pos)
    {
        var i = pos;
        while (i < text.Length && text[i] != '\n' && text[i] != '\r') i++;
        return i;
    }

    private static string NewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}
