using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The line commands at every cursor (<see cref="MultiLineEdits"/>) and the Up / Down columns of several carets.</summary>
public class MultiLineEditsTests
{
    private static MultiSelection Carets(params int[] offsets) =>
        MultiSelection.Create(offsets.Select(TextSelection.At).ToList(), offsets.Length - 1);

    private static int[] CaretsOf(MultiSelection s) => s.Items.Select(i => i.Caret).ToArray();

    private static string Replayed(string text, MultiEditResult result)
    {
        foreach (var c in result.Changes.Reverse()) text = text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        return text;
    }

    private static MultiEditResult Checked(string text, MultiEditResult? result)
    {
        Assert.NotNull(result);
        Assert.Equal(result.Text, Replayed(text, result));
        return result;
    }

    // ---- move ----

    [Fact]
    public void MoveDown_MovesTheLinesOfEveryCursor_TheCursorsFollow()
    {
        const string text = "a\nb\nc\nd\ne";
        var r = Checked(text, MultiLineEdits.Move(text, Carets(0, 4), up: false));   // lines a and c
        Assert.Equal("b\na\nd\nc\ne", r.Text);
        Assert.Equal([2, 6], CaretsOf(r.Selections));
    }

    [Fact]
    public void MoveUp_AdjacentCursors_MoveTogetherAsOneBlock()
    {
        const string text = "a\nb\nc\nd";
        var r = Checked(text, MultiLineEdits.Move(text, Carets(2, 4), up: true));   // lines b and c
        Assert.Equal("b\nc\na\nd", r.Text);
        Assert.Equal([0, 2], CaretsOf(r.Selections));
    }

    [Fact]
    public void Move_NothingWhenABlockIsAtTheEdge()
    {
        Assert.Null(MultiLineEdits.Move("a\nb\nc", Carets(0, 4), up: true));
        Assert.Null(MultiLineEdits.Move("a\nb\nc", Carets(0, 4), up: false));
    }

    [Fact]
    public void Move_TwoCursorsOnOneLine_MoveItOnce()
    {
        const string text = "abc\nxyz";
        var r = Checked(text, MultiLineEdits.Move(text, Carets(1, 2), up: false));
        Assert.Equal("xyz\nabc", r.Text);
        Assert.Equal([5, 6], CaretsOf(r.Selections));
    }

    // ---- duplicate ----

    [Fact]
    public void DuplicateDown_CopiesTheLinesOfEveryCursor_TheCursorsGoOnTheCopies()
    {
        const string text = "a\nb\nc";
        var r = Checked(text, MultiLineEdits.Duplicate(text, Carets(0, 4), down: true));
        Assert.Equal("a\na\nb\nc\nc", r.Text);
        Assert.Equal([2, 8], CaretsOf(r.Selections));
    }

    [Fact]
    public void DuplicateUp_TheCursorsStayOnTheUpperCopies()
    {
        const string text = "ab\ncd";
        var r = Checked(text, MultiLineEdits.Duplicate(text, Carets(1, 4), down: false));
        Assert.Equal("ab\nab\ncd\ncd", r.Text);
        Assert.Equal([1, 7], CaretsOf(r.Selections));
    }

    [Fact]
    public void Duplicate_KeepsTheTextsLineBreaks()
    {
        const string text = "a\r\nb";
        var r = Checked(text, MultiLineEdits.Duplicate(text, Carets(0, 3), down: true));
        Assert.Equal("a\r\na\r\nb\r\nb", r.Text);
    }

    // ---- delete ----

    [Fact]
    public void Delete_RemovesTheLinesOfEveryCursor()
    {
        const string text = "a\nb\nc\nd";
        var r = Checked(text, MultiLineEdits.Delete(text, Carets(0, 4)));
        Assert.Equal("b\nd", r.Text);
        Assert.Equal([0, 2], CaretsOf(r.Selections));
    }

    [Fact]
    public void Delete_TheLastLine_TakesTheLineBreakBefore_AndAdjacentCursorsBecomeOne()
    {
        const string text = "a\nb\nc";
        var r = Checked(text, MultiLineEdits.Delete(text, Carets(2, 4)));
        Assert.Equal("a", r.Text);
        Assert.Equal([0], CaretsOf(r.Selections));
        Assert.Equal("", Checked("x\ny", MultiLineEdits.Delete("x\ny", Carets(0, 2))).Text);
        Assert.Null(MultiLineEdits.Delete("", Carets(0)));
    }

