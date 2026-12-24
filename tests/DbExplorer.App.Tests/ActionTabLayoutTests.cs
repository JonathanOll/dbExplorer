using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>The steps of an action tab: order, folded SQL, the file, and moving them.</summary>
public sealed partial class ActionTabLayoutTests : IDisposable
{
    private readonly ScriptTabFixture _fx = new();
    private readonly MainViewModel _main;
    private readonly ConnectionConfig _data;
    private readonly FakeEditDialogs _edits = new();

    private const string Count = "SELECT COUNT(*) AS n FROM t";

    public ActionTabLayoutTests()
    {
        _data = TreeFixture.Conn("data", database: _fx.DbFile);
        var config = AppConfig.Empty();
        config.Connections.Add(_data);
        config.Claude = new ClaudeSettings { Enabled = true, Connections = { [_data.Id] = ClaudeAccess.Schema } };
        var tree = _fx.Fx.CreateTree(config);
        _main = new MainViewModel(tree, _fx.Status);
        _main.UseScriptTabs(_fx.Files, _fx.Store, _edits);
        _edits.OnSaveScript = d =>
        {
            d.ChooseAnotherLocation();
            return true;
        };
    }

    public void Dispose()
    {
        foreach (var tab in _main.Tabs.OfType<ActionTabViewModel>()) tab.CancelRuns();
        foreach (var session in _fx.Fx.Sessions.Open) _fx.Fx.Sessions.Close(session.Config.Id);
        _fx.Fx.Dispose();
    }

    private ActionCard Card(string label, string sql = Count) => new(label, null, _data.Id, _data.Name, sql);

    private ActionTabViewModel Open(params string[] labels) =>
        _main.OpenActionSheet(new ActionSheet("Demo", labels.Select(l => Card(l)).ToList()), null)!;

    private static string Order(ActionTabViewModel tab) => string.Concat(tab.Cards.Select(c => c.Label));

    private async Task<ActionTabViewModel> Saved(params string[] labels)
    {
        var tab = Open(labels);
        _fx.Files.SavePath = _fx.TempFile("tiles.dbxactions");
        await tab.SaveCommand.ExecuteAsync(null);
        return tab;
    }

    [Fact]
    public async Task Move_ReordersTheSteps_AndKeepsResultsAndRuns()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x", [Card("a"), Card("b", ScriptTabFixture.Endless), Card("c")]), null)!;
        var (a, b) = (tab.Cards[0], tab.Cards[1]);
        await a.RunCommand.ExecuteAsync(null);
        var run = b.RunCommand.ExecuteAsync(null);

        tab.Move(a, 2);
        tab.MoveBy(b, 1);
        tab.Move(b, 99);

        Assert.Equal("cab", Order(tab));
        Assert.Single(a.Results);
        Assert.True(b.IsRunning);
        b.StopCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Sql_IsFolded_AndOneCommandShowsOrHidesAll()
    {
        var tab = Open("a", "b");
        Assert.All(tab.Cards, c => Assert.False(c.IsSqlVisible));
        tab.Cards[0].ToggleSqlCommand.Execute(null);
        Assert.Equal("Show all SQL", tab.SqlToggleText);

        tab.ToggleAllSqlCommand.Execute(null);
        Assert.All(tab.Cards, c => Assert.True(c.IsSqlVisible));
        Assert.Equal("Hide all SQL", tab.SqlToggleText);
        tab.ToggleAllSqlCommand.Execute(null);
        Assert.All(tab.Cards, c => Assert.False(c.IsSqlVisible));
    }

    [Fact]
    public void OnlyOneStepIsEnlarged_AndItIsNotALayoutChange()
    {
        var tab = Open("a", "b");
        tab.Cards[0].ToggleEnlargedCommand.Execute(null);
        tab.Cards[1].ToggleEnlargedCommand.Execute(null);
        Assert.Same(tab.Cards[1], tab.Enlarged);
        Assert.False(tab.Cards[0].IsEnlarged);
        tab.RestoreSteps();
        Assert.Null(tab.Enlarged);
        Assert.False(tab.IsLayoutDirty);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("height")]
    [InlineData("sql")]
    public async Task ASavedTab_IsDirtyWhenItsLayoutChanges(string change)
    {
        var tab = await Saved("a", "b");
        Assert.False(tab.HasUnsavedWork);
        var raised = new List<string?>();
        tab.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Action Change(bool undo) => change switch
        {
            "move" => () => tab.Move(tab.Cards[0], 1),
            "height" => () => tab.Cards[0].StepHeight = undo ? null : 300,
            _ => () => tab.Cards[0].IsSqlVisible = !undo,
        };

        Change(false)();
        Assert.True(tab.HasUnsavedWork);
        Assert.True(tab.NeedsCloseConfirmation);
        Assert.False(tab.NeedsExitConfirmation);   // the autosave keeps it
        Assert.Contains(nameof(TabViewModel.HasUnsavedWork), raised);

        Change(true)();   // back as in the file
        Assert.False(tab.HasUnsavedWork);
    }

