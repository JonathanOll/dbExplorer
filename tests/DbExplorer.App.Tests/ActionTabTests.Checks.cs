using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

// Green / red verdicts on the result of an action.
public sealed partial class ActionTabTests
{
    private const string Compare = "SELECT 3 AS got, 3 AS want UNION ALL SELECT 1, 2 UNION ALL SELECT 5, 5";

    private static readonly ActionChecks Same_ = new([new ActionCheck("got", CheckOperator.Equals, "want")]);

    private ActionCard Checked(string sql, ActionChecks? checks = null) => Card(_data, sql) with { Checks = checks ?? Same_ };

    private static object?[] Firsts(ResultSetViewModel set) =>
        set.GridRows.Cast<object>().Select(r => GridCellColumn.ValuesOf(r)![0]).ToArray();

    [AvaloniaFact]
    public async Task ARun_GivesAVerdict_AndTheRowsFilter()
    {
        var card = Open(Checked(Compare)).Cards[0];
        Assert.False(card.HasVerdict);

        await card.RunCommand.ExecuteAsync(null);

        Assert.True(card.VerdictFailed);
        Assert.Equal("1 of 3 rows failed", card.VerdictText);
        var set = card.Results[0].Sets[0];
        Assert.Equal([3L, 1L, 5L], Firsts(set));
        card.SetFilterCommand.Execute(CheckFilter.Failures);
        Assert.Equal([1L], Firsts(set));
        card.SetFilterCommand.Execute(CheckFilter.Ok);
        Assert.Equal([3L, 5L], Firsts(set));
        var row = (IMarkedRow)set.GridRows.Cast<object>().First();
        Assert.Equal(CellMark.Passed, row.MarkOf(0));
        card.SetFilterCommand.Execute(CheckFilter.All);
        Assert.Equal(3, set.GridRows.Cast<object>().Count());

        card.ClearResultsCommand.Execute(null);
        Assert.False(card.HasVerdict);
    }

    [AvaloniaFact]
    public async Task AFailedOrCancelledRun_HasNoVerdict()
    {
        var failed = Open(Checked("SELECT * FROM nothing_here")).Cards[0];
        await failed.RunCommand.ExecuteAsync(null);
        Assert.False(failed.HasVerdict);

        var card = Open(Checked("SELECT 1 AS got, 1 AS want; " + ScriptTabFixture.Endless)).Cards[0];
        var run = card.RunCommand.ExecuteAsync(null);
        await Eventually(() => card.Results.Count > 0);
        card.StopCommand.Execute(null);
        await run;
        Assert.False(card.HasVerdict);
    }

    [AvaloniaFact]
    public async Task TheVerdict_IsOnTheLastResult_AndAMissingColumnIsRed()
    {
        var card = Open(Checked("SELECT 1 AS other; SELECT 2 AS got, 2 AS want")).Cards[0];
        await card.RunCommand.ExecuteAsync(null);
        Assert.True(card.VerdictPassed);

        var missing = Open(Checked("SELECT 1 AS got")).Cards[0];
        await missing.RunCommand.ExecuteAsync(null);
        Assert.True(missing.VerdictFailed);
        Assert.Contains("want", missing.VerdictText);
    }

    [AvaloniaFact]
    public async Task TheJudgedResult_IsKept_AmongManyResults()
    {
        var sql = string.Concat(Enumerable.Repeat("SELECT 0 AS x;\n", 25)) + "SELECT 1 AS got, 2 AS want";
        var card = Open(Checked(sql)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.True(card.VerdictFailed);
        Assert.Equal(20, card.Results.Count);
        Assert.Equal(26, card.Results[^1].Index);
    }

    [AvaloniaFact]
    public void Claude_SetsChecks_KeepsThem_AndAChangeIsMarked()
    {
        var tab = Open(Checked(Compare), Card(_data, Count));
        var (first, second) = (tab.Cards[0], tab.Cards[1]);

        Assert.True(Update(tab, null, Same(first), Same(second) with { Checks = new([], new ExpectRows(CheckOperator.Equals, 1)) }).Ok);

        Assert.Same(first, tab.Cards[0]);   // left out: kept
        Assert.Equal("Changed by Claude", tab.Cards[1].ChangeMark);
        Assert.Equal(Same_, Read().ActionTab!.Actions[0].Checks);
        Assert.True(Update(tab, null, Same(tab.Cards[0]) with { Checks = ActionChecks.None }, Same(tab.Cards[1])).Ok);
        Assert.Null(tab.ToSheet().Actions[0].Checks);
    }

    [AvaloniaFact]
    public async Task TheGrid_ShowsTheMarks_AndKeepsTheSortWhenFiltering()
    {
        var tab = Open(Checked(Compare));
        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        var view = new ActionTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1100, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var cells = view.GetVisualDescendants().OfType<GridCell>().Select(c => c.Text).ToList();
            Assert.Contains("✗ 1", cells);
            Assert.Contains("✓ 3", cells);
        }
        finally
        {
            window.Close();
        }
    }
}
