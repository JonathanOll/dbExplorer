using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

public class ColumnEdgeResizerTests
{
    [Theory]
    [InlineData(100, 100, 1)]   // exactly on the right border
    [InlineData(93, 100, 1)]    // 7 px inside: the grid alone (5 px) would miss it
    [InlineData(92, 100, 1)]    // 8 px inside: last pixel of the zone
    [InlineData(91, 100, 0)]
    [InlineData(50, 100, 0)]
    [InlineData(0, 100, -1)]    // left border: resizes the previous column
    [InlineData(4, 100, -1)]
    [InlineData(5, 100, 0)]
    public void EdgeAt_GivesTheGrabbedBorder(double x, double width, int expected) =>
        Assert.Equal(expected, ColumnEdgeResizer.EdgeAt(x, width));

    [Theory]
    [InlineData(150, 30, 64, double.PositiveInfinity, 180)]
    [InlineData(150, -200, 64, double.PositiveInfinity, 64)]   // never below the column minimum
    [InlineData(150, 500, 64, 300, 300)]                       // never above the column maximum
    [InlineData(150, -500, 0, double.PositiveInfinity, 1)]     // never collapsed to nothing
    public void DraggedWidth_StaysInsideTheColumnLimits(double start, double delta, double min, double max, double expected) =>
        Assert.Equal(expected, ColumnEdgeResizer.DraggedWidth(start, delta, min, max));
}
