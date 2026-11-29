using System.Text;
using System.Text.RegularExpressions;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>One replacement in the text before the edit: <see cref="Length"/> characters at <see cref="Start"/> become <see cref="Text"/>.</summary>
public readonly record struct TextReplacement(int Start, int Length, string Text);

/// <summary>
/// The result of an edit made at every selection: the new text, the changes that lead to it (sorted, in the coordinates of
/// the old text, so the editor applies them from the last to the first as one undo step), the new selections and the
/// offsets in the new text of the closers auto-pairing added.
/// </summary>
public sealed record MultiEditResult(string Text, IReadOnlyList<TextReplacement> Changes, MultiSelection Selections, IReadOnlyList<int> Closers);

/// <summary>What typing needs to pair brackets and quotes: the engine, the setting, and which closers the editor added itself.</summary>
public sealed record PairingContext(DbKind Kind, bool AutoClose, Func<int, bool> IsAddedCloser);

/// <summary>
/// The edits of a multi-cursor editor as pure functions of (text, selections): each one is applied at every selection at
/// once, the later selections shifted by what the earlier ones changed, and selections that meet afterwards merged.
/// </summary>
public static class MultiEdits
{
    // What one selection turns into: [Start, End) of the old text becomes Text; the selection then goes to Anchor / Caret,
    // counted from Start in the new text (beyond Text they land in the unchanged text after End). Closer: same, -1 if none.
    private readonly record struct Piece(int Start, int End, string Text, int Anchor, int Caret, int Closer = -1)
    {
        public static Piece Replace(TextSelection s, string text) => new(s.Start, s.End, text, text.Length, text.Length);
    }

    /// <summary>Typed text replaces every selection. A single opener surrounds selected text or gets its closer; typing a closer the editor added steps over it.</summary>
    public static MultiEditResult Type(string text, MultiSelection selections, string typed, PairingContext? pairing = null) =>
        Apply(text, selections, s =>
        {
            if (pairing is null || typed.Length != 1) return Piece.Replace(s, typed);
            var c = typed[0];
            if (!s.IsEmpty)
            {
                // A backtick only quotes names in MySQL: elsewhere it replaces the selection like any character.
                if (AutoPairs.CloserOf(c) is not { } around || (c == '`' && pairing.Kind != DbKind.MySql)) return Piece.Replace(s, typed);
                var inner = text[s.Start..s.End];
                var (a, k) = s.IsBackward ? (1 + inner.Length, 1) : (1, 1 + inner.Length);
                return new Piece(s.Start, s.End, c + inner + around, a, k);
            }
            if (!pairing.AutoClose) return Piece.Replace(s, typed);
            var at = s.Caret;
            if (at < text.Length && text[at] == c && pairing.IsAddedCloser(at)) return new Piece(at, at, "", 1, 1);
            if (AutoPairs.CloserOf(c) is { } closer && AutoPairs.ShouldClose(text, at, c, pairing.Kind))
                return new Piece(at, at, $"{c}{closer}", 1, 1, 1);
            return Piece.Replace(s, typed);
        });

    /// <summary>Backspace: deletes the selected text, or the character before each caret (a CRLF as one; an empty pair the editor added as a whole).</summary>
    public static MultiEditResult Backspace(string text, MultiSelection selections, PairingContext? pairing = null) =>
        Apply(text, selections, s =>
        {
            if (!s.IsEmpty) return Piece.Replace(s, "");
            var at = s.Caret;
            if (at == 0) return new Piece(at, at, "", 0, 0);
            if (pairing is { AutoClose: true } && at < text.Length && AutoPairs.CloserOf(text[at - 1]) == text[at] && pairing.IsAddedCloser(at))
                return new Piece(at - 1, at + 1, "", 0, 0);
            var from = at >= 2 && text[at - 1] == '\n' && text[at - 2] == '\r' ? at - 2 : at - 1;
            return new Piece(from, at, "", 0, 0);
        });

    /// <summary>Delete: deletes the selected text, or the character after each caret (a CRLF as one).</summary>
    public static MultiEditResult Delete(string text, MultiSelection selections) =>
        Apply(text, selections, s =>
        {
            if (!s.IsEmpty) return Piece.Replace(s, "");
            var at = s.Caret;
            if (at >= text.Length) return new Piece(at, at, "", 0, 0);
            var end = text[at] is '\r' or '\n' ? TextLines.NextLineStart(text, at) : at + 1;
            return new Piece(at, end, "", 0, 0);
        });

    /// <summary>Ctrl+Backspace / Ctrl+Delete: deletes the selected text, or up to the word boundary before / after each caret.</summary>
    public static MultiEditResult DeleteWord(string text, MultiSelection selections, bool left) =>
        Apply(text, selections, s =>
        {
            if (!s.IsEmpty) return Piece.Replace(s, "");
            var to = left ? WordBoundaries.Left(text, s.Caret) : WordBoundaries.Right(text, s.Caret);
            return new Piece(Math.Min(to, s.Caret), Math.Max(to, s.Caret), "", 0, 0);
        });

