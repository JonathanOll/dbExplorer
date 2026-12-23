using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The tiles of an action tab. All state and behaviour are in the view models; this keeps one control per tile and moves it
/// (never recreates it, so a result keeps its scroll and column widths), and turns keys and drags into moves.
/// </summary>
public partial class ActionTabView : UserControl
{
    private ActionTabViewModel? _tab;

    public ActionTabView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnTileKeyDown, RoutingStrategies.Tunnel);
        HookDrag();
        HookResize();
        Scroller.SizeChanged += (_, _) => Sync();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Build(DataContext as ActionTabViewModel);
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_tab is null) Build(DataContext as ActionTabViewModel);
    }

    // The view models outlive the view: let go of them.
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CancelDrag();
        CancelResize();
        Build(null);
    }

    private IEnumerable<ActionTileView> TileViews => Tiles.Children.OfType<ActionTileView>();

    private void Build(ActionTabViewModel? tab)
    {
        if (ReferenceEquals(tab, _tab)) return;
        if (_tab is not null)
        {
            _tab.Cards.CollectionChanged -= OnCardsChanged;
            foreach (var card in _tab.Cards) card.PropertyChanged -= OnCardChanged;
        }
        _tab = tab;
        Tiles.Children.Clear();
        if (tab is null) return;
        foreach (var card in tab.Cards)
        {
            Tiles.Children.Add(new ActionTileView { DataContext = card });
            card.PropertyChanged += OnCardChanged;
        }
        tab.Cards.CollectionChanged += OnCardsChanged;
        Sync();
    }

    private void OnCardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Move:
                Tiles.Children.Move(e.OldStartingIndex, e.NewStartingIndex);
                return;
            case NotifyCollectionChangedAction.Remove:
                CancelDrag();
                ((ActionCardViewModel)e.OldItems![0]!).PropertyChanged -= OnCardChanged;
                Tiles.Children.RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Add:
                CancelDrag();
                var card = (ActionCardViewModel)e.NewItems![0]!;
                Tiles.Children.Insert(e.NewStartingIndex, new ActionTileView { DataContext = card });
                card.PropertyChanged += OnCardChanged;
                break;
        }
        Sync();
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActionCardViewModel.Width) or nameof(ActionCardViewModel.IsSqlVisible)
            or nameof(ActionCardViewModel.IsEnlarged) or nameof(ActionCardViewModel.ShowsResults)
            or nameof(ActionCardViewModel.ErrorMessage) or nameof(ActionCardViewModel.TileHeight)
            or nameof(ActionCardViewModel.DisabledReason) or nameof(ActionCardViewModel.IsMinimised))
            Sync();
    }

    // What the panel needs from the view models: widths, which tiles are open, and the enlarged one alone.
    private void Sync()
    {
        if (_tab is null) return;
        var enlarged = _tab.Enlarged;
        foreach (var tile in TileViews)
        {
            if (tile.DataContext is not ActionCardViewModel card) continue;
            var isEnlarged = card == enlarged;
            tile.IsVisible = enlarged is null || isEnlarged;
            TilePanel.SetSpan(tile, isEnlarged ? 12 : (int)card.Width);
            TilePanel.SetIsExpanded(tile,
                card.IsMinimised || card.IsSqlVisible || card.ShowsResults || card.ErrorMessage is not null || card.TileHeight is not null);
            var room = Scroller.Bounds.Height - 24;
            var height = isEnlarged || card.IsMinimised ? null : card.TileHeight;
            tile.Fit(isEnlarged && room > 0 ? room : null, height, card.ShowsSql, card.ShowsResults);
        }
        Tiles.InvalidateMeasure();
    }

    // Alt+arrows move the focused tile, Shift+Alt+arrows resize it, Alt+M minimises it (Shift+Alt+M all of them), Escape cancels a drag or a resize, or leaves the
    // enlarged tile.
    private void OnTileKeyDown(object? sender, KeyEventArgs e)
    {
        if (_tab is null) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (CancelDrag() || CancelResize()) e.Handled = true;
            else if (_tab.Enlarged is not null)
            {
                _tab.RestoreTiles();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.M && e.KeyModifiers is KeyModifiers.Alt or (KeyModifiers.Alt | KeyModifiers.Shift))
        {
            var from = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ActionTileView>(includeSelf: true);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) _tab.ToggleAllMinimisedCommand.Execute(null);
            else if (from?.DataContext is ActionCardViewModel focused) focused.ToggleMinimisedCommand.Execute(null);
            else return;
            from?.Focus(NavigationMethod.Tab);   // what had the focus may be hidden now
            Tiles.UpdateLayout();
            from?.BringIntoView();
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        var source = e.Source as Avalonia.Visual;
        if (source?.FindAncestorOfType<ActionTileView>(includeSelf: true) is not { DataContext: ActionCardViewModel card } tile) return;
        if (source.FindAncestorOfType<DataGrid>(includeSelf: true) is not null) return;   // the grid's own keys
        var step = e.Key is Key.Left or Key.Up ? -1 : 1;
        if (e.KeyModifiers == KeyModifiers.Alt)
        {
            var focused = source as IInputElement;
            _tab.MoveBy(card, step);
            focused?.Focus(NavigationMethod.Tab);
            Tiles.UpdateLayout();
            tile.BringIntoView();
            e.Handled = true;
        }
        else if (e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift))
        {
            if (e.Key is Key.Left or Key.Right) card.StepWidth(step);
            else if (card.CanResizeHeight) card.TileHeight = (card.TileHeight ?? (int)Math.Round(tile.Bounds.Height)) + step * HeightStep;
            Tiles.UpdateLayout();
            tile.BringIntoView();
            e.Handled = true;
        }
    }
}
