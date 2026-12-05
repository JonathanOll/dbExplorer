using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// Colours the SQL editor with <see cref="SqlHighlighter"/> for the tab's engine. Only the lines the editor shows are coloured;
/// each one needs the lexer state at its start, so the state at the end of every line is cached (kept aligned with the lines
/// as a line tracker) and recomputed lazily from the first edited line on, up to the line being shown.
/// </summary>
internal sealed class SqlColorizer : DocumentColorizingTransformer, ILineTracker
{
    // _ends[n] is the state at the end of line n; _ends[0] the state before line 1. Entries from _firstInvalid on are stale:
    // still the old ones, compared with the new ones to know whether the lines after an edit must be repainted.
    private readonly List<SqlLineState> _ends = [SqlLineState.Start];
    private readonly List<SqlSyntaxSpan> _spans = [];
    private readonly Dictionary<SqlSyntax, IBrush> _brushes = [];
    private TextDocument? _document;
    private TextView? _view;
    private int _firstInvalid = 1;
    private bool _redrawPosted;
    private ILineHighlighter _highlighter = SqlHighlighter.For(DbKind.SqlServer);
    private DbKind _kind = DbKind.SqlServer;

    /// <summary>Lines lexed so far (tests check that an edit does not re-lex the whole script).</summary>
    internal int LinesLexed { get; private set; }

    /// <summary>Keywords drawn in this weight (normal when null).</summary>
    public FontWeight? KeywordWeight { get; set; }

    public DbKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value && _highlighter is SqlHighlighter) return;
            _kind = value;
            Highlighter = SqlHighlighter.For(value);
        }
    }

    /// <summary>Colours with another language (PartiQL); setting <see cref="Kind"/> selects an SQL dialect again.</summary>
    public ILineHighlighter Highlighter
    {
        get => _highlighter;
        set
        {
            if (ReferenceEquals(_highlighter, value)) return;
            _highlighter = value;
            _firstInvalid = 1;
            _view?.Redraw();
        }
    }

    /// <summary>The theme's colours; a kind without a brush keeps the editor's text colour.</summary>
    public void SetBrushes(IEnumerable<KeyValuePair<SqlSyntax, IBrush?>> brushes)
    {
        _brushes.Clear();
        foreach (var (kind, brush) in brushes)
            if (brush is not null) _brushes[kind] = brush;
        _view?.Redraw();
    }

    /// <summary>Follows a document: the cache is rebuilt for it.</summary>
    public void Attach(TextDocument? document, TextView? view = null)
    {
        _view = view ?? _view;
        if (ReferenceEquals(_document, document)) return;
        _document?.LineTrackers.Remove(this);
        _document = document;
        _document?.LineTrackers.Add(this);
        Reset();
    }

    protected override void ColorizeLine(DocumentLine line)
    {
        if (!ReferenceEquals(CurrentContext.Document, _document)) Attach(CurrentContext.Document, CurrentContext.TextView);
        _view ??= CurrentContext.TextView;
        var start = StateAt(line.LineNumber);
        _spans.Clear();
        var end = Lex(line, start, _spans);
        Store(line.LineNumber, end);

        foreach (var span in _spans)
        {
            if (!_brushes.TryGetValue(span.Kind, out var brush)) continue;
            var bold = span.Kind == SqlSyntax.Keyword ? KeywordWeight : null;
            ChangeLinePart(line.Offset + span.Start, line.Offset + span.Start + span.Length, element =>
            {
                element.TextRunProperties.SetForegroundBrush(brush);
                if (bold is { } weight)
                {
                    var face = element.TextRunProperties.Typeface;
                    element.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, face.Style, weight, face.Stretch));
                }
            });
        }
    }

    /// <summary>The lexer state at the start of line <paramref name="lineNumber"/> (1-based).</summary>
    internal SqlLineState StateAt(int lineNumber)
    {
        if (_document is null) return SqlLineState.Start;
        while (_firstInvalid < lineNumber)
        {
            var n = _firstInvalid;
            Store(n, Lex(_document.GetLineByNumber(n), _ends[n - 1], null));
        }
        return _ends[lineNumber - 1];
    }

    private SqlLineState Lex(DocumentLine line, SqlLineState start, List<SqlSyntaxSpan>? spans)
    {
        LinesLexed++;
        var document = _document!;
        // A PostgreSQL body may say its language only after its closing tag ("$$ LANGUAGE plpython3u"): look there.
        SqlBodyLanguage? after = _highlighter is SqlHighlighter { Kind: DbKind.Postgres }
            ? (bodyStart, tag) => LanguageAfter(document, line.Offset + bodyStart, tag)
            : null;
        return _highlighter.Highlight(document.GetText(line.Offset, line.Length), start, spans, after);
    }

    /// <summary>The word after "LANGUAGE" right after the closing <paramref name="tag"/>, or null.</summary>
    internal static string? LanguageAfter(TextDocument document, int from, string tag)
    {
        var close = document.IndexOf(tag, from, document.TextLength - from, StringComparison.Ordinal);
        if (close < 0) return null;
        var i = close + tag.Length;
        string? Word()
        {
            while (i < document.TextLength && char.IsWhiteSpace(document.GetCharAt(i))) i++;
            if (i < document.TextLength && document.GetCharAt(i) == '\'') i++;   // LANGUAGE 'plpgsql'
            var start = i;
            while (i < document.TextLength && (char.IsLetterOrDigit(document.GetCharAt(i)) || document.GetCharAt(i) == '_')) i++;
            return i > start ? document.GetText(start, i - start) : null;
        }
        return string.Equals(Word(), "language", StringComparison.OrdinalIgnoreCase) ? Word() : null;
    }

    // The end state of line n is known again; when it differs from the stale one, the lines after it change colour.
    private void Store(int n, SqlLineState end)
    {
        if (n < _firstInvalid) return;
        if (n >= _ends.Count) return;
        var changed = _ends[n] != end;
        _ends[n] = end;
        if (n == _firstInvalid) _firstInvalid = n + 1;
        if (changed && n < _ends.Count - 1) PostRedraw();
    }

    // Not now: this runs while the editor builds its visual lines.
    private void PostRedraw()
    {
        if (_redrawPosted || _view is null) return;
        _redrawPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _redrawPosted = false;
            _view?.Redraw();
        }, DispatcherPriority.Normal);
    }

    private void Reset()
    {
        _ends.Clear();
        _ends.Add(SqlLineState.Start);
        for (var n = _document?.LineCount ?? 0; n > 0; n--) _ends.Add(SqlLineState.Start);
        _firstInvalid = 1;
    }

    private void Invalidate(int lineNumber) => _firstInvalid = Math.Max(1, Math.Min(_firstInvalid, lineNumber));

    void ILineTracker.BeforeRemoveLine(DocumentLine line)
    {
        _ends.RemoveAt(line.LineNumber);
        Invalidate(line.LineNumber);
    }

    void ILineTracker.SetLineLength(DocumentLine line, int newTotalLength) => Invalidate(line.LineNumber);

    void ILineTracker.LineInserted(DocumentLine insertionPos, DocumentLine newLine)
    {
        _ends.Insert(newLine.LineNumber, SqlLineState.Start);
        Invalidate(insertionPos.LineNumber);
    }

    void ILineTracker.RebuildDocument() => Reset();

    void ILineTracker.ChangeComplete(DocumentChangeEventArgs e) { }
}
