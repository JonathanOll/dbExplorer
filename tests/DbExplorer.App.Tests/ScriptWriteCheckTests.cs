using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>
/// The check before a run: an UPDATE or DELETE without WHERE waits for "Run anyway" in a band over the editor. "Don't run"
/// is the safe default; a read-only connection and an estimated plan are never asked.
/// </summary>
public class ScriptWriteCheckTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private long Rows() => _t.Scalar("SELECT count(*) FROM t");

    // Starts the run and lets it reach the question.
    private static async Task<Task> Start(Func<Task> run)
    {
        var running = run();
        for (var i = 0; i < 50 && !running.IsCompleted; i++) await Task.Delay(10);
        return running;
    }

    [Fact]
    public async Task ADeleteWithoutWhere_Asks_AndDontRunRunsNothing()
    {
        var tab = await _t.NewTab("SELECT 1;\nDELETE FROM t");

        var running = await Start(tab.RunScriptAsync);

        Assert.True(tab.HasWriteCheck);
        Assert.Equal("This DELETE has no WHERE: it affects every row. Run anyway?", tab.WriteCheckText);
        Assert.Equal("Line 2: DELETE FROM t", tab.WriteCheckDetail);
        Assert.False(tab.IsRunning);

        tab.CancelWriteCheckCommand.Execute(null);
        await running;

        Assert.False(tab.HasWriteCheck);
        Assert.Empty(tab.Results);   // not even the SELECT ran
        Assert.Equal(3, Rows());
    }

    [Fact]
    public async Task RunAnyway_Runs()
    {
        var tab = await _t.NewTab("UPDATE t SET name = 'x'");

        var running = await Start(tab.RunScriptAsync);
        tab.RunWriteAnywayCommand.Execute(null);
        await running;

        Assert.Null(Assert.Single(tab.Results).Error);
        Assert.Equal(3, _t.Scalar("SELECT count(*) FROM t WHERE name = 'x'"));
    }

    [Fact]
    public async Task DontAskAgain_StopsAskingInThisTabOnly()
    {
        var tab = await _t.NewTab("UPDATE t SET name = 'x'");
        var running = await Start(tab.RunStatementAsync);
        tab.RunWriteAndStopAskingCommand.Execute(null);
        await running;

        await tab.RunStatementAsync();   // no question this time
        Assert.False(tab.HasWriteCheck);
        Assert.Single(tab.Results);

        var other = await _t.NewTab("DELETE FROM t");
        var otherRun = await Start(other.RunScriptAsync);
        Assert.True(other.HasWriteCheck);
        other.CancelWriteCheckCommand.Execute(null);
        await otherRun;
    }

    [Fact]
    public async Task SeveralStatements_AreCountedInOneQuestion()
    {
        var tab = await _t.NewTab("UPDATE t SET name = 'x';\nDELETE FROM big;\nDELETE FROM t WHERE id = 1");

        var running = await Start(tab.RunScriptAsync);

        Assert.Equal("2 statements (UPDATE, DELETE) have no WHERE: each affects every row. Run anyway?", tab.WriteCheckText);
        tab.Cancel();   // Stop answers "don't run" too
        await running;
        Assert.Empty(tab.Results);
    }

    [Fact]
    public async Task StatementsWithWhere_RunWithoutAQuestion()
    {
        var tab = await _t.NewTab("DELETE FROM t WHERE id = 1; SELECT 'DELETE FROM t'");

        await tab.RunScriptAsync();

        Assert.False(tab.HasWriteCheck);
        Assert.Equal(2, Rows());
    }

    [Fact]
    public async Task AReadOnlyConnection_IsNotAsked_TheGuardRefuses()
    {
        using var ro = new ScriptTabFixture(readOnly: true);
        var tab = await ro.NewTab("DELETE FROM t");

        await tab.RunScriptAsync();

        Assert.False(tab.HasWriteCheck);
        Assert.Contains("read-only", Assert.Single(tab.Results).Error);
    }

    [Fact]
    public async Task AnEstimatedPlan_IsNotAsked()
    {
        var tab = await _t.NewTab("DELETE FROM t");

        await tab.ShowEstimatedPlanAsync();

        Assert.False(tab.HasWriteCheck);
        Assert.Equal(3, Rows());
    }

    [AvaloniaFact]
    public async Task TheBand_FocusesDontRun_AndEscAnswersIt()
    {
        var tab = await _t.NewTab("DELETE FROM t");
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();

        var running = tab.RunScriptAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.FindControl<Border>("WriteCheckBand")!.IsVisible);
        var safe = view.FindControl<Button>("WriteCheckSafe")!;
        Assert.True(safe.IsFocused);
        Assert.Contains("accent", safe.Classes);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await running;

        Assert.False(tab.HasWriteCheck);
        Assert.Equal(3, Rows());
        window.Close();
    }
}
