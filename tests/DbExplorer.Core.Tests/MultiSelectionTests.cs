using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The multi-cursor model: the selection set (sorting, merging, adding cursors) and the edits applied at every cursor.</summary>
public class MultiSelectionTests
{
    private static MultiSelection Carets(params int[] offsets) =>
        MultiSelection.Create(offsets.Select(TextSelection.At).ToList(), offsets.Length - 1);

    private static MultiSelection Ranges(params (int Anchor, int Caret)[] ranges) =>
        MultiSelection.Create(ranges.Select(r => new TextSelection(r.Anchor, r.Caret)).ToList(), ranges.Length - 1);

    private static int[] CaretsOf(MultiSelection s) => s.Items.Select(i => i.Caret).ToArray();

    private static string Replayed(string text, MultiEditResult result)
    {
        // The changes, applied from the last to the first like the editor does, give the same text.
        foreach (var c in result.Changes.Reverse()) text = text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        return text;
    }

    private static readonly PairingContext Pairs = new(DbKind.SqlServer, true, _ => false);

    // ---- the set ----

    [Fact]
    public void Create_SortsTheSelections_AndKeepsTrackOfThePrimary()
    {
        var s = MultiSelection.Create([TextSelection.At(9), TextSelection.At(2), TextSelection.At(5)], 0);
        Assert.Equal([2, 5, 9], CaretsOf(s));
        Assert.Equal(9, s.Primary.Caret);
    }

    [Fact]
    public void Create_MergesOverlappingSelections()
    {
        var s = MultiSelection.Create([new TextSelection(0, 5), new TextSelection(3, 8)], 1);
        var only = Assert.Single(s.Items);
        Assert.Equal((0, 8), (only.Start, only.End));
        Assert.Equal(0, s.PrimaryIndex);
    }

    [Fact]
    public void Create_MergesTouchingSelections_AndACaretAtTheEdgeOfOne()
    {
        Assert.Single(MultiSelection.Create([new TextSelection(0, 3), new TextSelection(3, 6)], 0).Items);
        Assert.Single(MultiSelection.Create([new TextSelection(2, 6), TextSelection.At(6)], 1).Items);
        Assert.Single(Carets(4, 4).Items);
        Assert.Equal(2, Carets(4, 5).Count);
    }

    [Fact]
    public void Create_TheMergedSelectionTakesTheDirectionOfThePrimary()
    {
        var s = MultiSelection.Create([new TextSelection(0, 4), new TextSelection(8, 2)], 1);
        Assert.Equal(new TextSelection(8, 0), Assert.Single(s.Items));
    }

    [Fact]
    public void Toggle_AddsACaret_ThenRemovesIt_ButNeverTheLastOne()
    {
        var one = Carets(3);
        var two = one.Toggle(7);
        Assert.Equal([3, 7], CaretsOf(two));
        Assert.Equal(7, two.Primary.Caret);
        var back = two.Toggle(7);
        Assert.Equal([3], CaretsOf(back));
        Assert.Same(back, back.Toggle(3));
    }

    [Fact]
    public void Toggle_InsideASelection_RemovesThatSelection()
    {
        var s = Ranges((0, 4), (10, 10)).Toggle(2);
        Assert.Equal([10], CaretsOf(s));
    }

    [Fact]
    public void Remove_ThePrimary_MakesThePreviousOneThePrimary()
    {
        var s = Carets(1, 5, 9).WithPrimary(1).Remove(1);
        Assert.Equal([1, 9], CaretsOf(s));
        Assert.Equal(1, s.Primary.Caret);
        Assert.Equal(9, Carets(1, 5, 9).WithPrimary(0).Remove(0).Primary.Caret);   // wraps around
    }

    [Fact]
    public void AddLine_Below_KeepsTheColumn_AndClampsToAShorterLine()
    {
        const string text = "abcdef\nab\nabcdef";
        var s = Carets(4).AddLine(text, above: false)!;
        Assert.Equal([4, 9], CaretsOf(s));   // "ab" is shorter: its end
        Assert.Equal(9, s.Primary.Caret);
        s = s.AddLine(text, above: false)!;
        Assert.Equal([4, 9, 12], CaretsOf(s));   // from the last caret: column 2 of the third line
        Assert.Null(s.AddLine(text, above: false));
    }

    [Fact]
    public void AddLine_Above_StartsFromTheFirstCaret_AndStopsAtTheTop()
    {
        const string text = "abc\r\nabc\r\nabc";
        var s = Carets(12).AddLine(text, above: true)!;
        Assert.Equal([7, 12], CaretsOf(s));
        s = s.AddLine(text, above: true)!;
        Assert.Equal([2, 7, 12], CaretsOf(s));
        Assert.Null(s.AddLine(text, above: true));
    }

