namespace DbExplorer.Core.Scripting;

/// <summary>One change of a text: <see cref="RemovedLength"/> characters at <see cref="Offset"/> replaced by <see cref="InsertedLength"/> others.</summary>
public readonly record struct TextChange(int Offset, int RemovedLength, int InsertedLength)
{
    private const int MaxGap = 256;

    /// <summary>
    /// The smallest single change that turns <paramref name="before"/> into <paramref name="after"/> (common prefix and suffix
    /// kept), or null when they are equal. Several edits at once (a replace-all) come out as one change covering them all.
    /// </summary>
    public static TextChange? Between(string before, string after)
    {
        if (ReferenceEquals(before, after) || before == after) return null;
        var prefix = before.AsSpan().CommonPrefixLength(after);
        var room = Math.Min(before.Length, after.Length) - prefix;
        var suffix = Math.Min(CommonSuffixLength(before.AsSpan(prefix), after.AsSpan(prefix)), room);
        return new TextChange(prefix, before.Length - prefix - suffix, after.Length - prefix - suffix);
    }

    private static int CommonSuffixLength(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var n = 0;
        var max = Math.Min(a.Length, b.Length);
        while (n < max && a[a.Length - 1 - n] == b[b.Length - 1 - n]) n++;
        return n;
    }

    /// <summary>
    /// Where the range [start, end) is once this change is made, or null when the change edits the range's own text. An edit
    /// before the range moves it, one after it leaves it. Code typed just after the range, with nothing but spaces and at most
    /// one line break between, continues the statement (<c>SELECT 1</c> becoming <c>SELECT 1 + 1</c>) and drops it too; a
    /// <c>;</c>, white space alone or a blank line in between do not. <paramref name="after"/> is the changed text; without it
    /// only the edits inside the range count.
    /// </summary>
    public (int Start, int End)? Map(int start, int end, string? after = null)
    {
        var removedEnd = Offset + RemovedLength;
        if (removedEnd <= start)
        {
            var delta = InsertedLength - RemovedLength;
            return (start + delta, end + delta);
        }
        if (Offset < end) return null;
        return after is not null && ContinuesStatement(after, end) ? null : (start, end);
    }

    // Whether the inserted text is code that follows the statement ending at `end`: only blanks (one line break at most) in between.
    private bool ContinuesStatement(string after, int end)
    {
        if (InsertedLength == 0 || Offset - end > MaxGap || Offset + InsertedLength > after.Length) return false;
        var breaks = 0;
        for (var i = end; i < Offset + InsertedLength; i++)
        {
            var c = after[i];
            if (c == '\n' && ++breaks > 1) return false;
            if (char.IsWhiteSpace(c)) continue;
            return i >= Offset && c != ';';   // the first code: typed now, and not the end of the statement
        }
        return false;
    }
}

/// <summary>
/// Ranges of a text that follow its edits, like anchors (<see cref="TextChange.Map"/>): an edit of a range's own text drops it,
/// since it no longer says where something is. The statements a run marked in the editor keep their place this way while the
/// rest of the script is edited.
/// </summary>
public sealed class TextRangeTracker<TKey> where TKey : notnull
{
    private readonly Dictionary<TKey, (int Start, int End)> _ranges = new();

    public int Count => _ranges.Count;

    /// <summary>Tracks <paramref name="key"/> at [start, end); an empty range is not tracked.</summary>
    public void Set(TKey key, int start, int end)
    {
        if (end > start) _ranges[key] = (start, end);
        else _ranges.Remove(key);
    }

    public void Clear() => _ranges.Clear();

    /// <summary>The current range of <paramref name="key"/>; false once it was edited (or never tracked).</summary>
    public bool TryGet(TKey key, out (int Start, int End) range) => _ranges.TryGetValue(key, out range);

    /// <summary>Moves every range through <paramref name="change"/> (made to give <paramref name="after"/>), dropping those it edits.</summary>
    public void Apply(TextChange change, string? after = null)
    {
        if (_ranges.Count == 0) return;
        List<(TKey Key, (int Start, int End)? Range)>? updates = null;
        foreach (var (key, (start, end)) in _ranges)
        {
            var mapped = change.Map(start, end, after);
            if (mapped != (start, end)) (updates ??= []).Add((key, mapped));
        }
        if (updates is null) return;
        foreach (var (key, range) in updates)
        {
            if (range is { } r) _ranges[key] = r;
            else _ranges.Remove(key);
        }
    }
}
