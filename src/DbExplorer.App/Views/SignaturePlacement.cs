using Avalonia;

namespace DbExplorer.App.Views;

/// <summary>
/// Where the signature card goes: above the caret's line when it fits inside the editor's visible text area, else below that
/// line (never over the toolbar above the editor); moved left when it would pass the editor's right edge.
/// </summary>
internal static class SignaturePlacement
{
    /// <summary>Space between the card and the caret's line.</summary>
    internal const double Gap = 4;

    /// <summary>Lines the card's left edge up with the caret, a little to its left (the card's padding).</summary>
    internal const double Indent = 12;

    /// <param name="caretX">The caret's x, in the same coordinates as <paramref name="area"/>.</param>
    /// <param name="lineTop">Top of the caret's line.</param>
    /// <param name="lineBottom">Bottom of the caret's line.</param>
    /// <param name="card">The card's size.</param>
    /// <param name="area">The visible text area of the editor.</param>
    /// <returns>The card's top-left corner.</returns>
    internal static Point Place(double caretX, double lineTop, double lineBottom, Size card, Rect area)
    {
        var x = Math.Max(area.Left, Math.Min(caretX - Indent, area.Right - card.Width));
        var above = lineTop - Gap - card.Height;
        var y = above >= area.Top ? above : lineBottom + Gap;
        return new Point(x, y);
    }
}
