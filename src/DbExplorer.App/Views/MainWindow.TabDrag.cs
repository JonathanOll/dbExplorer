using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// Reordering the document tabs with the mouse. Pointer capture on the tab control rather than the OS drag and drop: nothing to
// draw but an accent line where the tab will land, and a press that never moves stays a plain click. The tabs move once, when
// the button is released: the tab control rebuilds the selected tab's view each time its index changes, so a live move would
// rebuild it at every step.
public partial class MainWindow
{
    private const double TabDragThreshold = 6;

    /// <summary>How far above or below the strip the pointer may go before the drop is a cancel.</summary>
    private const double TabDragReach = 48;

    /// <summary>The tab pressed with the left button and where, until the button is released; null when no drag may start.</summary>
    private (TabViewModel Tab, TabItem Item, TabStripPanel Panel, double StartX)? _tabPress;
    private bool _tabDragging;
    private int? _tabDropIndex;

    private void HookTabDrag(TabControl tabs)
    {
        // Tunnel and handled-too: the tab item and its buttons handle their own presses, the drag only watches them.
        tabs.AddHandler(PointerPressedEvent, OnDocTabsPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.AddHandler(PointerMovedEvent, OnDocTabsPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.AddHandler(PointerReleasedEvent, OnDocTabsDragReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.PointerCaptureLost += (_, _) => EndTabDrag();
    }

    private void OnDocTabsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndTabDrag();
        if (sender is not TabControl tabs || !e.GetCurrentPoint(tabs).Properties.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None) return;
        var source = e.Source as Visual;
        // The close button (and anything else clickable in the header) is a click, never the start of a drag.
        if (source?.FindAncestorOfType<Button>(includeSelf: true) is { } button && button.FindAncestorOfType<TabItem>() is not null) return;
        if (source?.FindAncestorOfType<TabItem>(includeSelf: true) is not { DataContext: TabViewModel tab } item) return;
        if (!ReferenceEquals(item.FindAncestorOfType<TabControl>(), tabs) || item.GetVisualParent() is not TabStripPanel panel) return;
        _tabPress = (tab, item, panel, e.GetPosition(panel).X);
    }

    private void OnDocTabsPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_tabPress is not { } press || sender is not TabControl tabs) return;
        try
        {
            if (!e.GetCurrentPoint(tabs).Properties.IsLeftButtonPressed) { EndTabDrag(); return; }
            var at = e.GetPosition(press.Panel);
            if (!_tabDragging)
            {
                if (Math.Abs(at.X - press.StartX) < TabDragThreshold) return;
                _tabDragging = true;
                press.Item.Classes.Add("dragging");
                e.Pointer.Capture(tabs);   // from here the moves and the release come to the tab control, wherever the pointer goes
            }
            _tabDropIndex = DropIndexAt(press.Tab, press.Panel, at);
            ShowDropMarker(tabs, press.Panel, _tabDropIndex is { } index ? MarkerX(press.Tab, press.Panel, index) : null);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            EndTabDrag();
            (DataContext as MainViewModel)?.Status.Error($"Unexpected error: {ex.Message}");
        }
    }

    // Where the tab would land, or null when the drop changes nothing (same place, or the pointer is far off the strip).
    private static int? DropIndexAt(TabViewModel tab, TabStripPanel panel, Point at)
    {
        if (at.Y < -TabDragReach || at.Y > panel.Bounds.Height + TabDragReach) return null;
        var children = panel.Children.ToList();
        var dragged = children.FindIndex(c => ReferenceEquals(c.DataContext, tab));
        if (dragged < 0) return null;
        var target = TabReorder.TargetIndex(children.Select(c => (c.Bounds.X, c.Bounds.Width)).ToList(), dragged, at.X);
        return target == dragged ? null : target;
    }

    // The line goes before the tab that will follow the dragged one, or after the last tab.
    private static double MarkerX(TabViewModel tab, TabStripPanel panel, int index)
    {
        var others = panel.Children.Where(c => !ReferenceEquals(c.DataContext, tab)).ToList();
        if (others.Count == 0) return 0;
        return index < others.Count ? others[index].Bounds.X : others[^1].Bounds.Right;
    }

    // The line is a border of the tab control's template, over the strip; x is in the panel's coordinates (the gap between two tabs).
    private static void ShowDropMarker(TabControl tabs, TabStripPanel panel, double? x)
    {
        var marker = tabs.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "TabDropMarker");
        if (marker?.GetVisualParent() is not Visual host) return;
        marker.IsVisible = x is not null;
        if (x is not { } at) return;
        var left = panel.TranslatePoint(new Point(at, 0), host)?.X ?? 0;
        marker.Margin = new Thickness(Math.Max(0, left - 1), marker.Margin.Top, 0, marker.Margin.Bottom);
    }

    private void OnDocTabsDragReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var press = _tabPress;
        var wasDragging = _tabDragging;
        var drop = _tabDropIndex;
        EndTabDrag();
        if (!wasDragging) return;
        if (e.Pointer.Captured == sender) e.Pointer.Capture(null);
        e.Handled = true;
        if (press is not { } p || DataContext is not MainViewModel main) return;
        // Released outside the window: the tab gets a window of its own, where it was dropped. The drop index counts the
        // tabs of the strip; MoveTab counts all the open ones.
        var at = e.GetPosition(this);
        if (!new Rect(Bounds.Size).Contains(at)) Detach(p.Tab, this.PointToScreen(at));
        else if (drop is { } index && index < main.DockedTabs.Count) main.MoveTab(p.Tab, main.Tabs.IndexOf(main.DockedTabs[index]));
    }

    private void EndTabDrag()
    {
        if (_tabPress is { } press)
        {
            press.Item.Classes.Remove("dragging");
            if (press.Panel.FindAncestorOfType<TabControl>() is { } tabs) ShowDropMarker(tabs, press.Panel, null);
        }
        _tabPress = null;
        _tabDragging = false;
        _tabDropIndex = null;
    }
}
