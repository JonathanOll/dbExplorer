using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// The fold gutter of the script editor: a small chevron on the first line of each fold range, pointing right when the range
/// is folded (always shown) and down when it is open (shown while the pointer is over the editor, so the gutter stays calm
/// while typing). A click folds or unfolds. Replaces AvaloniaEdit's boxed +/- margin; the folding itself stays AvaloniaEdit's.
/// </summary>
public sealed class FoldMargin : AbstractMargin
{
    // The chevron sits left of centre: the extra room keeps it clear of the first character.
    private const double MarginWidth = 16;
    private const double ChevronX = 7;
    private const double HoverSize = 12;
    private const double ChevronHalf = 3;

    private FoldingSection? _hovered;
    private bool _showOpen;

    public FoldMargin()
    {
        ClipToBounds = true;
        AutomationProperties.SetName(this, "Code folding");
    }

    public FoldingManager? Manager { get; set; }

    /// <summary>The chevrons of open ranges.</summary>
    public IBrush? OpenBrush { get; set; }

    /// <summary>The chevrons of folded ranges, and the hovered one.</summary>
    public IBrush? FoldedBrush { get; set; }

    /// <summary>Behind the hovered chevron.</summary>
    public IBrush? HoverBrush { get; set; }

    /// <summary>A fold was opened or closed from this margin.</summary>
    public event Action? Toggled;

    /// <summary>Whether the chevrons of open ranges show (the pointer is over the editor).</summary>
    public bool ShowOpen
    {
        get => _showOpen;
        set
        {
            if (_showOpen == value) return;
            _showOpen = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    /// <summary>The fold range whose chevron is on the first document line of <paramref name="line"/>: a folded one first.</summary>
    public FoldingSection? FoldOn(DocumentLine line)
    {
        if (Manager is null) return null;
        FoldingSection? open = null;
        for (var fold = Manager.GetNextFolding(line.Offset); fold is not null && fold.StartOffset <= line.EndOffset;
             fold = Manager.GetNextFolding(fold.StartOffset + 1))
        {
            if (fold.IsFolded) return fold;
            open ??= fold;
        }
        return open;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (TextView is not { VisualLinesValid: true } textView || Manager is null) return;
        foreach (var line in textView.VisualLines)
        {
            if (FoldOn(line.FirstDocumentLine) is not { } fold) continue;
            var hovered = ReferenceEquals(fold, _hovered);
            if (!fold.IsFolded && !_showOpen && !hovered) continue;
            var top = line.VisualTop - textView.VerticalOffset;
            var height = textView.DefaultLineHeight;
            var center = new Point(ChevronX, top + height / 2);
            if (hovered && HoverBrush is { } hover)
                context.DrawRectangle(hover, null, new Rect(center.X - HoverSize / 2, center.Y - HoverSize / 2, HoverSize, HoverSize), 3, 3);
            var brush = hovered || fold.IsFolded ? FoldedBrush : OpenBrush;
            if (brush is null) continue;
            var pen = new Pen(brush, 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var h = ChevronHalf;
            var points = fold.IsFolded
                ? new[] { new Point(center.X - h / 2, center.Y - h), new Point(center.X + h / 2, center.Y), new Point(center.X - h / 2, center.Y + h) }
                : new[] { new Point(center.X - h, center.Y - h / 2), new Point(center.X, center.Y + h / 2), new Point(center.X + h, center.Y - h / 2) };
            context.DrawGeometry(null, pen, new PolylineGeometry(points, false));
        }
    }

    private static string TipFor(FoldingSection fold) => TipFor(fold.IsFolded, Settings.KeyBindingService.Current);

    // Read on each hover, so a changed binding shows at once. Every gesture is named: "[" moves between layouts, the numpad one does not.
    internal static string TipFor(bool folded, Settings.KeyBindingService bindings)
    {
        var keys = bindings.Labels(folded ? "script.unfold" : "script.fold");
        var verb = folded ? "Unfold" : "Fold";
        return keys.Count == 0 ? verb : KeyLabels.Show($"{verb} ({string.Join(" or ", keys)})");
    }

    private FoldingSection? HitTest(Point p)
    {
        if (TextView is not { VisualLinesValid: true } textView) return null;
        var line = textView.GetVisualLineFromVisualTop(p.Y + textView.VerticalOffset);
        return line is null ? null : FoldOn(line.FirstDocumentLine);
    }

    private void SetHovered(FoldingSection? fold)
    {
        if (ReferenceEquals(fold, _hovered)) return;
        _hovered = fold;
        Cursor = fold is null ? null : new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, fold is null ? null : TipFor(fold));
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHovered(HitTest(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHovered(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || HitTest(e.GetPosition(this)) is not { } fold) return;
        fold.IsFolded = !fold.IsFolded;
        ToolTip.SetTip(this, TipFor(fold));
        InvalidateVisual();
        Toggled?.Invoke();
        e.Handled = true;
    }
}