    // ---- comments ----

    [Fact]
    public void LineComment_EveryCursorsLine_ThenOffAgain()
    {
        const string text = "select 1\n  select 2\nselect 3";
        var on = Checked(text, MultiLineEdits.ToggleLineComment(text, Carets(0, 11)));
        Assert.Equal("-- select 1\n  -- select 2\nselect 3", on.Text);
        var off = Checked(on.Text, MultiLineEdits.ToggleLineComment(on.Text, on.Selections));
        Assert.Equal(text, off.Text);
        Assert.Equal(2, off.Selections.Count);
    }

    [Fact]
    public void LineComment_ForcedOnOrOff_AndBlankLinesLeftAlone()
    {
        const string text = "-- a\n\nb";
        Assert.Equal("-- -- a\n\n-- b", Checked(text, MultiLineEdits.ToggleLineComment(text, Carets(0, 5, 6), comment: true)).Text);
        Assert.Equal("a\n\nb", Checked(text, MultiLineEdits.ToggleLineComment(text, Carets(0, 6), comment: false)).Text);
        Assert.Null(MultiLineEdits.ToggleLineComment("a\n\n", Carets(2, 3)));
    }

    [Fact]
    public void BlockComment_WrapsEverySelection_AndCaretsOnOneLineCommentItOnce()
    {
        const string text = "a b\ncd";
        var selections = MultiSelection.Create([new TextSelection(0, 1), new TextSelection(2, 3)], 1);
        var r = Checked(text, MultiLineEdits.ToggleBlockComment(text, selections));
        Assert.Equal("/* a */ /* b */\ncd", r.Text);
        Assert.Equal([(0, 7), (8, 15)], r.Selections.Items.Select(s => (s.Start, s.End)).ToArray());

        var lines = Checked(text, MultiLineEdits.ToggleBlockComment(text, Carets(1, 2, 5)));
        Assert.Equal("/* a b */\n/* cd */", lines.Text);
        Assert.Equal(2, lines.Selections.Count);
    }

    // ---- Up / Down ----

    [Fact]
    public void MoveVertical_KeepsTheVisualColumn_TabsExpanded()
    {
        const string text = "\tx\nabcdef";
        var (moved, _) = MultiCaretMoves.MoveVertical(text, Carets(2), down: true, extend: false, tabSize: 4);   // after "\tx": column 5
        Assert.Equal([8], CaretsOf(moved));
        var (back, _) = MultiCaretMoves.MoveVertical(text, moved, down: false, extend: false, tabSize: 4);
        Assert.Equal([2], CaretsOf(back));
    }

    [Fact]
    public void MoveVertical_RemembersTheColumnAcrossAShorterLine()
    {
        const string text = "abcdef\nab\nabcdef\nabcdef";
        var carets = Carets(5, 22);   // column 5 on lines 1 and 4
        var (down, columns) = MultiCaretMoves.MoveVertical(text, carets, down: true, extend: false, tabSize: 4);
        Assert.Equal([9, 23], CaretsOf(down));   // the end of "ab", the end of the text
        var (again, _) = MultiCaretMoves.MoveVertical(text, down, down: true, extend: false, tabSize: 4, columns);
        Assert.Equal([15, 23], CaretsOf(again));   // back to column 5 on line 3
    }

    [Fact]
    public void MoveVertical_CaretsThatMeet_KeepOneColumn()
    {
        const string text = "abc\nabc";
        var (moved, columns) = MultiCaretMoves.MoveVertical(text, Carets(1, 2), down: false, extend: false, tabSize: 4);
        Assert.Equal([0], CaretsOf(moved));
        Assert.Single(columns);
    }

    [Fact]
    public void AddLine_UsesTheVisualColumn()
    {
        const string text = "\tab\nabcdef";
        var added = Carets(2).AddLine(text, above: false, tabSize: 4);
        Assert.Equal([2, 9], CaretsOf(added!));
    }

    [Theory]
    [InlineData("\tab", 1, 4, 4)]
    [InlineData("a\tb", 2, 4, 4)]
    [InlineData("ab", 2, 8, 2)]
    public void VisualColumn_AndBack(string line, int offset, int tabSize, int column)
    {
        Assert.Equal(column, TextLines.VisualColumn(line, offset, tabSize));
        Assert.Equal(offset, TextLines.OffsetAtColumn(line, 0, column, tabSize));
    }
}
