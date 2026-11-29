namespace DbExplorer.Core.Scripting;

/// <summary>One selection of the editor: the caret is the end that moves, the anchor the end that stays. Equal: a bare caret.</summary>
public readonly record struct TextSelection(int Anchor, int Caret)
{
    public int Start => Math.Min(Anchor, Caret);

    public int End => Math.Max(Anchor, Caret);

    public int Length => End - Start;

    public bool IsEmpty => Anchor == Caret;

    /// <summary>The caret before the anchor (selected from right to left).</summary>
    public bool IsBackward => Caret < Anchor;

    public static TextSelection At(int offset) => new(offset, offset);

    /// <summary>The range from start to end, the caret at <paramref name="backward"/> ? start : end.</summary>
    public static TextSelection Range(int start, int end, bool backward = false) => backward ? new(end, start) : new(start, end);
}

/// <summary>
/// The selections of a multi-cursor editor: always sorted, never overlapping (overlapping or touching ones are merged), at
/// least one. One of them is the primary: the editor's own caret and selection, the last one added.
/// </summary>
public sealed class MultiSelection
{
    private MultiSelection(IReadOnlyList<TextSelection> items, int primary)
    {
        Items = items;
        PrimaryIndex = primary;
    }

    public IReadOnlyList<TextSelection> Items { get; }

    public int PrimaryIndex { get; }

    public TextSelection Primary => Items[PrimaryIndex];

    public int Count => Items.Count;

    /// <summary>True when one of the selections holds text (the status then says "selections", not "cursors").</summary>
    public bool HasText => Items.Any(s => !s.IsEmpty);

    /// <summary>What the editor shows while there are several: "3 cursors", or "3 selections" once one holds text.</summary>
    public string Summary => $"{Count} {(HasText ? "selections" : "cursors")}";

    public static MultiSelection Single(TextSelection selection) => new([selection], 0);

    /// <summary>Sorts and merges the selections; the primary is the merged selection that took <paramref name="primary"/>.</summary>
    public static MultiSelection Create(IReadOnlyList<TextSelection> items, int primary)
    {
        if (items.Count == 0) throw new ArgumentException("At least one selection.", nameof(items));
        primary = Math.Clamp(primary, 0, items.Count - 1);
        var order = Enumerable.Range(0, items.Count).OrderBy(i => items[i].Start).ThenBy(i => items[i].End).ToList();
        var merged = new List<TextSelection>(items.Count);
        var newPrimary = 0;
        // The parts of the selection being merged: its range, and the direction of the part that decides it.
        int start = -1, end = -1;
        bool backward = false, decided = false, hasPrimary = false;
        void Flush()
        {
            if (start < 0) return;
            if (hasPrimary) newPrimary = merged.Count;
            merged.Add(start == end ? TextSelection.At(start) : TextSelection.Range(start, end, backward));
        }
        foreach (var i in order)
        {
            var s = items[i];
            if (start >= 0 && s.Start <= end)
            {
                end = Math.Max(end, s.End);
                // The primary decides the direction; otherwise the first part that has a direction.
                if (!s.IsEmpty && (i == primary || !decided))
                {
                    backward = s.IsBackward;
                    decided = true;
                }
                hasPrimary |= i == primary;
                continue;
            }
            Flush();
            (start, end, backward, decided, hasPrimary) = (s.Start, s.End, s.IsBackward, !s.IsEmpty, i == primary);
        }
        Flush();
        return new MultiSelection(merged, newPrimary);
    }

    /// <summary>Adds a selection that becomes the primary (merged with what it overlaps).</summary>
    public MultiSelection Add(TextSelection selection) => Create([.. Items, selection], Items.Count);

    /// <summary>Alt+click: removes the selection under the offset (never the last one), or adds a caret there.</summary>
    public MultiSelection Toggle(int offset)
    {
        var hit = -1;
        for (var i = 0; i < Items.Count; i++)
            if (Items[i].IsEmpty ? Items[i].Caret == offset : Items[i].Start <= offset && offset <= Items[i].End) hit = i;
        if (hit < 0) return Add(TextSelection.At(offset));
        if (Items.Count == 1) return this;
        return Remove(hit);
    }

    /// <summary>Removes one selection; the primary becomes the one before it (the previous one when it was the primary).</summary>
    public MultiSelection Remove(int index)
    {
        if (Items.Count == 1) return this;
        var rest = Items.Where((_, i) => i != index).ToList();
        var primary = index == PrimaryIndex ? (index - 1 + rest.Count) % rest.Count : PrimaryIndex > index ? PrimaryIndex - 1 : PrimaryIndex;
        return new MultiSelection(rest, primary);
    }

    /// <summary>The same selections with another primary.</summary>
    public MultiSelection WithPrimary(int index) => new(Items, Math.Clamp(index, 0, Items.Count - 1));

    /// <summary>Every offset kept inside a text of <paramref name="length"/> characters.</summary>
    public MultiSelection Clamp(int length) => Create(
        Items.Select(s => new TextSelection(Math.Clamp(s.Anchor, 0, length), Math.Clamp(s.Caret, 0, length))).ToList(), PrimaryIndex);

    /// <summary>
    /// Ctrl+Alt+Up / Down: a caret on the line above the first selection (or below the last one), at the same visual column
    /// (tabs expanded to <paramref name="tabSize"/>) or the end of a shorter line. Null when there is no such line.
    /// </summary>
    public MultiSelection? AddLine(string text, bool above, int tabSize = 1)
    {
        var from = above ? Items[0] : Items[^1];
        var line = TextLines.LineStart(text, from.Caret);
        var column = TextLines.VisualColumn(text, from.Caret, tabSize);
        int target;
        if (above)
        {
            if (line == 0) return null;
            target = TextLines.LineStart(text, TextLines.PreviousLineEnd(text, line));
        }
        else
        {
            var end = TextLines.LineEnd(text, line);
            if (end >= text.Length) return null;
            target = TextLines.NextLineStart(text, end);
        }
        return Add(TextSelection.At(TextLines.OffsetAtColumn(text, target, column, tabSize)));
    }

