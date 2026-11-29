using System.Text;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// The line commands of <see cref="LineEdits"/> (move, duplicate, delete, line and block comments) applied at every selection
/// of a multi-cursor editor as one edit. The lines of selections that share a line are taken once; for a move or a delete,
/// lines that follow each other are one block too (they move together). Null: the command changes nothing.
/// </summary>
public static class MultiLineEdits
{
    // The whole lines [Start, End) of some of the selections (line break excluded), and which selections they are.
    private sealed record Block(int Start, int End, List<int> Members);

    private static List<Block> Blocks(string text, MultiSelection selections, bool adjacent)
    {
        var blocks = new List<Block>();
        for (var i = 0; i < selections.Count; i++)
        {
            var s = selections.Items[i];
            var (start, end) = LineEdits.Block(text, s.Anchor, s.Caret);
            if (blocks.Count > 0 && (start <= blocks[^1].End || adjacent && start == TextLines.NextLineStart(text, blocks[^1].End)))
            {
                blocks[^1] = blocks[^1] with { End = Math.Max(blocks[^1].End, end) };
                blocks[^1].Members.Add(i);
            }
            else blocks.Add(new Block(start, end, [i]));
        }
        return blocks;
    }

    /// <summary>Alt+Up / Down: the lines of every selection swap with the line above or below; the selections move with them. Null when one block is already at the top / bottom.</summary>
    public static MultiEditResult? Move(string text, MultiSelection selections, bool up)
    {
        var blocks = Blocks(text, selections, adjacent: true);
        if (up ? blocks[0].Start == 0 : blocks[^1].End >= text.Length) return null;
        var changes = new List<TextReplacement>(blocks.Count);
        var moved = new TextSelection[selections.Count];
        foreach (var b in blocks)
        {
            var block = text[b.Start..b.End];
            int shift;
            if (up)
            {
                var prevStart = TextLines.LineStart(text, TextLines.PreviousLineEnd(text, b.Start));
                var prevEnd = TextLines.LineEnd(text, prevStart);
                var between = text[prevEnd..b.Start];
                var prev = text[prevStart..prevEnd];
                changes.Add(new TextReplacement(prevStart, b.End - prevStart, block + between + prev));
                shift = -(prev.Length + between.Length);
            }
            else
            {
                var nextStart = TextLines.NextLineStart(text, b.End);
                var nextEnd = TextLines.LineEnd(text, nextStart);
                var between = text[b.End..nextStart];
                var next = text[nextStart..nextEnd];
                changes.Add(new TextReplacement(b.Start, nextEnd - b.Start, next + between + block));
                shift = next.Length + between.Length;
            }
            foreach (var m in b.Members) moved[m] = Shifted(selections.Items[m], shift);   // a move keeps the length: no delta
        }
        return Result(text, changes, moved, selections.PrimaryIndex);
    }

    /// <summary>Shift+Alt+Down / Up: the lines of every selection copied below (the selections follow the copies) or above.</summary>
    public static MultiEditResult Duplicate(string text, MultiSelection selections, bool down)
    {
        var nl = TextLines.NewLineOf(text);
        var changes = new List<TextReplacement>();
        var moved = new TextSelection[selections.Count];
        var delta = 0;
        foreach (var b in Blocks(text, selections, adjacent: false))
        {
            var block = text[b.Start..b.End];
            changes.Add(down ? new TextReplacement(b.End, 0, nl + block) : new TextReplacement(b.Start, 0, block + nl));
            var shift = delta + (down ? nl.Length + block.Length : 0);
            foreach (var m in b.Members) moved[m] = Shifted(selections.Items[m], shift);
            delta += nl.Length + block.Length;
        }
        return Result(text, changes, moved, selections.PrimaryIndex);
    }

