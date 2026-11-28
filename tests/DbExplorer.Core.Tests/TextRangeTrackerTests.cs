using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The ranges of the run marks follow the edits of the script, and go only when their own text is edited.</summary>
public class TextRangeTrackerTests
{
    private const string Script = "SELECT 1;\nSELECT 2;\nSELECT 3;";

    private static (int Start, int End) RangeOf(string text, string part)
    {
        var start = text.IndexOf(part, StringComparison.Ordinal);
        return (start, start + part.Length);
    }

    private static TextRangeTracker<string> Track(string text)
    {
        var tracker = new TextRangeTracker<string>();
        foreach (var part in new[] { "SELECT 1", "SELECT 2", "SELECT 3" })
        {
            var (start, end) = RangeOf(text, part);
            tracker.Set(part, start, end);
        }
        return tracker;
    }

    private static string Edit(TextRangeTracker<string> tracker, string before, string after)
    {
        tracker.Apply(TextChange.Between(before, after)!.Value, after);
        return after;
    }

    [Fact]
    public void Between_FindsTheSingleChange()
    {
        Assert.Null(TextChange.Between("abc", "abc"));
        Assert.Equal(new TextChange(1, 0, 2), TextChange.Between("abc", "axxbc"));
        Assert.Equal(new TextChange(1, 1, 0), TextChange.Between("abc", "ac"));
        Assert.Equal(new TextChange(0, 3, 1), TextChange.Between("abc", "z"));
    }

    [Fact]
    public void AnEditBefore_MovesTheRanges_AndOneAfter_LeavesThem()
    {
        var tracker = Track(Script);
        var text = Edit(tracker, Script, "-- top\n" + Script);
        text = Edit(tracker, text, text + "\n-- end");

        foreach (var part in new[] { "SELECT 1", "SELECT 2", "SELECT 3" })
        {
            Assert.True(tracker.TryGet(part, out var range));
            Assert.Equal(part, text[range.Start..range.End]);
        }
    }

    [Fact]
    public void AnEditOfAStatement_DropsOnlyItsRange()
    {
        var tracker = Track(Script);
        var text = Edit(tracker, Script, Script.Replace("SELECT 2", "SELECT 22 + 1"));

        Assert.False(tracker.TryGet("SELECT 2", out _));
        Assert.True(tracker.TryGet("SELECT 3", out var third));
        Assert.Equal("SELECT 3", text[third.Start..third.End]);
        Assert.True(tracker.TryGet("SELECT 1", out _));
    }

    [Fact]
    public void TypingRightAfterAStatement_ExtendsIt_ButASpaceOrSemicolonDoesNot()
    {
        const string before = "SELECT 1";
        var tracker = new TextRangeTracker<string>();
        tracker.Set("s", 0, before.Length);

        var text = Edit(tracker, before, before + " ");
        Assert.True(tracker.TryGet("s", out _));
        Edit(tracker, text, text + ";");
        Assert.True(tracker.TryGet("s", out _));

        tracker.Set("s", 0, before.Length);
        Edit(tracker, before, before + "0");
        Assert.False(tracker.TryGet("s", out _));

        // Typed a key at a time: the space keeps it, the code after the space continues the statement.
        tracker.Set("s", 0, before.Length);
        text = Edit(tracker, before, before + " ");
        Edit(tracker, text, text + "+");
        Assert.False(tracker.TryGet("s", out _));
    }

    [Fact]
    public void CodeTypedAfterABlankLine_IsANewStatement()
    {
        const string before = "SELECT 1\n\n";
        var tracker = new TextRangeTracker<string>();
        tracker.Set("s", 0, 8);

        Edit(tracker, before, before + "SELECT 2");

        Assert.True(tracker.TryGet("s", out var range));
        Assert.Equal((0, 8), range);
    }

    [Fact]
    public void DeletingTheSeparatorAfterAStatement_KeepsIt()
    {
        var tracker = Track(Script);
        var (_, end) = RangeOf(Script, "SELECT 1");

        Edit(tracker, Script, Script.Remove(end, 1));   // the ';'

        Assert.True(tracker.TryGet("SELECT 1", out var first));
        Assert.Equal((0, end), first);
    }

    [Fact]
    public void StatementAtCaretWithScope_SaysWhenTheStatementIsTheWholeScript()
    {
        Assert.True(ScriptSplitter.StatementAtCaretWithScope("SELECT 1", DbKind.Sqlite, 3)!.Value.IsWholeScript);
        var two = ScriptSplitter.StatementAtCaretWithScope("SELECT 1;\n\nSELECT 2", DbKind.Sqlite, 14)!.Value;
        Assert.False(two.IsWholeScript);
        Assert.Equal("SELECT 2", two.Statement.Text);
        // An UPDATE and its orphan WHERE are one statement: still the whole script.
        Assert.True(ScriptSplitter.StatementAtCaretWithScope("UPDATE t SET a = 1\n\nWHERE id = 2", DbKind.SqlServer, 2)!.Value.IsWholeScript);
        Assert.Null(ScriptSplitter.StatementAtCaretWithScope("  ", DbKind.Sqlite, 0));
    }
}