    /// <summary>Enter: a line break at each selection, the new line indented like the one it was split from.</summary>
    public static MultiEditResult NewLine(string text, MultiSelection selections)
    {
        var nl = TextLines.NewLineOf(text);
        return Apply(text, selections, s =>
        {
            var line = TextLines.LineStart(text, s.Start);
            var indent = line;
            while (indent < s.Start && text[indent] is ' ' or '\t') indent++;
            return Piece.Replace(s, nl + text[line..indent]);
        });
    }

    /// <summary>
    /// Tab / Shift+Tab. With only bare carets, Tab inserts <paramref name="unit"/> at each; otherwise every line the
    /// selections touch is indented by it, or (outdent) loses one tab or up to <paramref name="size"/> leading spaces.
    /// </summary>
    public static MultiEditResult Indent(string text, MultiSelection selections, string unit, int size, bool outdent)
    {
        if (!outdent && !selections.HasText) return Type(text, selections, unit);
        var lines = selections.Items.SelectMany(s => LinesOf(text, s)).Distinct().Order().ToList();
        var changes = new List<TextReplacement>();
        foreach (var line in lines)
        {
            if (!outdent)
            {
                if (TextLines.LineEnd(text, line) > line || !selections.HasText) changes.Add(new TextReplacement(line, 0, unit));
                continue;
            }
            var n = 0;
            if (line < text.Length && text[line] == '\t') n = 1;
            else while (n < size && line + n < text.Length && text[line + n] == ' ') n++;
            if (n > 0) changes.Add(new TextReplacement(line, n, ""));
        }
        return ApplyChanges(text, selections, changes);
    }

    /// <summary>
    /// Ctrl+V: the clipboard text at every selection; when it has as many lines as there are selections, one line each (a
    /// copy of several selections pastes back one per cursor). Line breaks follow the text's.
    /// </summary>
    public static MultiEditResult Paste(string text, MultiSelection selections, string clipboard)
    {
        var nl = TextLines.NewLineOf(text);
        var lines = Regex.Split(clipboard, "\r\n|\r|\n");
        if (lines.Length == selections.Count + 1 && lines[^1].Length == 0) lines = lines[..^1];   // the line break after the last line
        if (selections.Count > 1 && lines.Length == selections.Count)
        {
            var i = 0;
            return Apply(text, selections, s => Piece.Replace(s, lines[i++]));
        }
        var whole = string.Join(nl, Regex.Split(clipboard, "\r\n|\r|\n"));
        return Apply(text, selections, s => Piece.Replace(s, whole));
    }

    /// <summary>Ctrl+C: the selected texts one per line; with only bare carets, the lines they are on, each with its line break.</summary>
    public static string Copy(string text, MultiSelection selections)
    {
        var nl = TextLines.NewLineOf(text);
        if (selections.HasText) return string.Join(nl, selections.Items.Where(s => !s.IsEmpty).Select(s => text[s.Start..s.End]));
        var lines = selections.Items.Select(s => TextLines.LineStart(text, s.Caret)).Distinct();
        return string.Concat(lines.Select(l => text[l..TextLines.LineEnd(text, l)] + nl));
    }

    /// <summary>Ctrl+X: <see cref="Copy"/>, then the selected texts are deleted (with only bare carets: their whole lines).</summary>
    public static (MultiEditResult Result, string Copied) Cut(string text, MultiSelection selections)
    {
        var copied = Copy(text, selections);
        if (selections.HasText) return (Apply(text, selections, s => Piece.Replace(s, "")), copied);
        var changes = selections.Items.Select(s => TextLines.LineStart(text, s.Caret)).Distinct().Order()
            .Select(l => new TextReplacement(l, TextLines.NextLineStart(text, TextLines.LineEnd(text, l)) - l, "")).ToList();
        return (ApplyChanges(text, selections, changes), copied);
    }

