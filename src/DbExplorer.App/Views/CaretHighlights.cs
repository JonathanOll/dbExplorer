using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// What the editor highlights around the caret: the bracket pair it touches (at once) and the other occurrences of the
/// identifier under it (after a short pause, so typing and moving through the text stay smooth). Both come from
/// <see cref="SqlTextMap"/>, so brackets and words inside strings and comments are never taken. The map is rebuilt only
/// after the text changed.
/// </summary>
public sealed class CaretHighlights
{
    /// <summary>More occurrences than this and none is highlighted: the word is everywhere, marking it is noise.</summary>
    public const int MaxOccurrences = 200;

    private readonly TextArea _area;
    private readonly Func<DbKind?> _kind;
    private readonly DispatcherTimer _pause;
    private SqlTextMap? _map;
    private DbKind? _mapKind;

    public CaretHighlights(TextArea area, Func<DbKind?> kind)
    {
        _area = area;
        _kind = kind;
        _area.TextView.BackgroundRenderers.Add(Occurrences);
        _area.TextView.BackgroundRenderers.Add(Brackets);
        _area.Document.Changed += OnTextChanged;
        _area.DocumentChanged += (_, _) =>
        {
            _map = null;
            if (_area.Document is { } document) document.Changed += OnTextChanged;
        };
        _area.Caret.PositionChanged += (_, _) => Refresh();
        _area.SelectionChanged += (_, _) => Refresh();
        _pause = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _pause.Tick += (_, _) =>
        {
            _pause.Stop();
            ShowOccurrences();
        };
    }

    // The offsets of the marks no longer fit the text: they wait for the next pause instead of drifting.
    private void OnTextChanged(object? sender, EventArgs e)
    {
        _map = null;
        if (Occurrences.Set([])) OccurrencesChanged?.Invoke();
    }

    public SpanHighlighter Brackets { get; } = new();

    /// <summary>The occurrences changed (the overview ruler shows them too).</summary>
    public event Action? OccurrencesChanged;

    public SpanHighlighter Occurrences { get; } = new();

    /// <summary>The theme's brushes: a quiet fill for occurrences, a fill and a hairline box for the brackets.</summary>
    public void ApplyTheme(IBrush? occurrence, IBrush? bracket, IBrush? bracketBorder)
    {
        Occurrences.Fill = occurrence;
        Brackets.Fill = bracket;
        Brackets.Border = bracketBorder is null ? null : new Pen(bracketBorder, 1);
        _area.TextView.InvalidateLayer(KnownLayer.Background);
    }

    /// <summary>Recomputes at once what the caret touches (brackets now, occurrences after the pause).</summary>
    public void Refresh()
    {
        var changed = Brackets.Set(Map() is { } map && _area.Selection.IsEmpty && map.MatchingBracket(_area.Caret.Offset) is var (open, close)
            ? [(open, open + 1), (close, close + 1)]
            : []);
        // The old occurrences go at once when the caret leaves the word; the new ones wait for the pause.
        if (Occurrences.Spans.Count > 0 && !Occurrences.Spans.Any(s => s.Start <= _area.Caret.Offset && _area.Caret.Offset <= s.End))
        {
            changed |= Occurrences.Set([]);
            OccurrencesChanged?.Invoke();
        }
        if (changed) _area.TextView.InvalidateLayer(KnownLayer.Background);
        _pause.Stop();
        _pause.Start();
    }

    private void ShowOccurrences()
    {
        var spans = Map() is { } map && _area.Selection.IsEmpty ? map.Occurrences(_area.Caret.Offset, MaxOccurrences) : [];
        if (!Occurrences.Set(spans)) return;
        _area.TextView.InvalidateLayer(KnownLayer.Background);
        OccurrencesChanged?.Invoke();
    }

    private SqlTextMap? Map()
    {
        if (_area.Document is not { } document) return null;
        var kind = _kind() ?? DbKind.SqlServer;
        if (_map is null || _mapKind != kind)
        {
            _map = SqlTextMap.Build(document.Text, kind);
            _mapKind = kind;
        }
        return _map;
    }

    /// <summary>Drops the highlights (another view-model attached, the editor lost its text).</summary>
    public void Clear()
    {
        _pause.Stop();
        _map = null;
        var occurrences = Occurrences.Set([]);
        if (Brackets.Set([]) | occurrences) _area.TextView.InvalidateLayer(KnownLayer.Background);
        if (occurrences) OccurrencesChanged?.Invoke();
    }
}
