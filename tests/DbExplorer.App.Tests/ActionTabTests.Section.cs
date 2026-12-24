using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

public sealed partial class ActionTabTests
{
    private static ActionCard In(string section, ConnectionConfig c, string sql, string label = "Do", string? note = null) =>
        Card(c, sql, label) with { Section = section, Note = note };

    [AvaloniaFact]
    public async Task RunSection_RunsItsStepsOnly_InOrder_WithOneConfirmation()
    {
        var tab = Open(
            In("Prepare", _data, Insert, "Add ten"),
            In("Prepare", _data, "INSERT INTO t VALUES (11, 'eleven')", "Add eleven"),
            In("Prepare", _data, Count, "Count"),
            In("Clean up", _data, "DELETE FROM t WHERE id >= 10", "Remove"));

        await tab.RunSectionCommand.ExecuteAsync(tab.Cards[0]);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.Contains("Prepare", request.Title);
        Assert.Contains("Add eleven", request.Detail);
        Assert.Equal(5, _fx.Scalar(Count));
        Assert.Equal(5L, tab.Cards[2].Results[0].Sets[0].Rows[0][0]);
        Assert.Equal(StepState.Idle, tab.Cards[3].State);
        Assert.False(tab.Cards[0].IsSectionRunning);
    }

    [AvaloniaFact]
    public async Task RunSection_Refused_RunsNothing()
    {
        var tab = Open(In("Prepare", _data, Count), In("Prepare", _data, Insert));
        Dialogs.ConfirmResult = false;

        await tab.RunSectionCommand.ExecuteAsync(tab.Cards[0]);

        Assert.All(tab.Cards, c => Assert.Equal(StepState.Idle, c.State));
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [AvaloniaFact]
    public async Task RunSection_StopsAtTheFirstFailure()
    {
        var tab = Open(In("Verify", _data, "SELECT * FROM missing"), In("Verify", _data, Count));

        await tab.RunSectionCommand.ExecuteAsync(tab.Cards[0]);

        Assert.Equal(StepState.Failed, tab.Cards[0].State);
        Assert.Equal(StepState.Idle, tab.Cards[1].State);
    }

    [AvaloniaFact]
    public async Task RunSection_AsksBeforeAStepWithANote()
    {
        var tab = Open(In("Verify", _data, Count), In("Verify", _data, Count, "Count again", note: "Click Save in the app."));
        Dialogs.ConfirmResult = false;

        await tab.RunSectionCommand.ExecuteAsync(tab.Cards[0]);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.Contains("Count again", request.Title);
        Assert.Contains("Click Save in the app.", request.Message);
        Assert.Equal(StepState.Passed, tab.Cards[0].State);
        Assert.Equal(StepState.Idle, tab.Cards[1].State);
    }

    [AvaloniaFact]
    public async Task RunSection_OnProduction_KeepsTheGuardOfEachStep()
    {
        var tab = Open(In("Prepare", _prod, Insert), In("Prepare", _prod, "INSERT INTO t VALUES (11, 'eleven')"));

        await tab.RunSectionCommand.ExecuteAsync(tab.Cards[0]);

        Assert.Empty(Dialogs.ConfirmRequests);
        Assert.Single(_production.Requests);   // the default fake refuses: the section stops there
        Assert.Equal(3, _fx.Scalar(Count));
    }
}
