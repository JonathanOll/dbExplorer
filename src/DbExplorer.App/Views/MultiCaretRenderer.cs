using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// Paints the secondary cursors of a multi-cursor editor: their selections with the editor's selection brush (in the
/// selection layer, under the text) and their carets like the editor's own (same brush and width, in its layer). The carets
/// blink with the editor's: they are drawn when its caret layer draws its caret (read from that layer; should a later
/// AvaloniaEdit rename its fields, a timer of the same pace restarted on every move takes over). The primary selection and
/// caret stay AvaloniaEdit's.
/// </summary>
public sealed class MultiCaretRenderer
{
    /// <summary>The pace of the fallback blink.</summary>
    public static readonly TimeSpan BlinkInterval = TimeSpan.FromMilliseconds(500);

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private readonly TextArea _area;
    private readonly DispatcherTimer _blink;
    // AvaloniaEdit's caret layer and whether it shows its caret now (its focus state and blink phase).
    private readonly Control? _caretLayer;
    private readonly FieldInfo? _layerVisible;
    private readonly FieldInfo? _layerBlink;
    private IReadOnlyList<TextSelection> _secondary = [];
    private bool _blinkOn = true;

    public MultiCaretRenderer(TextArea area)
    {
        _area = area;
        _area.TextView.BackgroundRenderers.Add(new SelectionPart(this));
        _area.TextView.BackgroundRenderers.Add(new CaretPart(this));
        _caretLayer = _area.TextView.Layers.FirstOrDefault(l => l.GetType().Name == "CaretLayer");
        _layerVisible = BoolField(_caretLayer, "_isVisible");
        _layerBlink = BoolField(_caretLayer, "_blink");
        // Scrolling happens during a layout pass: invalidating a layer right there breaks the arrangement of the text lines.
        _area.TextView.ScrollOffsetChanged += (_, _) =>
        {
            if (_secondary.Count > 0) Dispatcher.UIThread.Post(() => _area.TextView.InvalidateLayer(KnownLayer.Caret), DispatcherPriority.Background);
        };
        _blink = new DispatcherTimer { Interval = BlinkInterval };
        _blink.Tick += (_, _) =>
        {
            _blinkOn = !_blinkOn;
            _area.TextView.InvalidateLayer(KnownLayer.Caret);
        };
    }

    private static FieldInfo? BoolField(Control? layer, string name) =>
        layer?.GetType().GetField(name, Private) is { } field && field.FieldType == typeof(bool) ? field : null;

    /// <summary>The selections that are not the primary one (what this paints).</summary>
    public IReadOnlyList<TextSelection> Secondary => _secondary;

    /// <summary>Whether the secondary carets blink with the editor's own caret (read from its caret layer).</summary>
    public bool FollowsEditorBlink => _layerVisible is not null && _layerBlink is not null;

    /// <summary>Shows the secondary selections of <paramref name="selections"/> (none for null), the carets visible from now on.</summary>
    public void Set(MultiSelection? selections)
    {
        _secondary = selections is null ? [] : selections.Items.Where((_, i) => i != selections.PrimaryIndex).ToList();
        RestartBlink();
        _area.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>The fallback carets show again and blink from now: called whenever the editor's own caret moves (it restarts too).</summary>
    public void RestartBlink()
    {
        _blinkOn = true;
        _blink.Stop();
        if (_secondary.Count > 0 && !FollowsEditorBlink) _blink.Start();
        _area.TextView.InvalidateLayer(KnownLayer.Caret);
    }

    private bool CaretsShown() => FollowsEditorBlink
        ? _layerVisible!.GetValue(_caretLayer) is true && _layerBlink!.GetValue(_caretLayer) is true
        : _blinkOn && _area.IsKeyboardFocusWithin;

    // The point of an offset in the layer, with the top and bottom of its line; null when its line is not on screen.
    private static (double X, double Top, double Bottom)? Locate(TextView view, TextDocument document, int offset)
    {
        if (offset < 0 || offset > document.TextLength) return null;
        var line = document.GetLineByOffset(offset);
        if (view.GetVisualLine(line.LineNumber) is not { } visual) return null;
        var column = visual.GetVisualColumn(offset - visual.FirstDocumentLine.Offset);
        var top = visual.GetVisualPosition(column, VisualYPosition.LineTop);
        var bottom = visual.GetVisualPosition(column, VisualYPosition.LineBottom);
        return (top.X - view.ScrollOffset.X, top.Y - view.ScrollOffset.Y, bottom.Y - view.ScrollOffset.Y);
    }

    private sealed class SelectionPart(MultiCaretRenderer owner) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            var area = owner._area;
            if (owner._secondary.Count == 0 || textView.Document is not { } document || !textView.VisualLinesValid) return;
            var builder = new BackgroundGeometryBuilder
            {
                AlignToWholePixels = true,
                BorderThickness = area.SelectionBorder?.Thickness ?? 0,
                CornerRadius = area.SelectionCornerRadius,
            };
            var any = false;
            foreach (var s in owner._secondary)
            {
                if (s.IsEmpty || s.End > document.TextLength) continue;
                builder.AddSegment(textView, new TextSegment { StartOffset = s.Start, EndOffset = s.End });
                builder.CloseFigure();
                any = true;
            }
            if (any && builder.CreateGeometry() is { } geometry) drawingContext.DrawGeometry(area.SelectionBrush, area.SelectionBorder, geometry);
        }
    }

    private sealed class CaretPart(MultiCaretRenderer owner) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Caret;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            var area = owner._area;
            if (owner._secondary.Count == 0 || !owner.CaretsShown()) return;
            if (textView.Document is not { } document || !textView.VisualLinesValid) return;
            var brush = area.Caret.CaretBrush ?? textView.GetValue(TextElement.ForegroundProperty);
            if (brush is null) return;
            // The editor's caret: 0.5 px wide, snapped to whole device pixels, so one pixel on screen.
            var pixel = 1 / (Avalonia.Controls.TopLevel.GetTopLevel(textView)?.RenderScaling ?? 1);
            foreach (var s in owner._secondary)
            {
                if (Locate(textView, document, s.Caret) is not var (x, top, bottom)) continue;
                var left = Math.Round(x / pixel) * pixel;
                drawingContext.FillRectangle(brush, new Rect(left, Math.Round(top / pixel) * pixel, pixel, Math.Round((bottom - top) / pixel) * pixel));
            }
        }
    }
}
