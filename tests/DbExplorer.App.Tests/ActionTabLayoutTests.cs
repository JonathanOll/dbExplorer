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

/// <summary>The tiles of an action tab: order, width, folded SQL, the file, and moving them.</summary>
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
    public async Task Move_ReordersTheTiles_AndKeepsResultsAndRuns()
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
    public void Widths_DefaultFromTheCount_UnlessGiven()
    {
        Assert.All(Open("a", "b", "c").Cards, c => Assert.Equal(TileWidth.Third, c.Width));
        var tab = _main.OpenActionSheet(new ActionSheet("x", [Card("a") with { Width = TileWidth.TwoThirds }, Card("b")]), null)!;
        Assert.Equal([TileWidth.TwoThirds, TileWidth.Half], tab.Cards.Select(c => c.Width));

        tab.Cards[0].StepWidth(1);
        tab.Cards[0].StepWidth(1);
        Assert.Equal(TileWidth.Full, tab.Cards[0].Width);
        tab.Cards[1].StepWidth(-5);
        Assert.Equal(TileWidth.Third, tab.Cards[1].Width);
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
    public void OnlyOneTileIsEnlarged_AndItIsNotALayoutChange()
    {
        var tab = Open("a", "b");
        tab.Cards[0].ToggleEnlargedCommand.Execute(null);
        tab.Cards[1].ToggleEnlargedCommand.Execute(null);
        Assert.Same(tab.Cards[1], tab.Enlarged);
        Assert.False(tab.Cards[0].IsEnlarged);
        tab.RestoreTiles();
        Assert.Null(tab.Enlarged);
        Assert.False(tab.IsLayoutDirty);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("width")]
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
            "width" => () => tab.Cards[0].Width = undo ? TileWidth.Half : TileWidth.Full,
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
        tab.Cards[0].Width = TileWidth.Full;
        tab.Cards[1].IsSqlVisible = true;

        await tab.SaveCommand.ExecuteAsync(null);

        Assert.False(tab.HasUnsavedWork);
        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        Assert.Equal(0, _edits.AskCount);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal("cab", Order(again));
        Assert.Equal(TileWidth.Full, again.Cards[0].Width);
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
        Assert.Equal(TileWidth.Full, tab.Cards[0].Width);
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

    [Fact]
    public void ClaudeRequest_SetsTheWidths()
    {
        ClaudeAppReply Ask(string? width) => _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenActions, Title: "t",
            Actions: [new ClaudeAction(_data.Id, "a", null, Count, width), new ClaudeAction(_data.Id, "b", null, Count)]));

        Assert.False(Ask("huge").Ok);
        Assert.Empty(_main.Tabs);
        Assert.True(Ask("full").Ok);
        var tab = (ActionTabViewModel)_main.ActiveTab!;
        Assert.Equal([TileWidth.Full, TileWidth.Half], tab.Cards.Select(c => c.Width));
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

    // ---- geometry ----

    [Fact]
    public void Flow_FillsRowsInOrder()
    {
        var slots = TileLayout.Flow([4, 4, 4, 8, 4, 12], 1200, 10, 270);
        Assert.Equal([0, 0, 0, 1, 1, 2], slots.Select(s => s.Row));
        Assert.Equal(1200, slots[2].X + slots[2].Width, 3);
        Assert.Equal(1200, slots[4].X + slots[4].Width, 3);
        Assert.Equal(1200, slots[5].Width, 3);
    }

    [Fact]
    public void Flow_WidensTiles_WhenNarrow_AndLeavesNoHole()
    {
        var slots = TileLayout.Flow([4, 4, 4], 700, 10, 270);
        Assert.Equal([0, 0, 1], slots.Select(s => s.Row));
        Assert.Equal(345, slots[0].Width, 3);
        Assert.Equal(700, slots[2].Width, 3);
        Assert.All(TileLayout.Flow([4, 8], 300, 10, 270), s => Assert.Equal(300, s.Width, 3));
    }

    [Fact]
    public void Flow_KeepsAGapClaudeAskedFor()
    {
        var slots = TileLayout.Flow([4, 4], 1200, 10, 270);
        Assert.True(slots[1].X + slots[1].Width < 900);
    }

    [Fact]
    public void Drop_FindsThePlaceAmongTheTiles()
    {
        Rect[] tiles = [new(0, 0, 390, 100), new(400, 0, 390, 100), new(800, 0, 400, 100), new(0, 110, 1200, 200)];

        Assert.Equal(2, TileLayout.Drop(tiles, 0, new Point(1100, 50), 1200, 10)!.Index);   // after the third
        Assert.Equal(0, TileLayout.Drop(tiles, 2, new Point(10, 50), 1200, 10)!.Index);
        Assert.Null(TileLayout.Drop(tiles, 1, new Point(500, 50), 1200, 10));               // where it already is
        Assert.Equal(3, TileLayout.Drop(tiles, 0, new Point(50, 300), 1200, 10)!.Index);    // below the full one
        var above = TileLayout.Drop(tiles, 0, new Point(900, 130), 1200, 10)!;
        Assert.Equal(2, above.Index);
        Assert.True(above.Line.Width > above.Line.Height);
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

    private static List<ActionTileView> Tiles(ActionTabView view) => view.GetVisualDescendants().OfType<ActionTileView>().ToList();

    private static Point Header(ActionTileView tile, Window window)
    {
        var header = tile.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "Header");
        return header.TranslatePoint(new Point(40, header.Bounds.Height / 2), window)!.Value;
    }

    [AvaloniaFact]
    public void AltArrows_MoveTheFocusedTile_KeepingItsControlAndTheFocus()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var first = Tiles(view)[0];
            first.Focus(NavigationMethod.Tab);

            window.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("bac", Order(tab));
            Assert.Same(first, Tiles(view)[1]);
            Assert.True(first.IsFocused);
            window.KeyPress(Key.Right, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
            Assert.Equal(TileWidth.Half, tab.Cards[1].Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DraggingAHeader_MovesTheTile_AndEscapeCancels()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var tiles = Tiles(view);
            var from = Header(tiles[0], window);
            var to = Header(tiles[2], window) + new Point(200, 0);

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
            var sql = Tiles(view)[0].GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.Text == Count);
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
    public void TheEnlargedTile_IsAlone_AndEscapeBringsTheOthersBack()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        try
        {
            var tiles = Tiles(view);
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
}
