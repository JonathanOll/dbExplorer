using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// Paints a rounded box behind each of a few text ranges of the editor (the matching brackets, the occurrences of the word
/// at the caret). Under the selection, so a selected range still reads as selected. The brushes come from theme tokens.
/// </summary>
public sealed class SpanHighlighter : IBackgroundRenderer
{
    private IReadOnlyList<(int Start, int End)> _spans = [];

    public IBrush? Fill { get; set; }

    public IPen? Border { get; set; }

    public KnownLayer Layer => KnownLayer.Background;

    public IReadOnlyList<(int Start, int End)> Spans => _spans;

    /// <summary>Replaces the ranges; true when they changed (the caller then redraws the layer).</summary>
    public bool Set(IReadOnlyList<(int Start, int End)> spans)
    {
        if (spans.SequenceEqual(_spans)) return false;
        _spans = spans;
        return true;
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_spans.Count == 0 || (Fill is null && Border is null) || textView.Document is not { } document || !textView.VisualLinesValid) return;
        foreach (var (start, end) in _spans)
        {
            if (start < 0 || end > document.TextLength || end <= start) continue;
            var builder = new BackgroundGeometryBuilder { CornerRadius = 2, AlignToWholePixels = true };
            builder.AddSegment(textView, new TextSegment { StartOffset = start, EndOffset = end });
            if (builder.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(Fill, Border, geometry);
        }
    }
}
