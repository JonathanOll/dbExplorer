using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// A wavy underline under the token a failed statement points at. The range is anchored in the document, so editing other
/// lines moves it with the text; an edit that touches the token itself removes it (the error is about text that is gone).
/// Register the renderer on the text view; the view sets the range after a run and asks <see cref="HitTest"/> for the tooltip.
/// </summary>
public sealed class ErrorSquiggleRenderer : IBackgroundRenderer
{
    private const double Period = 4;
    private const double Amplitude = 1.5;

    private TextSegmentCollection<TextSegment>? _segments;
    private TextSegment? _segment;
    private TextDocument? _document;
    private TextView? _view;

    public IBrush? Brush { get; set; }

    /// <summary>The error message the underline stands for (its tooltip); null when nothing is marked.</summary>
    public string? Message { get; private set; }

    public bool HasError => _segment is not null;

    /// <summary>Where the underline starts in the document now (it moves with the edits), or null.</summary>
    public int? Offset => _segment?.StartOffset;

    public KnownLayer Layer => KnownLayer.Selection;

    /// <summary>Marks <paramref name="length"/> characters from <paramref name="start"/> of the text view's document.</summary>
    public void Set(TextView view, int start, int length, string message)
    {
        Clear();
        if (view.Document is not { } document) return;
        start = Math.Clamp(start, 0, document.TextLength);
        length = Math.Clamp(length, 0, document.TextLength - start);
        if (length == 0) return;
        _view = view;
        _document = document;
        _segments = new TextSegmentCollection<TextSegment>(document);
        _segment = new TextSegment { StartOffset = start, Length = length };
        _segments.Add(_segment);
        document.Changing += OnChanging;
        Message = message;
        view.InvalidateLayer(Layer);
    }

    public void Clear()
    {
        if (_document is not null) _document.Changing -= OnChanging;
        if (_segments is not null && _document is not null) _segments.Disconnect(_document);
        _segments = null;
        _segment = null;
        _document = null;
        Message = null;
        _view?.InvalidateLayer(Layer);
        _view = null;
    }

    // Typing in the token, or right against it, edits what the error was about.
    private void OnChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (_segment is not { } s) return;
        if (e.Offset <= s.EndOffset && e.Offset + e.RemovalLength >= s.StartOffset) Clear();
    }

    /// <summary>True when <paramref name="point"/> (relative to the text view) is over the underlined text.</summary>
    public bool HitTest(TextView view, Point point)
    {
        if (_segment is not { } s || !view.VisualLinesValid) return false;
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, s))
            if (rect.Inflate(new Thickness(0, 0, 0, 2)).Contains(point)) return true;
        return false;
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_segment is not { } s || Brush is not { } brush || !textView.VisualLinesValid) return;
        var pen = new Pen(brush, 1);
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, s))
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                var y = rect.Bottom - Amplitude;
                g.BeginFigure(new Point(rect.Left, y), false);
                var up = true;
                for (var x = rect.Left + Period / 2; x <= rect.Right + Period / 2; x += Period / 2, up = !up)
                    g.LineTo(new Point(Math.Min(x, rect.Right), up ? y - Amplitude : y + Amplitude));
                g.EndFigure(false);
            }
            drawingContext.DrawGeometry(null, pen, geometry);
        }
    }
}
