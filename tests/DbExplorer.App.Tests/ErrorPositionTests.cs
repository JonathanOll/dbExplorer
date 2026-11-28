using DbExplorer.App.ViewModels;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>Where a failed statement's error is: its place in the script, the title, the card's lines and "Go to error".</summary>
public class ErrorPositionTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    [Fact]
    public async Task AFailedStatement_KnowsTheTokenItFailedOn()
    {
        var tab = await _t.NewTab("SELECT 1;\n\nSELECT id,\n  nme FROM (SELECT 1 AS id);");

        await tab.RunScriptAsync();

        var failed = tab.Results[1];
        Assert.True(failed.HasErrorPosition);
        Assert.Equal("nme", tab.Text[failed.ErrorStart!.Value..failed.ErrorEnd!.Value]);
        Assert.Equal((4, 3), failed.ErrorLineColumn);
        Assert.Equal("line 4, col 3", failed.LocationText);
        Assert.Equal("Statement 2 failed · line 4, col 3", failed.ErrorTitle);
        Assert.Equal("Statement 2 failed", failed.FailureTitle);
    }

    [Fact]
    public async Task GoToError_SelectsTheToken()
    {
        var tab = await _t.NewTab("SELECT 1;\nSELECT * FROM nope;");
        await tab.RunScriptAsync();
        (int Start, int End)? revealed = null;
        tab.RevealRequested += (s, e) => revealed = (s, e);

        tab.GoToError(tab.Results[1]);

        var at = tab.Text.IndexOf("nope", StringComparison.Ordinal);
        Assert.Equal((at, at + 4), revealed);
    }

    [Fact]
    public async Task GoToError_SaysSo_WhenTheScriptWasEditedSinceTheRun()
    {
        var tab = await _t.NewTab("SELECT * FROM nope;");
        await tab.RunScriptAsync();
        var raised = false;
        tab.RevealRequested += (_, _) => raised = true;

        tab.Text = "-- moved\n" + tab.Text;
        tab.GoToError(tab.Results[0]);

        Assert.False(raised);
        Assert.Contains("changed since this run", _t.Status.Message);
    }

    [Fact]
    public void GoToError_WithoutAPosition_SelectsTheStatement()
    {
        const string script = "SELECT 1/0";
        var result = Result(script, "Division by zero", null);
        result.Locate(script);

        Assert.False(result.HasErrorPosition);
        Assert.Equal("line 1", result.LocationText);
        Assert.Equal("Statement 1 failed · line 1", result.ErrorTitle);
        var line = Assert.Single(result.ErrorPreview);
        Assert.False(line.IsError);
        Assert.Equal("SELECT 1/0", line.Before);
    }

    [Fact]
    public void Preview_ShowsTwoLinesAroundTheError_WithTheTokenSplitOut()
    {
        const string script = "-- a\nSELECT\n  a,\n  b,\n\tbad,\n  c,\n  d,\n  e\nFROM t";
        var at = script.IndexOf("bad", StringComparison.Ordinal);
        var lines = ErrorPreview.Build(script, 5, script.Length, at, at + 3);

        Assert.Equal(["3", "4", "5", "6", "7"], lines.Select(l => l.Number));
        var error = Assert.Single(lines, l => l.IsError);
        Assert.Equal(("5", "    ", "bad", ","), (error.Number, error.Before, error.Token, error.After));
    }

    [Fact]
    public void Preview_WithoutAPosition_ShowsTheFirstLines_AndSkipsTrailingBlankLines()
    {
        const string script = "SELECT\n1\n\n\n";
        var lines = ErrorPreview.Build(script, 0, script.Length, null, null);
        Assert.Equal(["1", "2"], lines.Select(l => l.Number));
    }

    [Fact]
    public void LineColumn_IsOneBased() =>
        Assert.Equal((2, 3), ErrorPreview.LineColumn("ab\r\ncdef", 6));

    [Fact]
    public void ABlockedStatement_HasNoPreviewNorPosition()
    {
        const string script = "DELETE FROM t";
        var result = Result(script, StatementResultViewModel.RefusedPrefix + " read-only", new ErrorSpan(0, 6));
        result.Locate(script);
        Assert.Empty(result.ErrorPreview);
        Assert.StartsWith("Blocked", result.ErrorTitle);
    }

    private static StatementResultViewModel Result(string script, string error, ErrorSpan? at) =>
        new(1, new StatementResult(new ScriptStatement(script, 0, script.Length), [], null, TimeSpan.FromMilliseconds(3), error, ErrorAt: at), 1000);
}
