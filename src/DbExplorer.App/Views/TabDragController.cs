using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The mouse on a document tab strip, in the main window or a floating one: middle click closes; a drag reorders, moves the
/// tab to another window (its strip, or anywhere on it) or, dropped outside every window, to a new one. Pointer capture
/// rather than the OS drag and drop: a press that never moves stays a plain click. The tabs move once, on release.
/// </summary>
internal sealed class TabDragController
{
    private const double Threshold = 6;

    /// <summary>How far above or below a strip the pointer still counts as on it.</summary>
    private const double Reach = 48;

    private readonly MainWindow _host;
    private readonly Window _window;
    private readonly TabControl _tabs;
    private readonly TabGroup _group;
    private readonly Func<bool> _commit;

    private (TabViewModel Tab, TabItem Item, TabStripPanel Panel, Point Start)? _press;
    private DragGhost? _ghost;
    private bool _dragging;
    private Drop? _drop;
    private TabControl? _marked;

    /// <summary>Where a release would put the tab; a null group is a new window.</summary>
    private sealed record Drop(TabGroup? Group, int Index, TabControl? Strip, double? MarkerX);

    public TabDragController(MainWindow host, Window window, TabControl tabs, TabGroup group, Func<bool> commit)
    {
        (_host, _window, _tabs, _group, _commit) = (host, window, tabs, group, commit);
        // Tunnel and handled-too: the tab item and its buttons handle their own presses, the drag only watches them.
        tabs.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        tabs.PointerCaptureLost += (_, _) => End();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        End();
        if (!e.GetCurrentPoint(_tabs).Properties.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None) return;
        var source = e.Source as Visual;
        // The close button (and anything else clickable in the header) is a click, never the start of a drag.
        if (source?.FindAncestorOfType<Button>(includeSelf: true) is { } button && button.FindAncestorOfType<TabItem>() is not null) return;
        if (source?.FindAncestorOfType<TabItem>(includeSelf: true) is not { DataContext: TabViewModel tab } item) return;
        if (!ReferenceEquals(item.FindAncestorOfType<TabControl>(), _tabs) || item.GetVisualParent() is not TabStripPanel panel) return;
        _press = (tab, item, panel, e.GetPosition(panel));
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press) return;
        try
        {
            if (!e.GetCurrentPoint(_tabs).Properties.IsLeftButtonPressed) { End(); return; }
            var at = e.GetPosition(press.Panel);
            if (!_dragging)
            {
                if (Math.Abs(at.X - press.Start.X) < Threshold && Math.Abs(at.Y - press.Start.Y) < Threshold * 3) return;
                _dragging = true;
                press.Item.Classes.Add("dragging");
                e.Pointer.Capture(_tabs);   // from here the moves and the release come to this strip, wherever the pointer goes
                _ghost = DragGhost.For(press.Tab, _tabs);
            }
            var screen = _host.ToScreen(_window, e.GetPosition(_window));
            _drop = DropAt(press.Tab, screen);
            Mark(_drop);
            _ghost?.Follow(screen, _window);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            End();
            (_window.DataContext as MainViewModel)?.Status.Error($"Unexpected error: {ex.Message}");
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle) { CloseUnder(e); return; }
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var press = _press;
        var wasDragging = _dragging;
        var drop = _drop;
        var screen = wasDragging ? _host.ToScreen(_window, e.GetPosition(_window)) : default;
        // Dropped outside every window: the preview stays until the new window can replace it.
        DragGhost? ghost = null;
        if (drop is { Group: null }) (ghost, _ghost) = (_ghost, null);
        End();
        if (!wasDragging) return;
        if (e.Pointer.Captured == _tabs) e.Pointer.Capture(null);
        e.Handled = true;
        if (press is not { } p || drop is null || _window.DataContext is not MainViewModel main
            // a view about to be rebuilt elsewhere first stages what is half typed in it
            || (drop.Group != _group && ReferenceEquals(p.Tab, _group.Selection) && !_commit()))
        {
            ghost?.Close();
            return;
        }
        if (drop.Group is { } group) main.MoveToGroup(p.Tab, group, drop.Index);
        else _host.Float(p.Tab, screen, ghost);
    }

    // On release, like browsers, so a press that slides off the tab does nothing. This strip only: the sub-tabs of a table
    // tab (Data / Structure) are TabItems too and must not close anything.
    private void CloseUnder(PointerReleasedEventArgs e)
    {
        if (_window.DataContext is not MainViewModel main) return;
        if ((e.Source as Visual)?.FindAncestorOfType<TabItem>(includeSelf: true) is not { DataContext: TabViewModel tab } item) return;
        if (!ReferenceEquals(item.FindAncestorOfType<TabControl>(), _tabs)) return;
        e.Handled = true;
        if (ReferenceEquals(tab, _group.Selection) && !_commit()) return;   // like Ctrl+W: a refused half-typed cell stops the close
        main.CloseTabCommand.Execute(tab);
    }

    private Drop? DropAt(TabViewModel tab, PixelPoint screen)
    {
        // The strip of the window it comes from first: it is the one in front while the drag goes on.
        foreach (var (window, tabs, group) in _host.Strips(_window))
        {
            var local = _host.ToClient(window, screen);
            var inside = new Rect(window.ClientSize).Contains(local);
            var strip = StripOf(tabs);
            var onStrip = strip is not null && tabs.TranslatePoint(default, window) is { } origin
                && local.X >= origin.X && local.X <= origin.X + tabs.Bounds.Width
                && local.Y >= origin.Y - Reach && local.Y <= origin.Y + strip.Bounds.Height + Reach;

            if (window == _window)
            {
                if (onStrip) return Reorder(tab, tabs, strip!, window.TranslatePoint(local, strip!)!.Value.X);
                if (inside) return null;   // over its own content: the drag is cancelled
            }
            else if (onStrip || inside)
            {
                var others = strip?.Children.ToList() ?? [];
                var x = onStrip ? window.TranslatePoint(local, strip!)!.Value.X : double.MaxValue;
                var index = others.Count(c => c.Bounds.Center.X < x);
                double? marker = others.Count == 0 ? null : index < others.Count ? others[index].Bounds.X : others[^1].Bounds.Right;
                return new Drop(group, index, tabs, marker);
            }
        }
        return new Drop(null, 0, null, null);
    }

    private Drop? Reorder(TabViewModel tab, TabControl tabs, TabStripPanel panel, double x)
    {
        var children = panel.Children.ToList();
        var dragged = children.FindIndex(c => ReferenceEquals(c.DataContext, tab));
        if (dragged < 0) return null;
        var target = TabReorder.TargetIndex(children.Select(c => (c.Bounds.X, c.Bounds.Width)).ToList(), dragged, x);
        if (target == dragged) return null;
        // The line goes before the tab that will follow the dragged one, or after the last tab.
        var others = children.Where((_, i) => i != dragged).ToList();
        var marker = target < others.Count ? others[target].Bounds.X : others[^1].Bounds.Right;
        return new Drop(_group, target, tabs, marker);
    }

    private static TabStripPanel? StripOf(TabControl tabs) =>
        tabs.GetVisualDescendants().OfType<TabStripPanel>().FirstOrDefault(p => ReferenceEquals(p.FindAncestorOfType<TabControl>(), tabs));

    // The line is a border of the strip's template, over the tabs; the x of a drop is in the panel's coordinates.
    private void Mark(Drop? drop)
    {
        if (_marked is not null && !ReferenceEquals(_marked, drop?.Strip)) ShowMarker(_marked, null);
        _marked = drop?.Strip;
        if (_marked is not null) ShowMarker(_marked, drop!.MarkerX);
    }

    private static void ShowMarker(TabControl tabs, double? x)
    {
        var marker = tabs.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "TabDropMarker");
        if (marker?.GetVisualParent() is not Visual host || StripOf(tabs) is not { } panel) return;
        marker.IsVisible = x is not null;
        if (x is not { } at) return;
        var left = panel.TranslatePoint(new Point(at, 0), host)?.X ?? 0;
        marker.Margin = new Thickness(Math.Max(0, left - 1), marker.Margin.Top, 0, marker.Margin.Bottom);
    }

    private void End()
    {
        _press?.Item.Classes.Remove("dragging");
        Mark(null);
        _ghost?.Close();
        _ghost = null;
        _press = null;
        _dragging = false;
        _drop = null;
    }
}
