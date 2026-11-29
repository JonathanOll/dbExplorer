namespace DbExplorer.Core.Scripting;

/// <summary>
/// The cursors around each multi-cursor edit, so undo and redo bring them back. The editor's undo stack is not readable, so
/// an undo or a redo is matched on the text it went from and to: an edit made with one cursor in between matches nothing
/// (the editor places its own caret) and the edits around it still find their cursors.
/// </summary>
public sealed class MultiCursorHistory(int capacity = 100)
{
    // The length and the hash of a text: enough to tell the states of one document apart without keeping copies of it.
    private readonly record struct Fingerprint(int Length, int Hash)
    {
        public static Fingerprint Of(string text) => new(text.Length, string.GetHashCode(text, StringComparison.Ordinal));
    }

    private sealed record Entry(Fingerprint Before, MultiSelection BeforeCursors, Fingerprint After, MultiSelection AfterCursors);

    private readonly List<Entry> _undo = [];
    private readonly List<Entry> _redo = [];

    public int UndoCount => _undo.Count;

    public int RedoCount => _redo.Count;

    /// <summary>A multi-cursor edit turned <paramref name="before"/> into <paramref name="after"/>; what could be redone is gone.</summary>
    public void Record(string before, MultiSelection beforeCursors, string after, MultiSelection afterCursors)
    {
        _redo.Clear();
        _undo.Add(new Entry(Fingerprint.Of(before), beforeCursors, Fingerprint.Of(after), afterCursors));
        if (_undo.Count > capacity) _undo.RemoveAt(0);
    }

    /// <summary>Typing continued the last edit (one undo step): it now ends at <paramref name="after"/>.</summary>
    public void Extend(string after, MultiSelection afterCursors)
    {
        if (_undo.Count == 0) return;
        _undo[^1] = _undo[^1] with { After = Fingerprint.Of(after), AfterCursors = afterCursors };
    }

    /// <summary>An edit that is not an undo or a redo: nothing can be redone any more.</summary>
    public void Edited() => _redo.Clear();

    /// <summary>An undo turned <paramref name="from"/> into <paramref name="to"/>: the cursors from before that edit, or null when it was not a multi-cursor edit.</summary>
    public MultiSelection? Undone(string from, string to) => Step(_undo, _redo, Fingerprint.Of(from), Fingerprint.Of(to), undo: true);

    /// <summary>A redo turned <paramref name="from"/> into <paramref name="to"/>: the cursors after that edit, or null when it was not a multi-cursor edit.</summary>
    public MultiSelection? Redone(string from, string to) => Step(_redo, _undo, Fingerprint.Of(from), Fingerprint.Of(to), undo: false);

    private static MultiSelection? Step(List<Entry> source, List<Entry> target, Fingerprint from, Fingerprint to, bool undo)
    {
        for (var i = source.Count - 1; i >= 0; i--)
        {
            var e = source[i];
            if (undo ? (e.After, e.Before) != (from, to) : (e.Before, e.After) != (from, to)) continue;
            // The entries above it were stepped over by the editor's own undo or redo: they no longer match its stack.
            source.RemoveRange(i, source.Count - i);
            target.Add(e);
            return undo ? e.BeforeCursors : e.AfterCursors;
        }
        return null;
    }
}
