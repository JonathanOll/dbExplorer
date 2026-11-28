using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The statement marks of the editor, drawn in a narrow gutter after the line numbers and behind the text:
/// <list type="bullet">
/// <item>the statement Ctrl+Enter would run (the caret cue): a thin accent bracket in the gutter with a run glyph on its first
/// line, and a very faint band behind its lines;</item>
/// <item>the statements of the last run: a bar each (green when it worked, red when it failed), with its outcome as a tooltip;
/// a click brings its result tab to the front. The statement of the selected result gets an accent rule next to its bar, and the
/// bars of the others step back.</item>
/// </list>
/// The ranges come from the view-model (which keeps them in step with the edits). Register the renderer on the text view and
/// add <see cref="Margin"/> to the text area's left margins.
/// </summary>
public sealed class StatementMarkRenderer : IBackgroundRenderer
{
    private IReadOnlyList<RunMark> _marks = [];
    private RunMark? _selected;
    private (int Start, int End)? _cue;
    private readonly MarkMargin _margin;

    public StatementMarkRenderer() => Margin = _margin = new MarkMargin(this);

    /// <summary>The gutter strip that shows the bars; the view adds it to the left margins of the text area.</summary>
    public AbstractMargin Margin { get; }

    public IBrush? OkBrush { get; set; }

    public IBrush? ErrorBrush { get; set; }

    /// <summary>The caret cue's bracket and glyph, and the rule of the selected result.</summary>
    public IBrush? AccentBrush { get; set; }

    /// <summary>Behind the hovered run glyph.</summary>
    public IBrush? HoverBrush { get; set; }

    /// <summary>The faint band behind the caret statement (drawn at a low opacity).</summary>
    public IBrush? CueBandBrush { get; set; }

    /// <summary>The run glyph was clicked: run the statement of the caret cue.</summary>
    public event Action? RunRequested;

    /// <summary>A run mark was clicked.</summary>
    public event Action<RunMark>? MarkClicked;

    public KnownLayer Layer => KnownLayer.Background;

    public bool HasMarks => _marks.Count > 0 || _cue is not null;

    /// <summary>The run marks drawn now.</summary>
    public IReadOnlyList<RunMark> Marks => _marks;

    /// <summary>The caret cue drawn now, or null.</summary>
    public (int Start, int End)? Cue => _cue;

    public void Set(IReadOnlyList<RunMark> marks, RunMark? selected, (int Start, int End)? cue)
    {
        _marks = marks;
        _selected = selected;
        _cue = cue;
        _margin.Refresh();
    }

