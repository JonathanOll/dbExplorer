using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// Changing the height of a step by the bottom edge of its card: live. Escape puts it back, a double click makes it automatic.
public partial class ActionTabView
{
    private const int HeightStep = 40;

    private sealed record Resizing(ActionStepView Step, ActionCardViewModel Card, Point Start, double From, int? Height);

    private Resizing? _resize;

    private void HookResize()
    {
        AddHandler(PointerPressedEvent, OnResizePressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnResizeMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnResizeReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _tab is not { Enlarged: null }) return;
        var handle = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("resize"));
        if (handle?.FindAncestorOfType<ActionStepView>() is not { DataContext: ActionCardViewModel card } step) return;
        e.Handled = true;
        step.Focus(NavigationMethod.Pointer);   // so that Escape reaches it
        if (e.ClickCount == 2)
        {
            card.StepHeight = null;
            return;
        }
        _resize = new Resizing(step, card, e.GetPosition(Steps), step.CardHeight, card.StepHeight);
        e.Pointer.Capture(this);
    }

    private void OnResizeMoved(object? sender, PointerEventArgs e)
    {
        if (_resize is not { } resize) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { CancelResize(); return; }
        var by = e.GetPosition(Steps).Y - resize.Start.Y;
        if (by != 0) resize.Card.StepHeight = (int)Math.Round(Math.Max(resize.From + by, resize.Step.NeededHeight));
        // Near the bottom edge the list scrolls, so a step can grow past it.
        if (e.GetPosition(Scroller).Y > Scroller.Bounds.Height - ScrollEdge)
            Scroller.Offset = Scroller.Offset.WithY(Scroller.Offset.Y + ScrollStep);
        e.Handled = true;
    }

    private void OnResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_resize is null || e.InitialPressMouseButton != MouseButton.Left) return;
        _resize = null;   // first: losing the capture must not put the height back
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>Puts the height back; true when a resize was in progress.</summary>
    private bool CancelResize()
    {
        if (_resize is not { } resize) return false;
        _resize = null;
        resize.Card.StepHeight = resize.Height;
        return true;
    }
}
