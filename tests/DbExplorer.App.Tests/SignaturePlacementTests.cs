using Avalonia;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>Where the signature card goes: above the caret's line when it fits in the editor, else below; never past its edges.</summary>
public class SignaturePlacementTests
{
    private static readonly Rect Editor = new(300, 110, 900, 250);   // the visible text area, below the toolbar
    private static readonly Size Card = new(220, 40);

    [Fact]
    public void AboveTheLine_WhenItFits()
    {
        var p = SignaturePlacement.Place(500, 200, 218, Card, Editor);
        Assert.Equal(new Point(500 - SignaturePlacement.Indent, 200 - SignaturePlacement.Gap - 40), p);
    }

    [Fact]
    public void BelowTheLine_OnTheFirstLine_NeverOverTheToolbar()
    {
        var p = SignaturePlacement.Place(500, 112, 130, Card, Editor);
        Assert.Equal(130 + SignaturePlacement.Gap, p.Y);
        Assert.True(p.Y >= Editor.Top);
    }

    [Fact]
    public void ExactlyFitting_StaysAbove()
    {
        var p = SignaturePlacement.Place(500, Editor.Top + SignaturePlacement.Gap + 40, 200, Card, Editor);
        Assert.Equal(Editor.Top, p.Y);
    }

    [Fact]
    public void ClampedInsideTheEditor_Horizontally()
    {
        Assert.Equal(Editor.Right - Card.Width, SignaturePlacement.Place(1190, 200, 218, Card, Editor).X);
        Assert.Equal(Editor.Left, SignaturePlacement.Place(305, 200, 218, Card, Editor).X);
    }

    [Fact]
    public void CardWiderThanTheEditor_StartsAtItsLeftEdge()
    {
        Assert.Equal(Editor.Left, SignaturePlacement.Place(700, 200, 218, new Size(1000, 40), Editor).X);
    }
}
