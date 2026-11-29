using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// The underline of the name Ctrl+click would go to while Ctrl is held over it (go to definition in the script editor).
/// One range at a time; the view sets and clears it as the pointer and the Ctrl key move.
/// </summary>
public sealed class LinkUnderlineRenderer : IBackgroundRenderer
{
    private TextView? _view;

    public IBrush? Brush { get; set; }

    /// <summary>The underlined range, or null.</summary>
    public (int Start, int Length)? Range { get; private set; }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Set(TextView view, int start, int length)
    {
        if (Range == (start, length) && ReferenceEquals(_view, view)) return;
        _view = view;
        Range = (start, length);
        view.InvalidateLayer(Layer);
    }

    public void Clear()
    {
        if (Range is null) return;
        Range = null;
        _view?.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Range is not { } range || Brush is not { } brush || !textView.VisualLinesValid) return;
        if (textView.Document is not { } document || range.Start + range.Length > document.TextLength) return;
        var pen = new Pen(brush, 1);
        var segment = new TextSegment { StartOffset = range.Start, Length = range.Length };
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
        {
            var y = Math.Round(rect.Bottom) - 0.5;
            drawingContext.DrawLine(pen, new Point(rect.Left, y), new Point(rect.Right, y));
        }
    }
}
