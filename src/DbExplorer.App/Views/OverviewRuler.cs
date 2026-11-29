using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// The thin strip beside the editor's vertical scrollbar that shows where things are in the whole script, in three lanes: the
/// run results (green / red), the caret statement (accent), then occurrences, find matches and cursors; the error position
/// goes across all three. A click scrolls the editor there. The marks are document lines; the positions are
/// computed at render time from the text view (<see cref="OverviewRulerLayout"/>), so folding and zoom move them.
/// </summary>
public sealed class OverviewRuler : Control
{
    private const double RunLane = 1;
    private const double RunWidth = 3;
    private const double CaretLane = 4.5;
    private const double CaretWidth = 2;
    private const double DimLane = 7;
    private const double DimWidth = 2.5;

    private IReadOnlyList<RulerMark> _marks = [];
    private TextView? _textView;

    public OverviewRuler()
    {
        Width = 10;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, "Overview ruler");
        ToolTip.SetTip(this, "Overview of the script: click to scroll there");
    }

    public IBrush? OkBrush { get; set; }

    public IBrush? ErrorBrush { get; set; }

    public IBrush? AccentBrush { get; set; }

    /// <summary>Occurrences, find matches and cursors.</summary>
    public IBrush? DimBrush { get; set; }

    /// <summary>The click asks to scroll so this visual top of the document shows.</summary>
    public event Action<double>? ScrollRequested;

    /// <summary>The marks now shown (for tests).</summary>
    public IReadOnlyList<RulerMark> Marks => _marks;

    /// <summary>The text view whose lines the marks are on.</summary>
    public TextView? TextView
    {
        get => _textView;
        set
        {
            if (_textView is not null) _textView.VisualLinesChanged -= OnVisualLinesChanged;
            _textView = value;
            if (_textView is not null) _textView.VisualLinesChanged += OnVisualLinesChanged;
            InvalidateVisual();
        }
    }

    // A fold, a zoom or an edit changes the line heights; a scroll only regenerates lines, which is cheap to follow.
    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public void SetMarks(IReadOnlyList<RulerMark> marks)
    {
        _marks = marks;
        InvalidateVisual();
    }

    /// <summary>The bars as drawn at the current size.</summary>
    public IReadOnlyList<RulerBar> Bars()
    {
        if (_textView is not { Document: { } document } view || _marks.Count == 0) return [];
        return OverviewRulerLayout.Layout(_marks, view.GetVisualTopByDocumentLine, document.LineCount, view.DocumentHeight,
            view.Bounds.Height, Bounds.Height);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));   // hit-testable between the marks
        foreach (var bar in Bars())
        {
            var (brush, left, width) = bar.Kind switch
            {
                RulerMarkKind.RunOk => (OkBrush, RunLane, RunWidth),
                RulerMarkKind.RunError => (ErrorBrush, RunLane, RunWidth),
                RulerMarkKind.CaretStatement => (AccentBrush, CaretLane, CaretWidth),
                RulerMarkKind.ErrorPosition => (ErrorBrush, RunLane, DimLane + DimWidth - RunLane),
                _ => (DimBrush, DimLane, DimWidth),
            };
            if (brush is null) continue;
            context.DrawRectangle(brush, null, new Rect(left, bar.Top, width, bar.Height), 1, 1);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_textView is not { } view || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        ScrollRequested?.Invoke(OverviewRulerLayout.DocumentTopAt(e.GetPosition(this).Y, view.DocumentHeight, view.Bounds.Height, Bounds.Height));
        e.Handled = true;
    }
}
