using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The steps of an action tab. All state and behaviour are in the view models; this keeps one control per step and moves it
/// (never recreates it, so a result keeps its scroll and column widths), and turns keys and drags into moves.
/// </summary>
public partial class ActionTabView : UserControl
{
    private const double PageWidth = 880;

    private ActionTabViewModel? _tab;

    public ActionTabView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnStepKeyDown, RoutingStrategies.Tunnel);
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

    private IEnumerable<ActionStepView> StepViews => Steps.Children.OfType<ActionStepView>();

    private void Build(ActionTabViewModel? tab)
    {
        if (ReferenceEquals(tab, _tab)) return;
        if (_tab is not null)
        {
            _tab.Cards.CollectionChanged -= OnCardsChanged;
            foreach (var card in _tab.Cards) card.PropertyChanged -= OnCardChanged;
        }
        if (_tab is not null) _tab.PropertyChanged -= OnTabChanged;
        _tab = tab;
        Steps.Children.Clear();
        if (tab is null) return;
        tab.PropertyChanged += OnTabChanged;
        foreach (var card in tab.Cards)
        {
            Steps.Children.Add(new ActionStepView { DataContext = card });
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
                Steps.Children.Move(e.OldStartingIndex, e.NewStartingIndex);
                return;
            case NotifyCollectionChangedAction.Remove:
                CancelDrag();
                ((ActionCardViewModel)e.OldItems![0]!).PropertyChanged -= OnCardChanged;
                Steps.Children.RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Add:
                CancelDrag();
                var card = (ActionCardViewModel)e.NewItems![0]!;
                Steps.Children.Insert(e.NewStartingIndex, new ActionStepView { DataContext = card });
                card.PropertyChanged += OnCardChanged;
                break;
        }
        Sync();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActionTabViewModel.Enlarged) or nameof(ActionTabViewModel.Width)) Sync();
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActionCardViewModel.IsSqlVisible) or nameof(ActionCardViewModel.IsEnlarged)
            or nameof(ActionCardViewModel.ShowsResults) or nameof(ActionCardViewModel.ErrorMessage)
            or nameof(ActionCardViewModel.StepHeight) or nameof(ActionCardViewModel.DisabledReason)
            or nameof(ActionCardViewModel.IsMinimised))
            Sync();
    }

    // What the views need from the view models: heights, and the enlarged step alone, without the head of the document.
    private void Sync()
    {
        if (_tab is null) return;
        var enlarged = _tab.Enlarged;
        DocumentHeader.IsVisible = enlarged is null;
        Page.MaxWidth = enlarged is null ? _tab.Width ?? PageWidth : double.PositiveInfinity;
        Page.Margin = enlarged is null ? new Thickness(28, 28, 28, 36) : new Thickness(12, 12, 12, 0);
        foreach (var step in StepViews)
        {
            if (step.DataContext is not ActionCardViewModel card) continue;
            var isEnlarged = card == enlarged;
            step.IsVisible = enlarged is null || isEnlarged;
            var room = Scroller.Bounds.Height - 12;
            var height = isEnlarged || card.IsMinimised ? null : card.StepHeight;
            step.Fit(isEnlarged && room > 0 ? room : null, height, card.ShowsSql, card.ShowsResults);
        }
    }

    // Alt+arrows move the focused step, Shift+Alt+Up/Down change its height, Shift+Alt+Left/Right the width of all, Alt+M minimises it (Shift+Alt+M all of them),
    // Escape cancels a drag or a resize, or leaves the enlarged step.
    private void OnStepKeyDown(object? sender, KeyEventArgs e)
    {
        if (_tab is null) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (CancelDrag() || CancelResize()) e.Handled = true;
            else if (_tab.Enlarged is not null)
            {
                _tab.RestoreSteps();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.M && e.KeyModifiers is KeyModifiers.Alt or (KeyModifiers.Alt | KeyModifiers.Shift))
        {
            var from = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ActionStepView>(includeSelf: true);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) _tab.ToggleAllMinimisedCommand.Execute(null);
            else if (from?.DataContext is ActionCardViewModel focused) focused.ToggleMinimisedCommand.Execute(null);
            else return;
            from?.Focus(NavigationMethod.Tab);   // what had the focus may be hidden now
            Steps.UpdateLayout();
            from?.BringIntoView();
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        var source = e.Source as Avalonia.Visual;
        if (source?.FindAncestorOfType<ActionStepView>(includeSelf: true) is not { DataContext: ActionCardViewModel card } view) return;
        if (source.FindAncestorOfType<DataGrid>(includeSelf: true) is not null) return;   // the grid's own keys
        var by = e.Key is Key.Left or Key.Up ? -1 : 1;
        if (e.KeyModifiers == KeyModifiers.Alt)
        {
            var focused = source as IInputElement;
            _tab.MoveBy(card, by);
            focused?.Focus(NavigationMethod.Tab);
        }
        else if (e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift) && e.Key is Key.Left or Key.Right)
        {
            if (_tab.Enlarged is null) _tab.Width = (int)Math.Round(Page.Bounds.Width) + by * WidthStep;
        }
        else if (e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift) && e.Key is Key.Up or Key.Down)
        {
            if (card.CanResizeHeight) card.StepHeight = (card.StepHeight ?? (int)Math.Round(view.CardHeight)) + by * HeightStep;
        }
        else return;
        Steps.UpdateLayout();
        view.BringIntoView();
        e.Handled = true;
    }
}
