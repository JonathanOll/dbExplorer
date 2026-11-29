using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The line commands of the SQL editor as pure (text, selection) transforms.</summary>
public class LineEditsTests
{
    private static string Applied(string text, EditorEdit? edit)
    {
        var e = Assert.NotNull(edit);
        return string.Concat(text.AsSpan(0, e.Start), e.Text, text.AsSpan(e.Start + e.Length));
    }

    [Fact]
    public void Duplicate_Down_CopiesTheLine_AndTheCaretFollowsTheCopy()
    {
        const string text = "a\nbc\nd";
        var edit = LineEdits.Duplicate(text, 3, 3, down: true);
        Assert.Equal("a\nbc\nbc\nd", Applied(text, edit));
        Assert.Equal(6, edit!.Value.Caret);   // same column, on the copy
    }

    [Fact]
    public void Duplicate_Up_KeepsTheCaretOnTheUpperCopy()
    {
        const string text = "a\nbc\nd";
        var edit = LineEdits.Duplicate(text, 3, 3, down: false);
        Assert.Equal("a\nbc\nbc\nd", Applied(text, edit));
        Assert.Equal(3, edit!.Value.Caret);
    }

    [Fact]
    public void Duplicate_ASelectionOfWholeLines_DoesNotTakeTheLineItOnlyTouches()
    {
        const string text = "a\nb\nc";
        var edit = LineEdits.Duplicate(text, 0, 4, down: true);   // "a\nb\n" selected: the caret sits at the start of "c"
        Assert.Equal("a\nb\na\nb\nc", Applied(text, edit));
        Assert.Equal((4, 8), (edit!.Value.Anchor, edit.Value.Caret));
    }

    [Fact]
    public void Duplicate_KeepsCrLf()
    {
        const string text = "a\r\nb";
        Assert.Equal("a\r\nb\r\nb", Applied(text, LineEdits.Duplicate(text, 4, 4, down: true)));
    }

    [Fact]
    public void Move_Up_SwapsWithTheLineAbove_AndTheSelectionMoves()
    {
        const string text = "one\ntwo\nthree";
        var edit = LineEdits.Move(text, 5, 6, up: true);
        Assert.Equal("two\none\nthree", Applied(text, edit));
        Assert.Equal((1, 2), (edit!.Value.Anchor, edit.Value.Caret));
    }

    [Fact]
    public void Move_Down_SeveralLines()
    {
        const string text = "one\ntwo\nthree\nfour";
        var edit = LineEdits.Move(text, 0, 5, up: false);   // "one" and "two"
        Assert.Equal("three\none\ntwo\nfour", Applied(text, edit));
        Assert.Equal((6, 11), (edit!.Value.Anchor, edit.Value.Caret));
    }

    [Fact]
    public void Move_AtTheEdges_DoesNothing()
    {
        Assert.Null(LineEdits.Move("one\ntwo", 1, 1, up: true));
        Assert.Null(LineEdits.Move("one\ntwo", 5, 5, up: false));
    }

    [Fact]
    public void Move_Down_KeepsCrLf()
    {
        const string text = "a\r\nb\r\nc";
        Assert.Equal("b\r\na\r\nc", Applied(text, LineEdits.Move(text, 0, 0, up: false)));
    }

    [Fact]
    public void Delete_RemovesTheLinesAndTheirBreak()
    {
        const string text = "one\ntwo\nthree\nfour";
        var edit = LineEdits.Delete(text, 5, 9);   // from "wo" to "h": the lines "two" and "three"
        Assert.Equal("one\nfour", Applied(text, edit));
        Assert.Equal(4, edit!.Value.Caret);
    }

    [Fact]
    public void Delete_AMiddleLine_PutsTheCaretOnTheNextOne()
    {
        const string text = "one\ntwo\nthree";
        var edit = LineEdits.Delete(text, 5, 5);
        Assert.Equal("one\nthree", Applied(text, edit));
        Assert.Equal(4, edit!.Value.Caret);
    }

    [Fact]
    public void Delete_TheLastLine_TakesTheBreakBeforeIt()
    {
        const string text = "one\ntwo";
        var edit = LineEdits.Delete(text, 6, 6);
        Assert.Equal("one", Applied(text, edit));
        Assert.Equal(0, edit!.Value.Caret);
        Assert.Equal("", Applied("only", LineEdits.Delete("only", 2, 2)));
        Assert.Null(LineEdits.Delete("", 0, 0));
    }

    [Fact]
    public void BlockComment_WrapsTheSelection_AndASecondToggleRestoresIt()
    {
        const string text = "select a, b from t";
        var on = LineEdits.ToggleBlockComment(text, 7, 11);
        var commented = Applied(text, on);
        Assert.Equal("select /* a, b */ from t", commented);
        var off = LineEdits.ToggleBlockComment(commented, on!.Value.Anchor, on.Value.Caret);
        Assert.Equal(text, Applied(commented, off));
        Assert.Equal((7, 11), (off!.Value.Anchor, off.Value.Caret));
    }

    [Fact]
    public void BlockComment_WithoutSelection_TakesTheLineWithoutItsIndentation()
    {
        const string text = "x\n    select 1\ny";
        var edit = LineEdits.ToggleBlockComment(text, 8, 8);
        Assert.Equal("x\n    /* select 1 */\ny", Applied(text, edit));
        Assert.Equal(11, edit!.Value.Caret);   // still before "lect"
        Assert.Equal(text, Applied("x\n    /* select 1 */\ny", LineEdits.ToggleBlockComment("x\n    /* select 1 */\ny", 12, 12)));
    }

    [Fact]
    public void BlockComment_OnAnEmptyLine_PutsTheCaretBetweenTheMarkers()
    {
        var edit = LineEdits.ToggleBlockComment("", 0, 0);
        Assert.Equal("/*  */", Applied("", edit));
        Assert.Equal(3, edit!.Value.Caret);
    }

    [Fact]
    public void NextOccurrence_SelectsTheWord_ThenTheNextOne_IgnoringCase_AndWraps()
    {
        const string text = "select id from t where ID = 1 and id > 0";
        Assert.Equal((7, 9), LineEdits.NextOccurrence(text, 8, 8, forward: true));
        Assert.Equal((23, 25), LineEdits.NextOccurrence(text, 7, 9, forward: true));
        Assert.Equal((34, 36), LineEdits.NextOccurrence(text, 23, 25, forward: true));
        Assert.Equal((7, 9), LineEdits.NextOccurrence(text, 34, 36, forward: true));   // wraps
        Assert.Equal((34, 36), LineEdits.NextOccurrence(text, 7, 9, forward: false));  // wraps backwards
        Assert.Equal((7, 9), LineEdits.NextOccurrence(text, 23, 25, forward: false));
    }

    [Fact]
    public void NextOccurrence_NothingElse_OrNoWord_IsNull()
    {
        Assert.Null(LineEdits.NextOccurrence("select x", 7, 8, forward: true));
        Assert.Null(LineEdits.NextOccurrence("a  b", 2, 2, forward: true));
    }
}
