namespace DbExplorer.Core.Documents;

/// <summary>
/// Page navigation over cursors. A key-based engine only moves forward, so going back means replaying the cursor
/// that started the previous page: the stack keeps every start cursor of the pages seen since <see cref="Reset"/>.
/// </summary>
public sealed class DocumentCursorStack
{
    // starts[i] is the cursor that began page i + 1; page 1 has none.
    private readonly List<DocumentCursor?> _starts = [null];
    private int _index;

    /// <summary>1-based.</summary>
    public int PageNumber => _index + 1;

    /// <summary>The cursor that started the current page; null on page 1.</summary>
    public DocumentCursor? Current => _starts[_index];

    /// <summary>Where the page after the current one starts; null at the end or before a page was recorded.</summary>
    public DocumentCursor? Next => _index + 1 < _starts.Count ? _starts[_index + 1] : null;

    public bool CanGoBack => _index > 0;

    public bool CanGoNext => Next != null;

    public void Reset()
    {
        _starts.Clear();
        _starts.Add(null);
        _index = 0;
    }

    /// <summary>
    /// Stores the next cursor of the page that just loaded. A page loaded again (reload, back) can end elsewhere
    /// than the first time, so whatever was known beyond it is dropped.
    /// </summary>
    public void Record(DocumentCursor? next)
    {
        _starts.RemoveRange(_index + 1, _starts.Count - _index - 1);
        if (next != null) _starts.Add(next);
    }

    /// <summary>Moves to the next page and returns the cursor to read it with.</summary>
    public DocumentCursor? Advance()
    {
        if (!CanGoNext) throw new InvalidOperationException("There is no next page.");
        _index++;
        return Current;
    }

    /// <summary>Moves to the previous page and returns the cursor to read it with (null for page 1, where it stays).</summary>
    public DocumentCursor? Back()
    {
        if (!CanGoBack) return null;
        _index--;
        return Current;
    }
}