    /// <summary>
    /// Shift+Alt+I: a caret at the end of every line the selections touch (a selection ending at the very start of a line does
    /// not take that line). The last one is the primary.
    /// </summary>
    public MultiSelection AtLineEnds(string text)
    {
        var carets = new List<TextSelection>();
        foreach (var s in Items)
        {
            var (start, end) = LineEdits.Block(text, s.Anchor, s.Caret);
            for (var line = start; ; line = TextLines.NextLineStart(text, TextLines.LineEnd(text, line)))
            {
                var lineEnd = TextLines.LineEnd(text, line);
                carets.Add(TextSelection.At(lineEnd));
                if (lineEnd >= end || lineEnd >= text.Length) break;
            }
        }
        return Create(carets, carets.Count - 1);
    }

    /// <summary>
    /// Ctrl+F3: every bare caret takes the word it touches; once the primary holds text, the next place that text appears
    /// (after it, wrapping around) is added as the new primary. Null when nothing changes (no word, no other occurrence).
    /// </summary>
    public MultiSelection? AddNextOccurrence(string text, Model.DbKind kind)
    {
        if (Primary.IsEmpty || Items.Any(s => s.IsEmpty))
        {
            var words = Items.Select(s => s.IsEmpty && LineEdits.WordAround(text, s.Caret) is var (ws, we) && we > ws ? new TextSelection(ws, we) : s).ToList();
            return words.SequenceEqual(Items) ? null : Create(words, PrimaryIndex);
        }
        var found = TextOccurrences.Find(text, Primary.Start, Primary.End, kind);
        if (found.Count == 0) return null;
        // The first occurrence after the primary, wrapping around, that is not selected yet.
        var after = found.Where(o => o.Start >= Primary.End).Concat(found.Where(o => o.Start < Primary.End));
        foreach (var (start, end) in after)
            if (!Items.Any(s => s.Start < end && start < s.End || s.Start == start && s.End == end))
                return Add(TextSelection.Range(start, end, Primary.IsBackward));
        return null;
    }

    /// <summary>Ctrl+Shift+L: every place the primary's text (or the word at the caret) appears, the primary kept.</summary>
    public MultiSelection? AllOccurrences(string text, Model.DbKind kind)
    {
        var primary = Primary;
        if (primary.IsEmpty)
        {
            var (ws, we) = LineEdits.WordAround(text, primary.Caret);
            if (we <= ws) return null;
            primary = new TextSelection(ws, we);
        }
        var found = TextOccurrences.Find(text, primary.Start, primary.End, kind);
        if (found.Count == 0) return Single(primary);
        var items = found.Select(o => TextSelection.Range(o.Start, o.End, primary.IsBackward)).ToList();
        var at = items.FindIndex(s => s.Start == primary.Start);
        if (at < 0)
        {
            items.Add(primary);
            at = items.Count - 1;
        }
        return Create(items, at);
    }
}

/// <summary>Line arithmetic on a raw text (CR, LF and CRLF line breaks).</summary>
public static class TextLines
{
    public static int LineStart(string text, int pos)
    {
        var i = Math.Clamp(pos, 0, text.Length);
        while (i > 0 && text[i - 1] != '\n' && text[i - 1] != '\r') i--;
        return i;
    }

    public static int LineEnd(string text, int pos)
    {
        var i = Math.Clamp(pos, 0, text.Length);
        while (i < text.Length && text[i] != '\n' && text[i] != '\r') i++;
        return i;
    }

    /// <summary>The start of the line after the line break at <paramref name="lineEnd"/> (the text length when there is none).</summary>
    public static int NextLineStart(string text, int lineEnd)
    {
        if (lineEnd >= text.Length) return text.Length;
        return text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n' ? lineEnd + 2 : lineEnd + 1;
    }

    /// <summary>The end of the line before the one that starts at <paramref name="lineStart"/> (its line break excluded).</summary>
    public static int PreviousLineEnd(string text, int lineStart)
    {
        if (lineStart <= 0) return 0;
        var i = lineStart - 1;
        if (text[i] == '\n' && i > 0 && text[i - 1] == '\r') i--;
        return i;
    }

    /// <summary>The column of an offset on its line as the editor shows it: a tab goes to the next multiple of <paramref name="tabSize"/>.</summary>
    public static int VisualColumn(string text, int offset, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        offset = Math.Clamp(offset, 0, text.Length);
        var column = 0;
        for (var i = LineStart(text, offset); i < offset; i++) column += text[i] == '	' ? tabSize - column % tabSize : 1;
        return column;
    }

    /// <summary>The offset on the line starting at <paramref name="lineStart"/> nearest to a visual column (inside a tab: the nearer edge), or its end.</summary>
    public static int OffsetAtColumn(string text, int lineStart, int column, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        var end = LineEnd(text, lineStart);
        var at = 0;
        for (var i = lineStart; i < end; i++)
        {
            var width = text[i] == '	' ? tabSize - at % tabSize : 1;
            if (at + width > column) return (column - at) * 2 >= width ? i + 1 : i;
            at += width;
        }
        return end;
    }

    /// <summary>The line break of the text: CRLF when it has one, LF otherwise.</summary>
    public static string NewLineOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
}