    [Fact]
    public void AtLineEnds_PutsACaretAtTheEndOfEverySelectedLine()
    {
        const string text = "one\ntwo\nthree\nfour";
        var s = Ranges((1, 10)).AtLineEnds(text);
        Assert.Equal([3, 7, 13], CaretsOf(s));
        // A selection ending at the very start of a line does not take that line.
        Assert.Equal([3, 7], CaretsOf(Ranges((0, 8)).AtLineEnds(text)));
    }

    [Fact]
    public void AddNextOccurrence_FirstSelectsTheWord_ThenAddsTheNextOnes_WrappingAround()
    {
        const string text = "select o.id from orders o join o2 on o.id = o2.id";
        var s = Carets(10).AddNextOccurrence(text, DbKind.SqlServer)!;
        Assert.Equal((9, 11), (s.Primary.Start, s.Primary.End));
        s = s.AddNextOccurrence(text, DbKind.SqlServer)!;
        Assert.Equal(2, s.Count);
        Assert.Equal("id", text[s.Primary.Start..s.Primary.End]);
        Assert.Equal(text.IndexOf("o.id =", StringComparison.Ordinal) + 2, s.Primary.Start);
        s = s.AddNextOccurrence(text, DbKind.SqlServer)!;
        Assert.Equal(3, s.Count);
        Assert.Equal(text.Length - 2, s.Primary.Start);
        Assert.Null(s.AddNextOccurrence(text, DbKind.SqlServer));   // all of them are selected
    }

    [Fact]
    public void AddNextOccurrence_AWholeWord_SkipsLongerWords_StringsAndComments()
    {
        const string text = "select o from orders o -- o\nwhere 'o' = o.x";
        var s = MultiSelection.Single(new TextSelection(7, 8)).AllOccurrences(text, DbKind.SqlServer)!;
        Assert.Equal([7, 21, text.LastIndexOf("o.x", StringComparison.Ordinal)], s.Items.Select(i => i.Start).ToArray());
    }

    [Fact]
    public void AddNextOccurrence_SelectedText_IsMatchedAsTextIgnoringCase()
    {
        const string text = "ab_c AB_C xab_cx";
        var s = MultiSelection.Single(new TextSelection(0, 2)).AllOccurrences(text, DbKind.SqlServer)!;
        Assert.Equal([0, 5, 11], s.Items.Select(i => i.Start).ToArray());
        Assert.Equal(0, s.Primary.Start);
    }

    [Fact]
    public void AllOccurrences_FromACaret_TakesTheWordFirst()
    {
        const string text = "x + y + x";
        var s = Carets(0).AllOccurrences(text, DbKind.Postgres)!;
        Assert.Equal([(0, 1), (8, 9)], s.Items.Select(i => (i.Start, i.End)).ToArray());
        Assert.Null(Carets(2).AllOccurrences("x + y", DbKind.Postgres));   // no word at the caret
    }

    // ---- typing ----

    [Fact]
    public void Type_InsertsAtEveryCaret_AndShiftsTheLaterOnes()
    {
        var r = MultiEdits.Type("ab\ncd\nef", Carets(1, 4, 7), "XY");
        Assert.Equal("aXYb\ncXYd\neXYf", r.Text);
        Assert.Equal([3, 8, 13], CaretsOf(r.Selections));
        Assert.Equal(r.Text, Replayed("ab\ncd\nef", r));
        Assert.Equal(2, r.Selections.PrimaryIndex);
    }

    [Fact]
    public void Type_ReplacesEverySelection()
    {
        var r = MultiEdits.Type("foo bar foo", Ranges((0, 3), (8, 11)), "x");
        Assert.Equal("x bar x", r.Text);
        Assert.Equal([1, 7], CaretsOf(r.Selections));
    }

    [Fact]
    public void Type_AnOpener_GetsItsCloserAtEveryCaret()
    {
        var r = MultiEdits.Type("a \nb ", Carets(2, 5), "(", Pairs);
        Assert.Equal("a ()\nb ()", r.Text);
        Assert.Equal([3, 8], CaretsOf(r.Selections));
        Assert.Equal([3, 8], r.Closers.ToArray());
    }

    [Fact]
    public void Type_AnOpener_SurroundsEverySelection()
    {
        var r = MultiEdits.Type("ab cd", Ranges((0, 2), (5, 3)), "(", Pairs);
        Assert.Equal("(ab) (cd)", r.Text);
        Assert.Equal(new TextSelection(1, 3), r.Selections.Items[0]);
        Assert.Equal(new TextSelection(8, 6), r.Selections.Items[1]);   // still backwards
    }

