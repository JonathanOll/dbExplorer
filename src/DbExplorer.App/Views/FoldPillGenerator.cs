using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;

namespace DbExplorer.App.Views;

/// <summary>
/// Draws a folded range as a small rounded pill ("… 12 lines") instead of AvaloniaEdit's boxed "...". Registered before
/// AvaloniaEdit's own folding generator, which stays installed because it is what connects the folding manager to the view.
/// A click on the pill unfolds it.
/// </summary>
public sealed class FoldPillGenerator : VisualLineElementGenerator
{
    private readonly FoldingManager _manager;

    public FoldPillGenerator(FoldingManager manager) => _manager = manager;

    public IBrush? TextBrush { get; set; }

    public IBrush? PillBrush { get; set; }

    /// <summary>A pill was clicked and its range unfolded.</summary>
    public event Action? Unfolded;

    public override int GetFirstInterestedOffset(int startOffset) => _manager.GetNextFoldedFoldingStart(startOffset);

    public override VisualLineElement? ConstructElement(int offset)
    {
        FoldingSection? section = null;
        var foldedUntil = -1;
        foreach (var fold in _manager.GetFoldingsAt(offset))
            if (fold.IsFolded && fold.EndOffset > foldedUntil)
            {
                foldedUntil = fold.EndOffset;
                section = fold;
            }
        if (section is null || foldedUntil <= offset) return null;
        // A folded range that starts inside this one and ends after it is hidden by the same pill.
        bool extended;
        do
        {
            extended = false;
            foreach (var fold in _manager.GetFoldingsContaining(foldedUntil))
                if (fold.IsFolded && fold.EndOffset > foldedUntil)
                {
                    foldedUntil = fold.EndOffset;
                    extended = true;
                }
        } while (extended);

        var properties = new VisualLineElementTextRunProperties(CurrentContext.GlobalTextRunProperties);
        if (TextBrush is { } brush) properties.SetForegroundBrush(brush);
        var formatter = TextFormatter.Current;
        var title = string.IsNullOrEmpty(section.Title) ? "…" : section.Title;
        var text = FormattedTextElement.PrepareText(formatter, title, properties);
        return new PillElement(this, section, text, foldedUntil - offset);
    }

    private sealed class PillElement(FoldPillGenerator owner, FoldingSection section, TextLine text, int documentLength)
        : FormattedTextElement(text, documentLength)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
            new PillRun(this, TextRunProperties, owner.PillBrush);

        protected override void OnQueryCursor(PointerEventArgs e)
        {
            if (e.Source is InputElement element) element.Cursor = new Cursor(StandardCursorType.Hand);
            e.Handled = true;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
            section.IsFolded = false;
            owner.Unfolded?.Invoke();
            e.Handled = true;
        }
    }

    private sealed class PillRun(FormattedTextElement element, TextRunProperties properties, IBrush? pill)
        : FormattedTextRun(element, properties)
    {
        private const double PadX = 5;

        // Some air on both sides of the text, and between the pill and the code around it.
        public override Size Size => base.Size + new Size(2 * PadX + 4, 0);

        public override void Draw(DrawingContext drawingContext, Point origin)
        {
            var text = base.Size;
            if (pill is not null)
            {
                var rect = new Rect(origin.X + 2, origin.Y + 1, text.Width + 2 * PadX, Math.Max(1, text.Height - 2));
                drawingContext.DrawRectangle(pill, null, rect, rect.Height / 2, rect.Height / 2);
            }
            base.Draw(drawingContext, origin + new Point(PadX + 2, 0));
        }
    }
}
