using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>Where the marks of the overview ruler go: proportional to the document, never too thin, merged when they touch.</summary>
public class OverviewRulerLayoutTests
{
    private const double LineHeight = 20;

    // 100 lines of 20 px: a 2,000 px document.
    private static double Top(int line) => (line - 1) * LineHeight;

    [Fact]
    public void Marks_AreProportionalToTheDocument()
    {
        var bars = OverviewRulerLayout.Layout([new RulerMark(51, 60, RulerMarkKind.RunOk)], Top, 100, 2000, 400, 200);

        var bar = Assert.Single(bars);
        Assert.Equal(100, bar.Top, 3);   // line 51 is half way down
        Assert.Equal(20, bar.Height, 3);   // 10 lines of 100
        Assert.Equal(RulerMarkKind.RunOk, bar.Kind);
    }

    [Fact]
    public void ShortDocument_MarksSitBesideTheirLines()
    {
        // 10 lines (200 px) in a 400 px viewport, on a 400 px ruler: one pixel of ruler per pixel of text.
        var bars = OverviewRulerLayout.Layout([new RulerMark(5, 5, RulerMarkKind.CaretStatement)], Top, 10, 200, 400, 400);

        Assert.Equal(80, Assert.Single(bars).Top, 3);
    }

    [Fact]
    public void OneLineOfALongScript_KeepsAVisibleHeight_AndStaysInside()
    {
        var bars = OverviewRulerLayout.Layout(
            [new RulerMark(1, 1, RulerMarkKind.Occurrence), new RulerMark(100, 100, RulerMarkKind.ErrorPosition)], Top, 100, 2000, 400, 200);

        Assert.All(bars, b => Assert.True(b.Height >= OverviewRulerLayout.MinBarHeight));
        Assert.All(bars, b => Assert.InRange(b.Top + b.Height, 0, 200.0001));
    }

    [Fact]
    public void TouchingMarksOfOneKind_Merge_OtherKindsStay()
    {
        var bars = OverviewRulerLayout.Layout(
        [
            new RulerMark(1, 10, RulerMarkKind.RunOk), new RulerMark(11, 20, RulerMarkKind.RunOk),
            new RulerMark(5, 5, RulerMarkKind.SearchMatch), new RulerMark(80, 80, RulerMarkKind.RunOk),
        ], Top, 100, 2000, 400, 200);

        var ok = bars.Where(b => b.Kind == RulerMarkKind.RunOk).ToList();
        Assert.Equal(2, ok.Count);
        Assert.Equal(0, ok[0].Top, 3);
        Assert.Equal(40, ok[0].Height, 3);
        Assert.Single(bars, b => b.Kind == RulerMarkKind.SearchMatch);
        // Drawn in kind order: the run results over the find matches.
        Assert.True(bars.ToList().FindIndex(b => b.Kind == RulerMarkKind.SearchMatch) < bars.ToList().FindIndex(b => b.Kind == RulerMarkKind.RunOk));
    }

    [Fact]
    public void FoldedLines_TakeNoRoom()
    {
        // Lines 11 to 90 folded: they all have the top of line 11, the document is 21 lines high.
        static double Folded(int line) => line <= 11 ? Top(line) : line <= 90 ? Top(11) + LineHeight : Top(line - 79);
        var bars = OverviewRulerLayout.Layout([new RulerMark(95, 95, RulerMarkKind.Cursor)], Folded, 100, 21 * LineHeight, 100, 210);

        Assert.InRange(Assert.Single(bars).Top, 150, 210);
    }

    [Fact]
    public void Click_GivesTheDocumentPointUnderIt()
    {
        Assert.Equal(1000, OverviewRulerLayout.DocumentTopAt(100, 2000, 400, 200), 3);
        Assert.Equal(2000, OverviewRulerLayout.DocumentTopAt(500, 2000, 400, 200), 3);   // below the ruler: the end
        Assert.Equal(100, OverviewRulerLayout.DocumentTopAt(100, 200, 400, 400), 3);   // short document: beside its line
    }

    [Fact]
    public void NothingToShow_GivesNoBars()
    {
        Assert.Empty(OverviewRulerLayout.Layout([new RulerMark(1, 1, RulerMarkKind.RunOk)], Top, 100, 2000, 400, 0));
        Assert.Empty(OverviewRulerLayout.Layout([], Top, 100, 2000, 400, 200));
    }
}