    [Fact]
    public void Type_TheCloserTheEditorAdded_StepsOverIt()
    {
        var added = new PairingContext(DbKind.SqlServer, true, at => at is 3 or 8);
        var r = MultiEdits.Type("a ()\nb ()", Carets(3, 8), ")", added);
        Assert.Equal("a ()\nb ()", r.Text);
        Assert.Empty(r.Changes);
        Assert.Equal([4, 9], CaretsOf(r.Selections));
        // A closer the user typed is typed again.
        Assert.Equal("a ())\nb ())", MultiEdits.Type("a ()\nb ()", Carets(3, 8), ")", Pairs).Text);
    }

    [Fact]
    public void Type_WithoutAutoClose_InsertsTheOpenerAlone()
    {
        var off = Pairs with { AutoClose = false };
        Assert.Equal("a (\nb (", MultiEdits.Type("a \nb ", Carets(2, 5), "(", off).Text);
    }

    // ---- deleting ----

    [Fact]
    public void Backspace_DeletesBeforeEveryCaret_AndCaretsThatMeetMerge()
    {
        var r = MultiEdits.Backspace("abcd", Carets(2, 3));
        Assert.Equal("ad", r.Text);
        Assert.Equal([1], CaretsOf(r.Selections));
    }

    [Fact]
    public void Backspace_AtTheStartOfALine_JoinsItWithThePreviousOne_CrLfAsOne()
    {
        var r = MultiEdits.Backspace("ab\r\ncd\r\nef", Carets(4, 8));
        Assert.Equal("abcdef", r.Text);
        Assert.Equal([2, 4], CaretsOf(r.Selections));
        Assert.Equal("x", MultiEdits.Backspace("x", Carets(0)).Text);   // nothing before the caret
    }

    [Fact]
    public void Backspace_InAnEmptyPairTheEditorAdded_RemovesBoth()
    {
        var added = new PairingContext(DbKind.SqlServer, true, at => at is 3 or 8);
        Assert.Equal("a \nb ", MultiEdits.Backspace("a ()\nb ()", Carets(3, 8), added).Text);
        Assert.Equal("a )\nb )", MultiEdits.Backspace("a ()\nb ()", Carets(3, 8), Pairs).Text);
    }

    [Fact]
    public void Delete_DeletesAfterEveryCaret_AndDeletesSelections()
    {
        Assert.Equal("bd", MultiEdits.Delete("abcd", Carets(0, 2)).Text);
        Assert.Equal("abcd", MultiEdits.Delete("ab\r\ncd", Carets(2)).Text);
        Assert.Equal("a c", MultiEdits.Delete("ab cd", Ranges((1, 2), (4, 5))).Text);
    }

    [Fact]
    public void DeleteWord_Left_AndRight()
    {
        var r = MultiEdits.DeleteWord("select foo\nselect bar", Carets(10, 21), left: true);
        Assert.Equal("select \nselect ", r.Text);
        Assert.Equal("select  =\nx  = 1", MultiEdits.DeleteWord("select abc =\nx abc = 1", Carets(7, 15), left: false).Text);
    }

    [Fact]
    public void DeleteWord_TwoCaretsInOneWord_DoNotOverlap()
    {
        var r = MultiEdits.DeleteWord("abc defghi", Carets(8, 9), left: true);
        Assert.Equal("abc i", r.Text);
        Assert.Equal([4], CaretsOf(r.Selections));
    }

    // ---- lines ----

    [Fact]
    public void NewLine_KeepsTheIndentOfEachLine()
    {
        var r = MultiEdits.NewLine("  ab\n\tcd", Carets(3, 7));
        Assert.Equal("  a\n  b\n\tc\n\td", r.Text);
        Assert.Equal([6, 12], CaretsOf(r.Selections));
    }

    [Fact]
    public void Indent_BareCarets_InsertTheUnit_SelectionsIndentTheirLines()
    {
        Assert.Equal("a\tb\nc\td", MultiEdits.Indent("ab\ncd", Carets(1, 4), "\t", 4, outdent: false).Text);
        var r = MultiEdits.Indent("ab\ncd\nef", Ranges((0, 4), (6, 7)), "  ", 2, outdent: false);
        Assert.Equal("  ab\n  cd\n  ef", r.Text);
        Assert.Equal(new TextSelection(0, 8), r.Selections.Items[0]);
    }

    [Fact]
    public void Outdent_RemovesATabOrSomeSpaces_OnEveryLineOfEveryCaret()
    {
        var r = MultiEdits.Indent("\tab\n    cd\n  ef", Carets(2, 9, 14), "    ", 4, outdent: true);
        Assert.Equal("ab\ncd\nef", r.Text);
        Assert.Equal([1, 4, 7], CaretsOf(r.Selections));
    }

    // ---- clipboard ----