    /// <summary>
    /// Completion at several cursors: the identifier typed before every caret when they are all bare carets with the same one
    /// ("" when nothing is typed yet); null otherwise (the list would not fit every cursor).
    /// </summary>
    public static string? SharedPrefix(string text, MultiSelection selections)
    {
        string? prefix = null;
        foreach (var s in selections.Items)
        {
            if (!s.IsEmpty) return null;
            var start = s.Caret;
            while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '$')) start--;
            var word = text[start..s.Caret];
            if (prefix is null) prefix = word;
            else if (!string.Equals(prefix, word, StringComparison.Ordinal)) return null;
        }
        return prefix;
    }

    /// <summary>
    /// A completion accepted at the primary caret, applied at every caret: the primary replaced <paramref name="replaced"/>
    /// starting <paramref name="before"/> characters before its caret; each caret replaces the same text at the same place
    /// when it is there (else inserts at the caret) and ends <paramref name="caretInInserted"/> characters into the new text.
    /// </summary>
    public static MultiEditResult Complete(string text, MultiSelection selections, int before, string replaced, string inserted, int caretInInserted) =>
        Apply(text, selections, s =>
        {
            var start = s.Caret - before;
            if (start >= 0 && start + replaced.Length <= text.Length && string.CompareOrdinal(text, start, replaced, 0, replaced.Length) == 0)
                return new Piece(start, start + replaced.Length, inserted, caretInInserted, caretInInserted);
            return new Piece(s.Caret, s.Caret, inserted, caretInInserted, caretInInserted);
        });

    // The line starts of the lines a selection touches (not the line it only reaches at its very start).
    internal static IEnumerable<int> LinesOf(string text, TextSelection s)
    {
        var (start, end) = LineEdits.Block(text, s.Anchor, s.Caret);
        for (var line = start; ; line = TextLines.NextLineStart(text, TextLines.LineEnd(text, line)))
        {
            yield return line;
            if (TextLines.LineEnd(text, line) >= end || TextLines.LineEnd(text, line) >= text.Length) yield break;
        }
    }

    private static MultiEditResult Apply(string text, MultiSelection selections, Func<TextSelection, Piece> edit)
    {
        var sb = new StringBuilder(text.Length + 16);
        var changes = new List<TextReplacement>();
        var moved = new List<TextSelection>(selections.Count);
        var closers = new List<int>();
        int previous = 0, delta = 0;
        foreach (var s in selections.Items)
        {
            var p = edit(s);
            // Two carets can reach into the same text (Ctrl+Backspace in one word): the later one starts where the earlier stopped.
            var start = Math.Max(p.Start, previous);
            var end = Math.Max(p.End, start);
            sb.Append(text, previous, start - previous);
            var at = start + delta;
            sb.Append(p.Text);
            moved.Add(new TextSelection(at + p.Anchor, at + p.Caret));
            if (p.Closer >= 0) closers.Add(at + p.Closer);
            if (end > start || p.Text.Length > 0) changes.Add(new TextReplacement(start, end - start, p.Text));
            delta += p.Text.Length - (end - start);
            previous = end;
        }
        sb.Append(text, previous, text.Length - previous);
        var result = sb.ToString();
        return new MultiEditResult(result, changes, MultiSelection.Create(moved, selections.PrimaryIndex).Clamp(result.Length), closers);
    }

    // Edits that are not one per selection (whole lines): the selections follow the text through the changes.
    internal static MultiEditResult ApplyChanges(string text, MultiSelection selections, IReadOnlyList<TextReplacement> changes)
    {
        var sb = new StringBuilder(text.Length + 16);
        var previous = 0;
        foreach (var c in changes)
        {
            sb.Append(text, previous, c.Start - previous).Append(c.Text);
            previous = c.Start + c.Length;
        }
        sb.Append(text, previous, text.Length - previous);
        var moved = selections.Items.Select(s => s.IsEmpty
            ? TextSelection.At(Map(s.Caret, changes, after: true))
            : s.IsBackward
                ? new TextSelection(Map(s.Anchor, changes, after: true), Map(s.Caret, changes, after: false))
                : new TextSelection(Map(s.Anchor, changes, after: false), Map(s.Caret, changes, after: true))).ToList();
        var result = sb.ToString();
        return new MultiEditResult(result, changes, MultiSelection.Create(moved, selections.PrimaryIndex).Clamp(result.Length), []);
    }

    /// <summary>
    /// Where an offset of the old text lands after the changes. Text inserted right at it goes before it when
    /// <paramref name="after"/> (the offset follows the insert), after it otherwise; inside a replaced range it goes to the start.
    /// </summary>
    public static int Map(int offset, IReadOnlyList<TextReplacement> changes, bool after)
    {
        var delta = 0;
        foreach (var c in changes)
        {
            if (offset < c.Start || (offset == c.Start && c.Length == 0 && !after)) break;
            if (offset >= c.Start + c.Length)
            {
                delta += c.Text.Length - c.Length;
                continue;
            }
            return c.Start + delta;   // inside the replaced range
        }
        return offset + delta;
    }
}

/// <summary>The word boundaries of Ctrl+Left / Right and Ctrl+Backspace / Delete: a run of word characters or of punctuation, after the spaces.</summary>
public static class WordBoundaries
{
    public static int Left(string text, int pos)
    {
        var i = Math.Clamp(pos, 0, text.Length);
        if (i == 0) return 0;
        if (text[i - 1] == '\n') return i >= 2 && text[i - 2] == '\r' ? i - 2 : i - 1;
        if (text[i - 1] == '\r') return i - 1;
        while (i > 0 && text[i - 1] is ' ' or '\t') i--;
        if (i == 0 || text[i - 1] is '\n' or '\r') return i;
        var word = IsWord(text[i - 1]);
        while (i > 0 && !char.IsWhiteSpace(text[i - 1]) && IsWord(text[i - 1]) == word) i--;
        return i;
    }

    public static int Right(string text, int pos)
    {
        var i = Math.Clamp(pos, 0, text.Length);
        if (i == text.Length) return i;
        if (text[i] is '\n' or '\r') return TextLines.NextLineStart(text, i);
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        if (i == text.Length || text[i] is '\n' or '\r') return i;
        var word = IsWord(text[i]);
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && IsWord(text[i]) == word) i++;
        return i;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';
}
