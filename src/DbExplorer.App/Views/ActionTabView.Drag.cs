using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// Moving a step by its title row: pointer capture, an insertion line, one move on release. Only that row starts a drag, so
// selecting SQL or resizing a grid column is never one.
public partial class ActionTabView
{
    private const double DragThreshold = 6;
    private const double ScrollEdge = 40;
    private const double ScrollStep = 14;
    private const double TimelineWidth = 48;

    private (ActionStepView Step, Point Start)? _press;
    private bool _dragging;
    private bool _dragged;   // the last press became a drag: the next one is not the second half of a double click
    private StepDrop? _drop;
    private Point _pointer;   // relative to the scroll viewer
    private DispatcherTimer? _scrollTimer;

    private void HookDrag()
    {
        AddHandler(PointerPressedEvent, OnDragPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnDragMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDragReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerCaptureLost += (_, e) =>
        {
            // A child losing it to us (a resize handle) bubbles here too.
            if (e.Source != this) return;
            CancelDrag();
            CancelResize();
        };
    }

    private void OnDragPressed(object? sender, PointerPressedEventArgs e)
    {
        CancelDrag();
        var afterDrag = _dragged;
        _dragged = false;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None) return;
        var source = e.Source as Visual;
        var header = source?.GetSelfAndVisualAncestors().OfType<Grid>().FirstOrDefault(g => g.Name == "Header");
        if (header?.FindAncestorOfType<ActionStepView>() is not { } step) return;
        // The header's buttons are clicked, not dragged.
        if (source!.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (e.ClickCount == 2 && !afterDrag && step.DataContext is ActionCardViewModel card)
        {
            step.Focus(NavigationMethod.Pointer);
            card.ToggleMinimisedCommand.Execute(null);
            e.Handled = true;
            return;
        }
        step.Focus(NavigationMethod.Pointer);   // so that Escape and Alt+arrows reach it
        if (_tab is { Enlarged: null }) _press = (step, e.GetPosition(Steps));
    }

    private void OnDragMoved(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { CancelDrag(); return; }
        var at = e.GetPosition(Steps);
        if (!_dragging)
        {
            if (Math.Abs(at.X - press.Start.X) < DragThreshold && Math.Abs(at.Y - press.Start.Y) < DragThreshold) return;
            _dragging = _dragged = true;
            press.Step.Opacity = 0.5;
            e.Pointer.Capture(this);
            _scrollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Normal, (_, _) => AutoScroll());
            _scrollTimer.Start();
        }
        _pointer = e.GetPosition(Scroller);
        ShowDrop(at);
        e.Handled = true;
    }

    private void ShowDrop(Point at)
    {
        if (_press is not { } press) return;
        var steps = StepViews.ToList();
        _drop = StepDrop.Find(steps.Select(t => t.Bounds).ToList(), steps.IndexOf(press.Step), at.Y, TimelineWidth);
        DropLine.IsVisible = _drop is not null;
        if (_drop is not { } drop) return;
        Canvas.SetLeft(DropLine, drop.Line.X);
        Canvas.SetTop(DropLine, drop.Line.Y);
        DropLine.Width = drop.Line.Width;
        DropLine.Height = drop.Line.Height;
    }

    // Near the top or bottom edge the list scrolls under the pointer.
    private void AutoScroll()
    {
        var delta = _pointer.Y < ScrollEdge ? -ScrollStep : _pointer.Y > Scroller.Bounds.Height - ScrollEdge ? ScrollStep : 0;
        if (delta == 0) return;
        var max = Math.Max(0, Scroller.Extent.Height - Scroller.Viewport.Height);
        var y = Math.Clamp(Scroller.Offset.Y + delta, 0, max);
        if (y == Scroller.Offset.Y) return;
        Scroller.Offset = Scroller.Offset.WithY(y);
        Scroller.UpdateLayout();
        if (Scroller.TranslatePoint(_pointer, Steps) is { } at) ShowDrop(at);
    }

    private void OnDragReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var press = _press;
        var drop = _drop;
        if (!CancelDrag()) return;
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        e.Handled = true;
        if (press is { Step.DataContext: ActionCardViewModel card } && drop is not null) _tab?.Move(card, drop.Index);
    }

    /// <summary>Forgets the drag without moving anything; true when there was one.</summary>
    private bool CancelDrag()
    {
        var was = _dragging;
        if (_press is { } press) press.Step.Opacity = 1;
        _scrollTimer?.Stop();
        _scrollTimer = null;
        _press = null;
        _drop = null;
        _dragging = false;
        DropLine.IsVisible = false;
        return was;
    }
}
