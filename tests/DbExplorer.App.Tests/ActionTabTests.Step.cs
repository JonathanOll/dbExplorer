using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Tests;

public sealed partial class ActionTabTests
{
    private ScriptTabViewModel OpenStep(ActionTabViewModel tab, int index = 0)
    {
        tab.Cards[index].OpenInScriptCommand.Execute(null);
        return Assert.IsType<ScriptTabViewModel>(_main.ActiveTab);
    }

    [AvaloniaFact]
    public async Task StepScript_Untouched_ClosesWithoutAsking()
    {
        var script = OpenStep(Open(Card(_data, Count, "Count")));

        Assert.False(script.IsDirty);
        Assert.False(script.NeedsCloseConfirmation);
        Assert.True(await script.ConfirmCloseAsync());
    }

    [AvaloniaFact]
    public async Task StepScript_Saved_ChangesTheStep()
    {
        var tab = Open(Card(_data, Count, "Count"));
        var script = OpenStep(tab);
        script.Text = Insert;

        await script.SaveAsync();

        Assert.Equal(Insert, tab.Cards[0].Sql);
        Assert.Equal(Insert, tab.ToSheet().Actions[0].Sql);
        Assert.True(tab.Cards[0].Writes);
        Assert.False(script.IsDirty);
        Assert.Null(script.FilePath);
    }

    [AvaloniaFact]
    public async Task StepScript_DoesNotOverwriteAStepChangedMeanwhile()
    {
        var tab = Open(Card(_data, Count, "Count"));
        var first = OpenStep(tab);
        _main.ActiveTab = tab;
        var second = OpenStep(tab);
        second.Text = Insert;
        await second.SaveAsync();
        first.Text = "SELECT 1";

        await first.SaveAsync();

        Assert.Equal(Insert, tab.Cards[0].Sql);
        Assert.True(first.IsDirty);
    }
}
