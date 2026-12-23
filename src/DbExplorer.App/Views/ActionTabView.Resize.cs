using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

// Resizing a tile with its handles: live, the width snapping to the columns, the height free. Escape puts the size back, a
// double click makes it automatic.
public partial class ActionTabView
{
    private const int HeightStep = 40;

    private sealed record Resizing(ActionTileView Tile, ActionCardViewModel Card, bool Wide, bool Tall, Point Start, Size Size,
        TileWidth Width, int? Height);

    private Resizing? _resize;

    private void HookResize()
    {
        AddHandler(PointerPressedEvent, OnResizePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnResizeMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnResizeReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _tab is not { Enlarged: null } tab) return;
        var handle = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("resize"));
        if (handle?.FindAncestorOfType<ActionTileView>() is not { DataContext: ActionCardViewModel card } tile) return;
        var axes = (string)handle.Tag!;
        var (wide, tall) = (axes.Contains('x'), axes.Contains('y'));
        e.Handled = true;
        tile.Focus(NavigationMethod.Pointer);   // so that Escape reaches it
        if (e.ClickCount == 2)
        {
            tab.ResetSize(card, wide, tall);
            return;
        }
        _resize = new Resizing(tile, card, wide, tall, e.GetPosition(Tiles), tile.Bounds.Size, card.Width, card.TileHeight);
        e.Pointer.Capture(this);
    }

    private void OnResizeMoved(object? sender, PointerEventArgs e)
    {
        if (_resize is not { } resize) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { CancelResize(); return; }
        var by = e.GetPosition(Tiles) - resize.Start;
        if (resize.Wide && by.X != 0) resize.Card.Width = (TileWidth)Columns(resize.Size.Width + by.X);
        if (resize.Tall && by.Y != 0)
            resize.Card.TileHeight = (int)Math.Round(Math.Max(resize.Size.Height + by.Y, resize.Tile.NeededHeight));
        // Near the bottom edge the list scrolls, so a tile can grow past it.
        if (resize.Tall && e.GetPosition(Scroller).Y > Scroller.Bounds.Height - ScrollEdge)
            Scroller.Offset = Scroller.Offset.WithY(Scroller.Offset.Y + ScrollStep);
        e.Handled = true;
    }

    // The nearest column count, never under the one that would make the panel widen the tile by itself.
    private int Columns(double width)
    {
        var column = (Tiles.Bounds.Width + TilePanel.Gap) / TileWidths.Columns;
        var least = Math.Clamp((int)Math.Ceiling((TilePanel.MinTileWidth + TilePanel.Gap - 0.5) / column),
            TileWidths.MinColumns, TileWidths.Columns);
        return Math.Clamp((int)Math.Round((width + TilePanel.Gap) / column), least, TileWidths.Columns);
    }

    private void OnResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_resize is null || e.InitialPressMouseButton != MouseButton.Left) return;
        _resize = null;   // first: losing the capture must not put the size back
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>Puts the size back; true when a resize was in progress.</summary>
    private bool CancelResize()
    {
        if (_resize is not { } resize) return false;
        _resize = null;
        resize.Card.Width = resize.Width;
        resize.Card.TileHeight = resize.Height;
        return true;
    }
}