    /// <summary>Ctrl+D: the lines of every selection go with their line break; each block's cursors become one caret at the start of the line after it.</summary>
    public static MultiEditResult? Delete(string text, MultiSelection selections)
    {
        if (text.Length == 0) return null;
        var changes = new List<TextReplacement>();
        var targets = new List<(List<int> Members, int Old)>();
        foreach (var b in Blocks(text, selections, adjacent: true))
        {
            if (b.End < text.Length)
            {
                changes.Add(new TextReplacement(b.Start, TextLines.NextLineStart(text, b.End) - b.Start, ""));
                targets.Add((b.Members, b.Start));
            }
            else if (b.Start == 0)
            {
                changes.Add(new TextReplacement(0, b.End, ""));
                targets.Add((b.Members, 0));
            }
            else
            {
                // The last line: its line break is the one before it, and the caret lands on the line that is now last.
                var from = TextLines.PreviousLineEnd(text, b.Start);
                changes.Add(new TextReplacement(from, b.End - from, ""));
                targets.Add((b.Members, TextLines.LineStart(text, from)));
            }
        }
        var moved = new TextSelection[selections.Count];
        foreach (var (members, old) in targets)
        {
            var at = MultiEdits.Map(old, changes, after: false);
            foreach (var m in members) moved[m] = TextSelection.At(at);
        }
        return Result(text, changes, moved, selections.PrimaryIndex);
    }

    /// <summary>
    /// Ctrl+/ (comment: null), Ctrl+K Ctrl+C (true), Ctrl+K Ctrl+U (false): <c>-- </c> in front of every non-blank line the
    /// selections touch, or taken off. Null decides from the lines: off when they all have it, on otherwise.
    /// </summary>
    public static MultiEditResult? ToggleLineComment(string text, MultiSelection selections, bool? comment = null)
    {
        var lines = selections.Items.SelectMany(s => MultiEdits.LinesOf(text, s)).Distinct().Order()
            .Select(l => (Start: l, Text: text[l..TextLines.LineEnd(text, l)]))
            .Where(l => l.Text.Trim().Length > 0).ToList();
        if (lines.Count == 0) return null;
        static bool IsCommented(string line) => line.TrimStart().StartsWith("--", StringComparison.Ordinal);
        var uncomment = comment is { } wanted ? !wanted : lines.All(l => IsCommented(l.Text));
        if (uncomment) lines.RemoveAll(l => !IsCommented(l.Text));
        if (lines.Count == 0) return null;
        var changes = lines.Select(l =>
        {
            var indent = l.Text.Length - l.Text.TrimStart().Length;
            return uncomment
                ? new TextReplacement(l.Start + indent, l.Text.Length > indent + 2 && l.Text[indent + 2] == ' ' ? 3 : 2, "")
                : new TextReplacement(l.Start + indent, 0, "-- ");
        }).ToList();
        return MultiEdits.ApplyChanges(text, selections, changes);
    }

    /// <summary>Shift+Alt+A at every selection (<see cref="LineEdits.ToggleBlockComment"/>); bare carets on the same line comment it once.</summary>
    public static MultiEditResult ToggleBlockComment(string text, MultiSelection selections)
    {
        var changes = new List<TextReplacement>();
        var moved = new TextSelection[selections.Count];
        int delta = 0, previousEnd = -1;
        for (var i = 0; i < selections.Count; i++)
        {
            var s = selections.Items[i];
            if (LineEdits.ToggleBlockComment(text, s.Anchor, s.Caret) is not { } e)
            {
                moved[i] = Shifted(s, delta);
                continue;
            }
            if (e.Start < previousEnd || (e.Start == previousEnd && e.Length == 0 && changes.Count > 0 && changes[^1].Start == e.Start))
            {
                moved[i] = moved[i - 1];   // the same line as the cursor before: commented once, the two cursors become one
                continue;
            }
            changes.Add(new TextReplacement(e.Start, e.Length, e.Text));
            moved[i] = new TextSelection(e.Anchor + delta, e.Caret + delta);
            delta += e.Text.Length - e.Length;
            previousEnd = e.Start + e.Length;
        }
        return Result(text, changes, moved, selections.PrimaryIndex);
    }

    private static TextSelection Shifted(TextSelection s, int by) => new(s.Anchor + by, s.Caret + by);

    private static MultiEditResult Result(string text, List<TextReplacement> changes, TextSelection[] moved, int primary)
    {
        var sb = new StringBuilder(text.Length + 16);
        var previous = 0;
        foreach (var c in changes)
        {
            sb.Append(text, previous, c.Start - previous).Append(c.Text);
            previous = c.Start + c.Length;
        }
        sb.Append(text, previous, text.Length - previous);
        var result = sb.ToString();
        return new MultiEditResult(result, changes, MultiSelection.Create(moved, primary).Clamp(result.Length), []);
    }
}
