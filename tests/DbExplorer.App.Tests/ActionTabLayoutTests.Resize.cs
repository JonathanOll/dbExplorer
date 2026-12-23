using Avalonia;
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

// Resizing tiles: any column count, a free height, with the mouse or the keyboard.
public sealed partial class ActionTabLayoutTests
{
    [Fact]
    public async Task AResizedTile_IsDirty_AndTheFileKeepsItsSize()
    {
        var tab = await Saved("a", "b", "c");

        tab.Cards[0].Width = (TileWidth)5;
        Assert.True(tab.IsLayoutDirty);
        tab.Cards[0].Width = TileWidth.Third;
        Assert.False(tab.IsLayoutDirty);
        tab.Cards[0].TileHeight = 320;
        Assert.True(tab.IsLayoutDirty);
        tab.Cards[1].Width = (TileWidth)7;
        await tab.SaveCommand.ExecuteAsync(null);

        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal(320, again.Cards[0].TileHeight);
        Assert.Equal((TileWidth)7, again.Cards[1].Width);
        Assert.Null(again.Cards[2].TileHeight);
        Assert.False(again.HasUnsavedWork);
    }

    [Fact]
    public void StepWidth_GoesFromACustomWidth_ToTheNextPreset_AndResetIsAutomatic()
    {
        var tab = Open("a", "b", "c");
        var card = tab.Cards[0];
        card.Width = (TileWidth)7;
        card.StepWidth(1);
        Assert.Equal(TileWidth.TwoThirds, card.Width);
        card.Width = (TileWidth)7;
        card.StepWidth(-1);
        Assert.Equal(TileWidth.Half, card.Width);

        card.TileHeight = 10;
        Assert.Equal(ActionCardViewModel.MinTileHeight, card.TileHeight);
        card.Width = (TileWidth)1;
        Assert.Equal((TileWidth)3, card.Width);
        tab.ResetSize(card, width: true, height: true);
        Assert.Equal(TileWidth.Third, card.Width);
        Assert.Null(card.TileHeight);
    }

    private static Point Handle(ActionTileView tile, Window window, string name)
    {
        var handle = tile.GetVisualDescendants().OfType<Border>().First(b => b.Name == name);
        return handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
    }

    private static void Drag(Window window, Point from, Vector by, bool release = true)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + by, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        if (!release) return;
        window.MouseUp(from + by, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void DraggingTheHandles_ResizesTheTile_AndMovesNothing()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var tile = Tiles(view)[0];
            var before = tile.Bounds.Size;
            var column = (view.FindControl<TilePanel>("Tiles")!.Bounds.Width + TilePanel.Gap) / 12;

            Drag(window, Handle(tile, window, "ResizeRight"), new Vector(column * 2, 0));
            Assert.Equal((TileWidth)6, tab.Cards[0].Width);
            Assert.Null(tab.Cards[0].TileHeight);
            Assert.True(tile.Bounds.Width > before.Width + column);

            Drag(window, Handle(tile, window, "ResizeBottom"), new Vector(0, 150));
            Assert.InRange(tile.Bounds.Height, before.Height + 140, before.Height + 160);
            Assert.Equal((int)Math.Round(tile.Bounds.Height), tab.Cards[0].TileHeight);
            Assert.Equal("abc", Order(tab));

            Drag(window, Handle(tile, window, "ResizeCorner"), new Vector(-column * 6, -2000));
            Assert.Equal((TileWidth)4, tab.Cards[0].Width);   // not narrower than a tile can be here
            Assert.True(tile.Bounds.Height >= before.Height - 1, $"{tile.Bounds.Height} < {before.Height}");
            var run = tile.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Run"));
            Assert.True(run.TranslatePoint(new Point(0, run.Bounds.Height), tile)!.Value.Y <= tile.Bounds.Height, "Run is clipped");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Escape_CancelsAResize_AndADoubleClickMakesItAutomatic()
    {
        var tab = Open("a", "b", "c");
        var (view, window) = Show(tab);
        try
        {
            var tile = Tiles(view)[0];

            var from = Handle(tile, window, "ResizeCorner");
            Drag(window, from, new Vector(300, 200), release: false);
            Assert.NotNull(tab.Cards[0].TileHeight);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(from + new Vector(300, 200), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(tab.Cards[0].TileHeight);
            Assert.Equal(TileWidth.Third, tab.Cards[0].Width);

            tab.Cards[0].TileHeight = 400;
            tab.Cards[0].Width = TileWidth.Half;
            Dispatcher.UIThread.RunJobs();
            var corner = Handle(tile, window, "ResizeCorner");
            window.MouseDown(corner, MouseButton.Left);
            window.MouseUp(corner, MouseButton.Left);
            window.MouseDown(corner, MouseButton.Left);
            window.MouseUp(corner, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(tab.Cards[0].TileHeight);
            Assert.Equal(TileWidth.Third, tab.Cards[0].Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ATallTile_GivesTheRoomToItsResultAndSql()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x",
            [Card("a", "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 200) SELECT i FROM n")]), null)!;
        var card = tab.Cards[0];
        await card.RunCommand.ExecuteAsync(null);
        card.IsSqlVisible = true;
        var (view, window) = Show(tab);
        try
        {
            card.TileHeight = 520;
            Dispatcher.UIThread.RunJobs();
            var tile = Tiles(view)[0];
            var grid = tile.GetVisualDescendants().OfType<ResultGrid>().Single();
            Assert.Equal(520, tile.Bounds.Height, 1.0);
            var bottom = grid.TranslatePoint(new Point(0, grid.Bounds.Height), tile)!.Value.Y;
            Assert.InRange(bottom, 470, 520);   // fills the tile, and scrolls inside it
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ShiftAltUpDown_ChangeTheHeightOfTheFocusedTile()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        try
        {
            var tile = Tiles(view)[0];
            var height = tile.Bounds.Height;
            tile.Focus(NavigationMethod.Tab);

            window.KeyPress(Key.Down, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((int)Math.Round(height) + 40, tab.Cards[0].TileHeight);
            window.KeyPress(Key.Up, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowUp, null);
            Assert.Equal((int)Math.Round(height), tab.Cards[0].TileHeight);
            Assert.Equal("ab", Order(tab));
        }
        finally
        {
            window.Close();
        }
    }
}
