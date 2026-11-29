using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>
/// A run whose statements have parameters asks for their values in a band over the editor, pre-filled with the tab's last
/// ones; Esc runs nothing; NULL is a value of its own; "Parameters…" edits the remembered values without running.
/// </summary>
public class ScriptParameterPromptTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private static async Task<Task> Start(Func<Task> run)
    {
        var running = run();
        for (var i = 0; i < 50 && !running.IsCompleted; i++) await Task.Delay(10);
        return running;
    }

    private static object? Cell(StatementResultViewModel r) => r.Sets[0].Rows[0][0];

    [Fact]
    public async Task ARunWithParameters_Asks_ThenBindsTheValues()
    {
        var tab = await _t.NewTab("SELECT name FROM t WHERE id = :id");

        var running = await Start(tab.RunScriptAsync);
        Assert.True(tab.HasParameterPrompt);
        Assert.False(tab.IsRunning);
        var input = Assert.Single(tab.ParameterInputs);
        Assert.Equal(":id", input.Name);

        input.Text = "3";
        tab.AcceptParametersCommand.Execute(null);
        await running;

        Assert.False(tab.HasParameterPrompt);
        Assert.Equal("gamma", Cell(Assert.Single(tab.Results)));
        Assert.Equal(new ParameterValue("3"), tab.RememberedParameters[":id"]);
    }

    [Fact]
    public async Task TheValues_AreRememberedAndPrefilled()
    {
        var tab = await _t.NewTab("SELECT name FROM t WHERE id = ?");
        var running = await Start(tab.RunScriptAsync);
        tab.ParameterInputs[0].Text = "1";
        tab.ParameterInputs[0].SelectedType = ParameterInputViewModel.Types.Single(o => o.Type == ParameterType.Integer);
        tab.AcceptParametersCommand.Execute(null);
        await running;

        running = await Start(tab.RunScriptAsync);
        var input = Assert.Single(tab.ParameterInputs);
        Assert.Equal("1", input.Text);
        Assert.Equal(ParameterType.Integer, input.SelectedType.Type);
        tab.AcceptParametersCommand.Execute(null);
        await running;
        Assert.Equal("alpha", Cell(Assert.Single(tab.Results)));
    }

    [Fact]
    public async Task Cancel_RunsNothing_AndKeepsTheRememberedValues()
    {
        var tab = await _t.NewTab("DELETE FROM t WHERE id = @id");
        var running = await Start(tab.RunScriptAsync);
        tab.ParameterInputs[0].Text = "1";
        tab.CancelParametersCommand.Execute(null);
        await running;

        Assert.False(tab.HasParameterPrompt);
        Assert.Empty(tab.Results);
        Assert.Empty(tab.RememberedParameters);
        Assert.Equal(3, _t.Scalar("SELECT count(*) FROM t"));
    }

    [Fact]
    public async Task Null_IsSentAsNull()
    {
        var tab = await _t.NewTab("SELECT count(*) FROM t WHERE name IS $n");
        var running = await Start(tab.RunScriptAsync);
        tab.ParameterInputs[0].IsNull = true;
        Assert.False(tab.ParameterInputs[0].IsValueEnabled);
        tab.AcceptParametersCommand.Execute(null);
        await running;

        Assert.Equal(1L, Cell(Assert.Single(tab.Results)));   // the row with no name
        Assert.Equal(ParameterType.Null, tab.RememberedParameters["$n"].Type);
    }

    [Fact]
    public async Task AWrongValue_KeepsTheBandOpen_WithItsReason()
    {
        var tab = await _t.NewTab("SELECT :a");
        var running = await Start(tab.RunScriptAsync);
        var input = tab.ParameterInputs[0];
        input.Text = "abc";
        input.SelectedType = ParameterInputViewModel.Types.Single(o => o.Type == ParameterType.Integer);
        tab.AcceptParametersCommand.Execute(null);

        Assert.True(tab.HasParameterPrompt);
        Assert.NotNull(input.Error);
        input.Text = "7";   // typing clears the error
        Assert.Null(input.Error);
        tab.AcceptParametersCommand.Execute(null);
        await running;
        Assert.Equal(7L, Cell(Assert.Single(tab.Results)));
    }

    [Fact]
    public async Task NoParameters_NoQuestion_AndStringsAreNotParameters()
    {
        var tab = await _t.NewTab("SELECT ':a', '@b' -- ?\n");
        await tab.RunScriptAsync();

        Assert.False(tab.HasParameterPrompt);
        Assert.Null(Assert.Single(tab.Results).Error);
    }

    [Fact]
    public async Task TheNoWhereCheck_ComesFirst()
    {
        var tab = await _t.NewTab("UPDATE t SET name = :n");
        var running = await Start(tab.RunScriptAsync);

        Assert.True(tab.HasWriteCheck);
        Assert.False(tab.HasParameterPrompt);
        tab.CancelWriteCheckCommand.Execute(null);
        await running;
        Assert.False(tab.HasParameterPrompt);
    }

    [Fact]
    public async Task EditParameters_SavesWithoutRunning()
    {
        var tab = await _t.NewTab("SELECT name FROM t WHERE id = :id;\nSELECT :id + :k");
        var editing = await Start(tab.EditParametersAsync);

        Assert.True(tab.ParameterPromptIsEdit);
        Assert.Equal("Save", tab.ParameterPromptAction);
        Assert.Equal([":id", ":k"], tab.ParameterInputs.Select(i => i.Name));
        tab.ParameterInputs[0].Text = "2";
        tab.ParameterInputs[1].Text = "5";
        tab.AcceptParametersCommand.Execute(null);
        await editing;

        Assert.Empty(tab.Results);
        Assert.Equal("2", tab.RememberedParameters[":id"].Text);
        Assert.Equal("5", tab.RememberedParameters[":k"].Text);
    }

    [AvaloniaFact]
    public async Task TheBand_FocusesTheFirstValue_EnterRuns_EscCancels()
    {
        var tab = await _t.NewTab("SELECT name FROM t WHERE id = :id");
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();

        var running = tab.RunScriptAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.FindControl<Border>("ParameterBand")!.IsVisible);
        var box = view.FindControl<ItemsControl>("ParameterRows")!.GetVisualDescendants().OfType<TextBox>().Single(b => b.Classes.Contains("paramValue"));
        Assert.True(box.IsFocused);

        window.KeyTextInput("2");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await running;
        Assert.Null(Assert.Single(tab.Results).Error);
        Assert.Equal("2",tab.RememberedParameters[":id"].Text);

        running = tab.RunScriptAsync();
        Dispatcher.UIThread.RunJobs();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        await running;
        Assert.False(tab.HasParameterPrompt);
        window.Close();
    }
}