    public void Clear() => Set([], null, null);

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is not { } document || !textView.VisualLinesValid) return;
        if (_cue is { } cue && CueBandBrush is { } band && Band(textView, document, cue.Start, cue.End) is { } c)
            using (drawingContext.PushOpacity(0.45))
                drawingContext.DrawRectangle(band, null, new Rect(0, c.Top, textView.Bounds.Width, c.Height));
    }

    // The vertical extent of the visible lines of a statement (relative to the top of the text view), or null when none is on screen.
    private static Rect? Band(TextView textView, TextDocument document, int start, int end)
    {
        start = Math.Clamp(start, 0, document.TextLength);
        end = Math.Clamp(end, start, document.TextLength);
        if (end <= start) return null;
        var first = document.GetLineByOffset(start).LineNumber;
        var last = document.GetLineByOffset(Math.Max(start, end - 1)).LineNumber;
        double top = double.MaxValue, bottom = double.MinValue;
        // Only the lines on screen: a statement of thousands of lines costs no more than the visible ones.
        foreach (var line in textView.VisualLines)
        {
            if (line.LastDocumentLine.LineNumber < first || line.FirstDocumentLine.LineNumber > last) continue;
            top = Math.Min(top, line.VisualTop - textView.VerticalOffset);
            bottom = Math.Max(bottom, line.VisualTop + line.Height - textView.VerticalOffset);
        }
        return bottom > top ? new Rect(0, top, 0, bottom - top) : null;
    }

    // The first line of a statement, when it is on screen (where the run glyph goes).
    private static Rect? FirstLine(TextView textView, TextDocument document, int start)
    {
        if (start < 0 || start > document.TextLength) return null;
        if (textView.GetVisualLine(document.GetLineByOffset(start).LineNumber) is not { } line) return null;
        return new Rect(0, line.VisualTop - textView.VerticalOffset, 0, line.Height);
    }

    private sealed class MarkMargin : AbstractMargin
    {
        // Left to right: the rule of the selected result, the run bars, the caret cue (glyph and bracket), some air before the text.
        private const double GutterWidth = 24;
        private const double RuleLeft = 1;
        private const double RuleWidth = 2;
        private const double BarLeft = 5;
        private const double BarWidth = 3;
        private const double CueLeft = 10;
        private const double CueRight = 19;
        private const double BracketX = 13.5;
        private const double GlyphSize = 9;

        private readonly StatementMarkRenderer _owner;
        private bool _glyphHovered;
        private object? _hit;   // the glyph (this) or the run mark under the pointer

        public MarkMargin(StatementMarkRenderer owner)
        {
            _owner = owner;
            ClipToBounds = true;
        }

        protected override Size MeasureOverride(Size availableSize) => new(GutterWidth, 0);

        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }

        private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

        public void Refresh()
        {
            AutomationProperties.SetName(this, _owner._cue is null ? "Statement marks" : ScriptTabViewModel.RunCueTip);
            if (_hit is RunMark mark && !_owner._marks.Contains(mark)) SetHit(null);
            if (_hit == this && _owner._cue is null) SetHit(null);
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            // Hit-testable over its whole height, so the pointer events reach it between the marks.
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            if (TextView is not { } textView || textView.Document is not { } document || !textView.VisualLinesValid) return;

            foreach (var mark in _owner._marks)
            {
                if (Band(textView, document, mark.Start, mark.End) is not { } r) continue;
                var brush = mark.IsError ? _owner.ErrorBrush : _owner.OkBrush;
                if (brush is null) continue;
                // The marks of other results step back a little: the selected one (and the hovered one) read first.
                var strong = Equals(mark, _owner._selected) || Equals(mark, _hit);
                var bar = new Rect(BarLeft, r.Top + 1, BarWidth, Math.Max(2, r.Height - 2));
                using (context.PushOpacity(strong || _owner._selected is null ? 1 : 0.55))
                    context.DrawRectangle(brush, null, bar, 1.5, 1.5);
                if (Equals(mark, _owner._selected) && _owner.AccentBrush is { } rule)
                    context.DrawRectangle(rule, null, new Rect(RuleLeft, bar.Top, RuleWidth, bar.Height), 1, 1);
            }

            if (_owner._cue is not { } cue || _owner.AccentBrush is not { } accent) return;
            var glyphLine = FirstLine(textView, document, cue.Start);
            if (Band(textView, document, cue.Start, cue.End) is { } band)
            {
                // The bracket: from under the glyph down to the last line, with a short foot pointing at the text.
                var top = glyphLine is { } g ? g.Bottom : band.Top + 2;
                var bottom = band.Bottom - 3;
                if (bottom > top + 1)
                {
                    var pen = new Pen(accent, 1.5, lineCap: PenLineCap.Round);
                    using (context.PushOpacity(0.6))
                    {
                        context.DrawLine(pen, new Point(BracketX, top + 1), new Point(BracketX, bottom));
                        context.DrawLine(pen, new Point(BracketX, bottom), new Point(CueRight, bottom));
                    }
                }
            }
            if (glyphLine is { } line)
            {
                var center = new Point((CueLeft + CueRight) / 2 + 0.5, line.Top + line.Height / 2);
                if (_glyphHovered && _owner.HoverBrush is { } hover)
                    context.DrawEllipse(hover, null, center, GlyphSize * 0.8, GlyphSize * 0.8);
                var h = GlyphSize / 2;
                var triangle = new PolylineGeometry(
                    [new Point(center.X - h * 0.7, center.Y - h), new Point(center.X + h * 0.9, center.Y), new Point(center.X - h * 0.7, center.Y + h)], true);
                using (context.PushOpacity(_glyphHovered ? 1 : 0.8))
                    context.DrawGeometry(accent, null, triangle);
            }
        }

        // What is under the pointer: the run glyph (this margin), a run mark, or nothing.
        private object? HitTest(Point p)
        {
            if (TextView is not { } textView || textView.Document is not { } document || !textView.VisualLinesValid) return null;
            if (p.X >= CueLeft - 1 && _owner._cue is { } cue && FirstLine(textView, document, cue.Start) is { } line
                && p.Y >= line.Top && p.Y < line.Bottom)
                return this;
            if (p.X < CueLeft + 1)
                foreach (var mark in _owner._marks)
                    if (Band(textView, document, mark.Start, mark.End) is { } r && p.Y >= r.Top && p.Y < r.Bottom)
                        return mark;
            return null;
        }

        private void SetHit(object? hit)
        {
            if (Equals(hit, _hit)) return;
            _hit = hit;
            _glyphHovered = hit == this;
            Cursor = hit is null ? null : new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(this, hit switch
            {
                RunMark mark => mark.ToolTip,
                not null => ScriptTabViewModel.RunCueTip,
                _ => null,
            });
            ToolTip.SetIsOpen(this, hit is not null);
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            SetHit(HitTest(e.GetPosition(this)));
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            SetHit(null);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            switch (HitTest(e.GetPosition(this)))
            {
                case RunMark mark:
                    _owner.MarkClicked?.Invoke(mark);
                    e.Handled = true;
                    break;
                case not null:
                    _owner.RunRequested?.Invoke();
                    e.Handled = true;
                    break;
            }
        }
    }
}