    [Fact]
    public async Task Saving_WritesTheLayout_AndReopeningShowsIt()
    {
        var tab = await Saved("a", "b", "c");
        tab.Move(tab.Cards[2], 0);
        tab.Cards[1].IsSqlVisible = true;

        await tab.SaveCommand.ExecuteAsync(null);

        Assert.False(tab.HasUnsavedWork);
        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        Assert.Equal(0, _edits.AskCount);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal("cab", Order(again));
        Assert.True(again.Cards[1].IsSqlVisible);
        Assert.False(again.HasUnsavedWork);
    }

    [Fact]
    public async Task AFileWithoutLayout_OpensClean()
    {
        var path = _fx.TempFile("old.dbxactions");
        File.WriteAllText(path, """{"version":1,"title":"old","actions":[{"label":"a","connectionName":"data","sql":"select 1"}]}""");

        await _main.OpenScriptPathAsync(path);

        var tab = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.False(tab.HasUnsavedWork);
    }

    [Fact]
    public async Task ClosingAsks_QuittingDoesNot_WithAChangedLayout()
    {
        var tab = await Saved("a", "b");
        var written = File.ReadAllText(tab.FilePath!);
        tab.Move(tab.Cards[0], 1);

        await _main.CloseTabCommand.ExecuteAsync(tab);   // Cancel
        Assert.Contains(tab, _main.Tabs);
        Assert.Contains("has changed", _edits.LastAskMessage);
        var asked = _edits.AskCount;
        Assert.True(await _main.ConfirmExitAsync());
        Assert.Equal(asked, _edits.AskCount);

        Assert.Equal(written, File.ReadAllText(tab.FilePath!));

        _edits.Choice = SaveChoice.Save;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        Assert.Empty(_main.Tabs);
        Assert.NotEqual(written, File.ReadAllText(_fx.TempFile("tiles.dbxactions")));
    }

    [Theory]
    [InlineData(Count, ActionRisk.Read)]
    [InlineData("INSERT INTO t VALUES (9, 'x')", ActionRisk.Write)]
    [InlineData("DELETE FROM t WHERE id = 9", ActionRisk.Destructive)]
    public void Risk_MarksTheTilesThatChangeData(string sql, ActionRisk expected) =>
        Assert.Equal(expected, _main.OpenActionSheet(new ActionSheet("x", [Card("a", sql)]), null)!.Cards[0].Risk);

    [Fact]
    public async Task ClearingTheResult_EmptiesTheTile_ARunUnfoldsIt()
    {
        var card = Open("a").Cards[0];
        await card.RunCommand.ExecuteAsync(null);
        card.ToggleResultsCommand.Execute(null);
        Assert.False(card.ShowsResults);
        await card.RunCommand.ExecuteAsync(null);
        Assert.True(card.ShowsResults);

        card.ClearResultsCommand.Execute(null);
        Assert.False(card.HasFooter);
        Assert.Empty(card.Results);
    }

    // ---- presentation ----

