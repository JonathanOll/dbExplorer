namespace DbExplorer.Core.Scripting;

/// <summary>Where a caret key sends every caret of a multi-cursor editor.</summary>
public enum CaretMove
{
    Left,
    Right,
    Up,
    Down,
    WordLeft,
    WordRight,

    /// <summary>The first non-blank character of the line, then (again) the start of the line.</summary>
    Home,
    End,
}

/// <summary>The caret keys applied to every selection: each caret moves, Shift (extend) keeps each anchor.</summary>
public static class MultiCaretMoves
{
    public static MultiSelection Move(string text, MultiSelection selections, CaretMove move, bool extend)
    {
        var moved = selections.Items.Select(s =>
        {
            if (!extend && !s.IsEmpty)
            {
                // Like the editor: a plain arrow leaves the selection at its edge (Up / Down then move one line from there).
                if (move == CaretMove.Left) return TextSelection.At(s.Start);
                if (move == CaretMove.Right) return TextSelection.At(s.End);
                if (move == CaretMove.Up) return TextSelection.At(Target(text, s.Start, move));
                if (move == CaretMove.Down) return TextSelection.At(Target(text, s.End, move));
            }
            var to = Target(text, s.Caret, move);
            return extend ? new TextSelection(s.Anchor, to) : TextSelection.At(to);
        }).ToList();
        return MultiSelection.Create(moved, selections.PrimaryIndex);
    }

    /// <summary>Where one caret goes. Up / Down keep the column (in characters), or go to the end of a shorter line.</summary>
    public static int Target(string text, int caret, CaretMove move)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var line = TextLines.LineStart(text, caret);
        switch (move)
        {
            case CaretMove.Left:
                if (caret == 0) return 0;
                return caret >= 2 && text[caret - 1] == '\n' && text[caret - 2] == '\r' ? caret - 2 : caret - 1;
            case CaretMove.Right:
                if (caret >= text.Length) return text.Length;
                return text[caret] is '\r' or '\n' ? TextLines.NextLineStart(text, caret) : caret + 1;
            case CaretMove.Up:
            {
                if (line == 0) return 0;
                var previous = TextLines.LineStart(text, TextLines.PreviousLineEnd(text, line));
                return Math.Min(previous + caret - line, TextLines.LineEnd(text, previous));
            }
            case CaretMove.Down:
            {
                var end = TextLines.LineEnd(text, line);
                if (end >= text.Length) return text.Length;
                var next = TextLines.NextLineStart(text, end);
                return Math.Min(next + caret - line, TextLines.LineEnd(text, next));
            }
            case CaretMove.WordLeft: return WordBoundaries.Left(text, caret);
            case CaretMove.WordRight: return WordBoundaries.Right(text, caret);
            case CaretMove.Home:
            {
                var first = line;
                var end = TextLines.LineEnd(text, line);
                while (first < end && text[first] is ' ' or '\t') first++;
                return caret == first ? line : first;
            }
            case CaretMove.End: return TextLines.LineEnd(text, caret);
            default: return caret;
        }
    }
}