    [Fact]
    public void Paste_AsManyLinesAsCursors_GivesOneLineToEach()
    {
        var r = MultiEdits.Paste("a\nb\nc", Carets(1, 3, 5), "1\n2\n3");
        Assert.Equal("a1\nb2\nc3", r.Text);
        Assert.Equal("a1\nb2\nc3", MultiEdits.Paste("a\nb\nc", Carets(1, 3, 5), "1\r\n2\r\n3\r\n").Text);   // the last line break is dropped
    }

    [Fact]
    public void Paste_OtherwiseTheWholeTextAtEveryCursor_InTheTextsLineBreaks()
    {
        var r = MultiEdits.Paste("a\r\nb", Carets(1, 4), "x\ny\nz");
        Assert.Equal("ax\r\ny\r\nz\r\nbx\r\ny\r\nz", r.Text);
        Assert.Equal([8, r.Text.Length], CaretsOf(r.Selections));
    }

    [Fact]
    public void Copy_JoinsTheSelectionsWithLineBreaks_AndPastesBackOnePerCursor()
    {
        const string text = "id, name\nid, total";
        var s = Ranges((0, 2), (9, 11));
        var copied = MultiEdits.Copy(text, s);
        Assert.Equal("id\nid", copied);
        Assert.Equal(text, MultiEdits.Paste(text, s, copied).Text);
    }

    [Fact]
    public void Copy_BareCarets_CopiesTheirLines()
    {
        Assert.Equal("ab\ncd\n", MultiEdits.Copy("ab\ncd\nef", Carets(0, 1, 4)));
    }

    [Fact]
    public void Cut_DeletesTheSelections_OrTheLinesOfBareCarets()
    {
        var (r, copied) = MultiEdits.Cut("ab cd ef", Ranges((0, 2), (6, 8)));
        Assert.Equal(" cd ", r.Text);
        Assert.Equal("ab\nef", copied);
        (r, copied) = MultiEdits.Cut("ab\ncd\nef", Carets(1, 7));
        Assert.Equal("cd\n", r.Text);
        Assert.Equal("ab\nef\n", copied);
    }

    // ---- moving ----

    [Fact]
    public void Move_EveryCaret_AndShiftExtendsEach()
    {
        const string text = "abc\nabc";
        Assert.Equal([2, 6], CaretsOf(MultiCaretMoves.Move(text, Carets(1, 5), CaretMove.Right, extend: false)));
        var extended = MultiCaretMoves.Move(text, Carets(1, 5), CaretMove.End, extend: true);
        Assert.Equal([new TextSelection(1, 3), new TextSelection(5, 7)], extended.Items.ToArray());
        // A plain arrow collapses each selection to its edge.
        Assert.Equal([1, 5], CaretsOf(MultiCaretMoves.Move(text, extended, CaretMove.Left, extend: false)));
    }

    [Fact]
    public void Move_CaretsThatMeet_Merge()
    {
        var s = MultiCaretMoves.Move("abc", Carets(0, 1), CaretMove.Left, extend: false);
        Assert.Equal([0], CaretsOf(s));
    }

    [Fact]
    public void Move_Home_GoesToTheFirstNonBlank_ThenToTheLineStart()
    {
        const string text = "  ab\n  cd";
        var s = MultiCaretMoves.Move(text, Carets(4, 9), CaretMove.Home, extend: false);
        Assert.Equal([2, 7], CaretsOf(s));
        Assert.Equal([0, 5], CaretsOf(MultiCaretMoves.Move(text, s, CaretMove.Home, extend: false)));
    }

    [Fact]
    public void Move_UpAndDown_KeepTheColumn_WordMovesStopAtWords()
    {
        const string text = "abcd\nab\nabcd";
        Assert.Equal([7, 10], CaretsOf(MultiCaretMoves.Move(text, Carets(3, 7), CaretMove.Down, extend: false)));
        Assert.Equal([0, 1], CaretsOf(MultiCaretMoves.Move(text, Carets(0, 6), CaretMove.Up, extend: false)));
        Assert.Equal([6, 11], CaretsOf(MultiCaretMoves.Move("select a.id, b.id", Carets(0, 9), CaretMove.WordRight, extend: false)));
    }

    [Fact]
    public void Map_FollowsInsertsAndDeletes()
    {
        TextReplacement[] changes = [new(2, 0, "xx"), new(5, 2, "")];
        Assert.Equal(1, MultiEdits.Map(1, changes, after: true));
        Assert.Equal(2, MultiEdits.Map(2, changes, after: false));
        Assert.Equal(4, MultiEdits.Map(2, changes, after: true));
        Assert.Equal(7, MultiEdits.Map(5, changes, after: true));   // the start of the deleted range
        Assert.Equal(7, MultiEdits.Map(6, changes, after: true));
        Assert.Equal(8, MultiEdits.Map(8, changes, after: true));
    }
}
