using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Tests;

/// <summary>
/// The statement marks of a script tab: the caret cue (what Ctrl+Enter runs), the run marks that follow the edits, the run glyph
/// and a click on a mark.
/// </summary>
public class ScriptMarksTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private const string Two = "SELECT id FROM t;\n\nSELECT name\nFROM t\nWHERE id = 1;";

    private static (int Start, int End) RangeOf(string text, string part)
    {
        var start = text.IndexOf(part, StringComparison.Ordinal);
        return (start, start + part.Length);
    }

    [Fact]
    public async Task CaretCue_IsTheStatementCtrlEnterRuns()
    {
        var tab = await _t.NewTab(Two);
        tab.CaretOffset = Two.IndexOf("FROM t\nWHERE", StringComparison.Ordinal);

        tab.RefreshCaretStatementNow();

        Assert.Equal(RangeOf(Two, "SELECT name\nFROM t\nWHERE id = 1"), tab.CaretStatement);
    }

    [Fact]
    public async Task CaretCue_IsHidden_ForASelection_AndForASingleStatement()
    {
        var tab = await _t.NewTab(Two);
        tab.CaretOffset = 3;
        tab.RefreshCaretStatementNow();
        Assert.NotNull(tab.CaretStatement);

        tab.Selection = (0, 6);
        Assert.Null(tab.CaretStatement);   // at once: the selection is what runs

        tab.Selection = null;
        tab.Text = "SELECT id\nFROM t";
        tab.RefreshCaretStatementNow();
        Assert.Null(tab.CaretStatement);
    }

    [Fact]
    public async Task CaretCue_FollowsTheCaret_AfterTheDelay()
    {
        var tab = await _t.NewTab(Two);
        tab.CaretStatementDelay = TimeSpan.FromMilliseconds(10);

        tab.CaretOffset = Two.Length - 2;

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (tab.CaretStatement is null && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(RangeOf(Two, "SELECT name\nFROM t\nWHERE id = 1"), tab.CaretStatement);
    }

    [Fact]
    public async Task CaretCue_MovesWithAnEditAbove_BeforeItIsComputedAgain()
    {
        var tab = await _t.NewTab(Two);
        tab.CaretStatementDelay = TimeSpan.FromHours(1);   // only the immediate move is seen
        tab.CaretOffset = Two.Length - 2;
        tab.RefreshCaretStatementNow();

        tab.Text = "-- note\n" + Two;

        Assert.Equal(RangeOf(tab.Text, "SELECT name\nFROM t\nWHERE id = 1"), tab.CaretStatement);
    }

    [Fact]
    public async Task RunGlyph_RunsTheStatementOfTheCue()
    {
        var tab = await _t.NewTab(Two);
        tab.CaretOffset = Two.Length - 2;
        tab.RefreshCaretStatementNow();

        await tab.RunCueStatementAsync();

        var result = Assert.Single(tab.Results);
        Assert.Equal("SELECT name\nFROM t\nWHERE id = 1", result.StatementText);
        Assert.Equal("alpha", result.Sets[0].Rows[0][0]);
    }

    [Fact]
    public async Task RunMarks_SayWhatEachStatementGave()
    {
        var tab = await _t.NewTab("SELECT id FROM t;\nSELECT * FROM nope;");
        await tab.RunScriptAsync();

        var marks = tab.RunMarks;

        Assert.Equal(2, marks.Count);
        Assert.False(marks[0].IsError);
        Assert.StartsWith("3 rows · ", marks[0].ToolTip);
        Assert.EndsWith(" ms", marks[0].ToolTip);
        Assert.True(marks[1].IsError);
        Assert.Contains("nope", marks[1].ToolTip);
    }

    [Fact]
    public async Task RunMarks_FollowEditsElsewhere_AndGoWhenTheirStatementIsEdited()
    {
        var tab = await _t.NewTab("SELECT 1;\nSELECT 2;\nSELECT 3;");
        await tab.RunScriptAsync();

        tab.Text = "-- moved\n" + tab.Text;
        tab.Text += "\n-- end";
        var marks = tab.RunMarks;
        Assert.Equal(["SELECT 1", "SELECT 2", "SELECT 3"], marks.Select(m => tab.Text[m.Start..m.End]));

        tab.Text = tab.Text.Replace("SELECT 2", "SELECT 2 + 2");
        Assert.Equal(["SELECT 1", "SELECT 3"], tab.RunMarks.Select(m => tab.Text[m.Start..m.End]));
    }

    [Fact]
    public async Task GoToStatement_FindsItAfterEditsElsewhere()
    {
        var tab = await _t.NewTab("SELECT 1;\nSELECT * FROM nope;");
        await tab.RunScriptAsync();
        (int Start, int End)? revealed = null;
        tab.RevealRequested += (s, e) => revealed = (s, e);

        tab.Text = "-- moved\n" + tab.Text;
        tab.GoToStatement(tab.Results[1]);

        Assert.Equal(RangeOf(tab.Text, "SELECT * FROM nope"), revealed);
    }

    [Fact]
    public async Task ClickOnAMark_BringsItsResultTabToTheFront()
    {
        var tab = await _t.NewTab("SELECT 1;\nSELECT 2;");
        await tab.RunScriptAsync();
        Assert.Same(tab.Results[1], tab.SelectedResultTab);

        tab.SelectMark(tab.RunMarks[0]);

        Assert.Same(tab.Results[0], tab.SelectedResultTab);
        Assert.Same(tab.Results[0], tab.SelectedResult);
    }

    [Fact]
    public async Task ANewRun_ReplacesTheMarks()
    {
        var tab = await _t.NewTab("SELECT 1;\nSELECT 2;");
        await tab.RunScriptAsync();
        tab.CaretOffset = 0;
        tab.Selection = (0, 8);

        await tab.RunStatementAsync();

        var mark = Assert.Single(tab.RunMarks);
        Assert.Equal((0, 8), (mark.Start, mark.End));
    }
}