    [Fact]
    public void ClaudeRequest_SetsThePresentation_AndAnUnknownIconIsRefused()
    {
        ClaudeAppReply Ask(string? icon) => _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenActions, Title: "t",
            Actions: [new ClaudeAction(_data.Id, "a", null, Count) { Section = "Prepare", Icon = "add", Note = "log in" }])
            { Description = "intro", Icon = icon });

        Assert.True(Ask("money").Ok);
        var tab = (ActionTabViewModel)_main.ActiveTab!;
        Assert.Equal(("intro", "money", "IconMoney"), (tab.Description, tab.Icon, tab.IconKey));
        var card = tab.Cards[0];
        Assert.Equal(("Prepare", "log in", "IconAdd", "Prepare"), (card.Section, card.Note, card.IconKey, card.SectionHeading));
        Assert.False(_main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenActions,
            Actions: [new ClaudeAction(_data.Id, "a", null, Count) { Icon = "unicorn" }])).Ok);
        Assert.Single(_main.Tabs);
    }

    [Fact]
    public void AnUpdate_KeepsWhatItLeavesOut_RemovesWhatItEmpties_AndUndoPutsItBack()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("t", [Card("a") with { Section = "S", Icon = "user", Note = "n" }])
            { Description = "intro", Icon = "money" }, null)!;
        var card = tab.Cards[0];
        ClaudeAppReply Update(string? description, ClaudeAction action) => _main.HandleClaudeRequest(
            new ClaudeAppRequest(ClaudeAppRequest.UpdateActions, Actions: [action], TabId: tab.Id) { Description = description });
        var same = new ClaudeAction(_data.Id, "a", null, null, card.Id);

        Assert.True(Update(null, same).Ok);
        Assert.Same(card, tab.Cards[0]);
        Assert.Equal("intro", tab.Description);
        Assert.False(tab.CanUndoClaude);

        Assert.True(Update("", same with { Section = "", Icon = "", Note = "" }).Ok);
        var changed = tab.Cards[0];
        Assert.Null(tab.Description);
        Assert.Equal((null, null, "IconSearch"), (changed.Section, changed.Note, changed.IconKey));
        Assert.Equal("money", tab.Icon);

        tab.UndoClaudeChangesCommand.Execute(null);
        Assert.Equal("intro", tab.Description);
        Assert.Same(card, tab.Cards[0]);
    }

    [Fact]
    public async Task TheHeader_IsDirtyWhenClaudeChangesIt_AndSaved()
    {
        var tab = await Saved("a");
        Assert.True(_main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.UpdateActions,
            Actions: [new ClaudeAction(_data.Id, "a", null, null, tab.Cards[0].Id)], TabId: tab.Id) { Description = "why" }).Ok);
        Assert.True(tab.HasUnsavedWork);

        await tab.SaveCommand.ExecuteAsync(null);

        Assert.False(tab.HasUnsavedWork);
        Assert.Contains("\"description\": \"why\"", File.ReadAllText(tab.FilePath!));
    }

    [Theory]
    [InlineData(Count, "IconSearch")]
    [InlineData("INSERT INTO t VALUES (9, 'x')", "IconEdit")]
    [InlineData("DELETE FROM t WHERE id = 9", "IconDelete")]
    public void WithoutAnIcon_TheStepTakesOneFromWhatItDoes(string sql, string expected)
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x",
            [Card("a", sql), Card("b", sql) with { Checks = new([], new ExpectRows(CheckOperator.Equals, 1)) }]), null)!;
        Assert.Equal([expected, "IconTick"], tab.Cards.Select(c => c.IconKey));
    }

    [Fact]
    public void Sections_HeadTheFirstOfTheirRun_AndTheLineStopsBetweenThem()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x",
            [Card("a") with { Section = "One" }, Card("b") with { Section = "One" }, Card("c") with { Section = "Two" }]), null)!;

        Assert.Equal(["One", null, "Two"], tab.Cards.Select(c => c.SectionHeading));
        Assert.Equal([true, false, false], tab.Cards.Select(c => c.ConnectsToNext));
        Assert.Equal([false, true, false], tab.Cards.Select(c => c.ConnectsFromPrevious));

        tab.Move(tab.Cards[2], 0);
        Assert.Equal([1, 2, 3], tab.Cards.Select(c => c.StepNumber));
        Assert.Equal(["Two", "One", null], tab.Cards.Select(c => c.SectionHeading));
    }

    [Fact]
    public async Task TheMarkersAndTheSummary_FollowTheRuns()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x",
            [Card("a"), Card("b", "SELECT * FROM nowhere"), Card("c")]), null)!;
        Assert.Equal("3 steps", tab.RunSummary);
        Assert.All(tab.Cards, c => Assert.Equal(StepState.Idle, c.State));
        var raised = new List<string?>();
        tab.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        await tab.Cards[1].RunCommand.ExecuteAsync(null);

        Assert.Equal([StepState.Passed, StepState.Failed, StepState.Idle], tab.Cards.Select(c => c.State));
        Assert.Equal("2 of 3 run · 1 failed", tab.RunSummary);
        Assert.Contains(nameof(tab.RunSummary), raised);
        Assert.Equal("Step 1, a: done", tab.Cards[0].StateTip);
        Assert.False(tab.Cards[1].ShowsStatusLine);   // the failed statement says it below

        tab.Cards[1].ClearResultsCommand.Execute(null);
        Assert.Equal(StepState.Idle, tab.Cards[1].State);
        Assert.Equal("1 of 3 run", tab.RunSummary);
    }

    [Fact]
    public void Connections_AreNamedOnTheSteps_OnlyWhenThereAreSeveral_SafetyAlways()
    {
        var one = Open("a", "b");
        Assert.Single(one.Connections);
        Assert.All(one.Cards, c => Assert.False(c.ShowsConnection));

        var prod = TreeFixture.Conn("live", database: _fx.DbFile) with { Environment = DbEnvironment.Production };
        _main.Tree.Config.Connections.Add(prod);
        var alone = _main.OpenActionSheet(new ActionSheet("x", [new("p", null, prod.Id, prod.Name, Count)]), null)!;
        Assert.True(alone.Cards[0].ShowsSafety);

        var two = _main.OpenActionSheet(new ActionSheet("y", [Card("a"), new("p", null, prod.Id, prod.Name, Count)]), null)!;
        Assert.Equal(["data", "live"], two.Connections.Select(c => c.Name));
        Assert.All(two.Cards, c => Assert.True(c.ShowsConnection));
    }

    [Fact]
    public void Drop_FindsThePlaceAmongTheSteps()
    {
        Rect[] steps = [new(0, 0, 800, 100), new(0, 100, 800, 100), new(0, 200, 800, 200)];

        Assert.Equal(2, StepDrop.Find(steps, 0, 390, 48)!.Index);
        Assert.Equal(0, StepDrop.Find(steps, 2, 10, 48)!.Index);
        Assert.Null(StepDrop.Find(steps, 1, 130, 48));   // where it already is
        var between = StepDrop.Find(steps, 0, 260, 48)!;
        Assert.Equal(1, between.Index);
        Assert.Equal(48, between.Line.X);
        Assert.InRange(between.Line.Y, 185, 200);
    }

    // ---- the view ----

    private static (ActionTabView View, Window Window) Show(ActionTabViewModel tab)
    {
        var view = new ActionTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1100, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (view, window);
    }

    private static List<ActionStepView> Steps(ActionTabView view) => view.GetVisualDescendants().OfType<ActionStepView>().ToList();

    private static Point Header(ActionStepView step, Window window)
    {
        var header = step.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "Header");
        return header.TranslatePoint(new Point(40, header.Bounds.Height / 2), window)!.Value;
    }

    [AvaloniaFact]
    public void AltArrows_MoveTheFocusedStep_KeepingItsControlAndTheFocus()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var first = Steps(view)[0];
            first.Focus(NavigationMethod.Tab);

            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("bac", Order(tab));
            Assert.Same(first, Steps(view)[1]);
            Assert.True(first.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DraggingAHeader_MovesTheStep_AndEscapeCancels()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var tiles = Steps(view);
            var from = Header(tiles[0], window);
            var to = Header(tiles[2], window) + new Point(200, 40);

            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Assert.True(view.FindControl<Border>("DropLine")!.IsVisible);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(to, MouseButton.Left);
            Assert.Equal("abc", Order(tab));
            Assert.False(view.FindControl<Border>("DropLine")!.IsVisible);

            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("bca", Order(tab));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DraggingInsideTheSql_SelectsIt_AndMovesNothing()
    {
        var tab = Open("a", "b");
        tab.ToggleAllSqlCommand.Execute(null);
        var (view, window) = Show(tab);
        try
        {
            var sql = Steps(view)[0].GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.Text == Count);
            var at = sql.TranslatePoint(new Point(2, sql.Bounds.Height / 2), window)!.Value;

            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + new Point(600, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(at + new Point(600, 0), MouseButton.Left);

            Assert.Equal("ab", Order(tab));
            Assert.True(sql.SelectedText.Length > 0, $"bounds {sql.Bounds} at {at} hit {window.InputHitTest(at)} sel {sql.SelectionStart}-{sql.SelectionEnd}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TheEnlargedStep_IsAlone_AndEscapeBringsTheOthersBack()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        try
        {
            var tiles = Steps(view);
            tab.Cards[1].ToggleEnlargedCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(tiles[0].IsVisible);
            Assert.True(tiles[1].Bounds.Width > 1000);
            Assert.True(tiles[1].Bounds.Height > 400);

            tiles[1].Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(tiles[0].IsVisible);
            Assert.Null(tab.Enlarged);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheDocument_ShowsNothingAboutARunBeforeIt_AndItsQuietButtonsStayTabbable()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("Runbook", [Card("a")]) { Description = "Intro" }, null)!;
        var (view, window) = Show(tab);
        try
        {
            var step = Steps(view)[0];
            var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            Assert.Contains("Runbook", texts);
            Assert.Contains("Intro", texts);
            Assert.DoesNotContain(texts, t => t?.Contains("Not run", StringComparison.OrdinalIgnoreCase) == true);

            var sql = step.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("quiet"));
            Assert.Equal(0, sql.Opacity);
            Assert.True(sql.IsEffectivelyVisible && sql.Focusable);
            sql.Focus(NavigationMethod.Tab);
            await Task.Delay(300);   // the fade
            Dispatcher.UIThread.RunJobs();
            Assert.True(sql.IsFocused);

            tab.Cards[0].ToggleEnlargedCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.FindControl<Grid>("DocumentHeader")!.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AShortNumberColumn_KeepsItsWholeName()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x", [Card("a", "SELECT 1 AS expected")]), null)!;
        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        var (view, window) = Show(tab);
        try
        {
            var name = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "expected");
            Assert.True(name.MaxWidth >= 60, $"{name.MaxWidth}");
        }
        finally
        {
            window.Close();
        }
    }
}
