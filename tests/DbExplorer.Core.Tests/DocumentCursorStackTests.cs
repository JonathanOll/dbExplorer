using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentCursorStackTests
{
    private static DocumentCursor Cursor(string id) =>
        new([new KeyValuePair<string, DocumentValue>("pk", new DocString(id))]);

    [Fact]
    public void FirstPage()
    {
        var stack = new DocumentCursorStack();

        Assert.Equal(1, stack.PageNumber);
        Assert.Null(stack.Current);
        Assert.Null(stack.Next);
        Assert.False(stack.CanGoBack);
        Assert.False(stack.CanGoNext);
    }

    [Fact]
    public void Advance_ThenBack_ReturnsToTheSameStartCursor()
    {
        var stack = new DocumentCursorStack();
        var c1 = Cursor("1");
        var c2 = Cursor("2");

        stack.Record(c1);
        Assert.True(stack.CanGoNext);
        Assert.Same(c1, stack.Advance());
        Assert.Equal(2, stack.PageNumber);
        Assert.Same(c1, stack.Current);
        Assert.True(stack.CanGoBack);

        stack.Record(c2);
        Assert.Same(c2, stack.Advance());
        Assert.Equal(3, stack.PageNumber);

        Assert.Same(c1, stack.Back());
        Assert.Equal(2, stack.PageNumber);
        Assert.Same(c1, stack.Current);
        Assert.Same(c2, stack.Next);

        Assert.Null(stack.Back());
        Assert.Equal(1, stack.PageNumber);
        Assert.Null(stack.Current);
        Assert.Same(c1, stack.Next);
    }

    [Fact]
    public void Record_ReplacesTheNextCursor_WhenAPageIsReloaded()
    {
        var stack = new DocumentCursorStack();
        var c1 = Cursor("1");
        var c1b = Cursor("1b");

        stack.Record(c1);
        stack.Advance();
        stack.Record(Cursor("2"));
        stack.Back();
        stack.Record(c1b);

        Assert.Same(c1b, stack.Next);
        Assert.Same(c1b, stack.Advance());
    }

    [Fact]
    public void Record_Null_MeansTheEnd()
    {
        var stack = new DocumentCursorStack();

        stack.Record(null);

        Assert.False(stack.CanGoNext);
        Assert.Null(stack.Next);
    }

    [Fact]
    public void Reset_GoesBackToPage1()
    {
        var stack = new DocumentCursorStack();
        stack.Record(Cursor("1"));
        stack.Advance();
        stack.Record(Cursor("2"));

        stack.Reset();

        Assert.Equal(1, stack.PageNumber);
        Assert.Null(stack.Current);
        Assert.Null(stack.Next);
        Assert.False(stack.CanGoBack);
        Assert.False(stack.CanGoNext);
    }

    [Fact]
    public void Back_OnPage1_ReturnsNullAndStays()
    {
        var stack = new DocumentCursorStack();
        stack.Record(Cursor("1"));

        Assert.Null(stack.Back());

        Assert.Equal(1, stack.PageNumber);
        Assert.True(stack.CanGoNext);
    }

    [Fact]
    public void Advance_WithoutNext_Throws()
    {
        var stack = new DocumentCursorStack();

        Assert.Throws<InvalidOperationException>(() => stack.Advance());
        stack.Record(null);
        Assert.Throws<InvalidOperationException>(() => stack.Advance());
    }
}
