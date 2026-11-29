using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The cursors brought back by undo and redo (<see cref="MultiCursorHistory"/>), with one-cursor edits in between.</summary>
public class MultiCursorHistoryTests
{
    private static MultiSelection Carets(params int[] offsets) =>
        MultiSelection.Create(offsets.Select(TextSelection.At).ToList(), offsets.Length - 1);

    private static int[] CaretsOf(MultiSelection? s) => s is null ? [] : s.Items.Select(i => i.Caret).ToArray();

    [Fact]
    public void Undo_GivesTheCursorsBefore_Redo_TheCursorsAfter()
    {
        var h = new MultiCursorHistory();
        h.Record("a\na", Carets(0, 2), "xa\nxa", Carets(1, 4));

        Assert.Equal([0, 2], CaretsOf(h.Undone("xa\nxa", "a\na")));
        Assert.Equal([1, 4], CaretsOf(h.Redone("a\na", "xa\nxa")));
        Assert.Equal([0, 2], CaretsOf(h.Undone("xa\nxa", "a\na")));
    }

    [Fact]
    public void AOneCursorEditInBetween_MatchesNothing_AndTheMultiCursorEditStillFindsItsCursors()
    {
        var h = new MultiCursorHistory();
        h.Record("a\na", Carets(0, 2), "xa\nxa", Carets(1, 4));
        h.Edited();   // "!" typed with one cursor: "xa\nxa!"

        Assert.Null(h.Undone("xa\nxa!", "xa\nxa"));
        Assert.Equal([0, 2], CaretsOf(h.Undone("xa\nxa", "a\na")));
        Assert.Equal([1, 4], CaretsOf(h.Redone("a\na", "xa\nxa")));
        Assert.Null(h.Redone("xa\nxa", "xa\nxa!"));
        Assert.Null(h.Undone("xa\nxa!", "xa\nxa"));
        Assert.Equal([0, 2], CaretsOf(h.Undone("xa\nxa", "a\na")));
    }

    [Fact]
    public void ANewEdit_ForgetsWhatCouldBeRedone()
    {
        var h = new MultiCursorHistory();
        h.Record("a\na", Carets(0, 2), "xa\nxa", Carets(1, 4));
        Assert.NotNull(h.Undone("xa\nxa", "a\na"));
        h.Edited();
        Assert.Equal(0, h.RedoCount);
        Assert.Null(h.Redone("a\na", "xa\nxa"));
    }

    [Fact]
    public void ContinuedTyping_IsOneStep()
    {
        var h = new MultiCursorHistory();
        h.Record("\n", Carets(0, 1), "x\nx", Carets(1, 3));
        h.Extend("xy\nxy", Carets(2, 5));
        Assert.Equal(1, h.UndoCount);
        Assert.Equal([0, 1], CaretsOf(h.Undone("xy\nxy", "\n")));
        Assert.Equal([2, 5], CaretsOf(h.Redone("\n", "xy\nxy")));
    }

    [Fact]
    public void KeepsOnlyTheLastEdits()
    {
        var h = new MultiCursorHistory(capacity: 2);
        for (var i = 0; i < 5; i++) h.Record(new string('a', i), Carets(0, 0), new string('a', i + 1), Carets(0, 0));
        Assert.Equal(2, h.UndoCount);
    }

    // ---- completion at every cursor ----

    [Theory]
    [InlineData("se\nse", new[] { 2, 5 }, "se")]
    [InlineData("a \nb ", new[] { 2, 5 }, "")]
    [InlineData("se\nsel", new[] { 2, 6 }, null)]
    public void SharedPrefix_OnlyWhenEveryCaretTypedTheSameWord(string text, int[] carets, string? prefix) =>
        Assert.Equal(prefix, MultiEdits.SharedPrefix(text, Carets(carets)));

    [Fact]
    public void SharedPrefix_NoneWithASelection() =>
        Assert.Null(MultiEdits.SharedPrefix("se\nse", MultiSelection.Create([new TextSelection(0, 2), TextSelection.At(5)], 1)));

    [Fact]
    public void Complete_ReplacesTheWordAtEveryCaret()
    {
        const string text = "x se y\nse";
        var r = MultiEdits.Complete(text, Carets(4, 9), before: 2, replaced: "se", inserted: "SELECT", caretInInserted: 6);
        Assert.Equal("x SELECT y\nSELECT", r.Text);
        Assert.Equal([8, 17], CaretsOf(r.Selections));
    }

    [Fact]
    public void Complete_WhereTheWordIsNotThere_InsertsAtTheCaret()
    {
        const string text = "se\nab";
        var r = MultiEdits.Complete(text, Carets(5, 2), before: 2, replaced: "se", inserted: "SELECT", caretInInserted: 6);
        Assert.Equal("SELECT\nabSELECT", r.Text);
    }
}
