using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// One floating window per group of MainViewModel.FloatingGroups: opened and closed as that list changes.
public partial class MainWindow
{
    private readonly Dictionary<TabGroup, DetachedTabWindow> _floating = new();

    /// <summary>The floating windows and the main one, the last used first.</summary>
    private readonly List<Window> _used = [];

    /// <summary>Where the next floating window opens (the drop point of a dragged tab); null: the platform decides.</summary>
    private PixelPoint? _floatAt;

    /// <summary>Window to screen coordinates and back; replaced by tests, as the headless platform ignores positions.</summary>
    internal Func<Window, Point, PixelPoint> ToScreen { get; set; } = (window, point) => window.PointToScreen(point);

    internal Func<Window, PixelPoint, Point> ToClient { get; set; } = (window, point) => window.PointToClient(point);

    /// <summary>The preview of the dropped tab, for the next floating window to close once it can replace it.</summary>
    private DragGhost? _ghost;

    /// <summary>The floating windows now open.</summary>
    internal IReadOnlyCollection<DetachedTabWindow> DetachedWindows => _floating.Values;

    /// <summary>The window that shows the active tab: what a dialog about it must sit on.</summary>
    internal Window FrontWindow() =>
        DataContext is MainViewModel main && _floating.TryGetValue(main.GroupOf(main.ActiveTab), out var window) ? window : this;

    /// <summary>The tab strips of all windows, <paramref name="first"/>'s then by last use: where a dragged tab can land.</summary>
    internal IEnumerable<(Window Window, TabControl Tabs, TabGroup Group)> Strips(Window first)
    {
        if (DataContext is not MainViewModel main) yield break;
        var windows = _floating.Values.Cast<Window>().Append(this)
            .OrderBy(w => w == first ? -1 : _used.IndexOf(w) is var i && i >= 0 ? i : int.MaxValue).ToList();
        foreach (var window in windows)
        {
            if (window.WindowState == WindowState.Minimized) continue;
            if (window is DetachedTabWindow floating) yield return (window, floating.TabStrip, floating.Group);
            else yield return (window, this.FindControl<TabControl>("DocTabs")!, main.Docked);
        }
    }

    internal void Used(Window window)
    {
        _used.Remove(window);
        _used.Insert(0, window);
    }

    /// <summary>A tab dropped outside every window: a new one there, or the window it is alone in moves there.</summary>
    internal void Float(TabViewModel tab, PixelPoint at, DragGhost? ghost)
    {
        if (DataContext is not MainViewModel main)
        {
            ghost?.Close();
            return;
        }
        var group = main.GroupOf(tab);
        if (group != main.Docked && group.Tabs.Count == 1 && _floating.TryGetValue(group, out var own))
        {
            own.Position = at;
            ghost?.Close();
            return;
        }
        (_floatAt, _ghost) = (at, ghost);
        try { main.DetachTab(tab); }
        finally
        {
            _floatAt = null;
            _ghost?.Close();   // no window took it over
            _ghost = null;
        }
    }

    private void HookDetachedWindows(MainViewModel main)
    {
        _ = new TabDragController(this, this, this.FindControl<TabControl>("DocTabs")!, main.Docked, CommitOpenCellEdit);
        main.CommitBeforeMove = tab =>
        {
            var group = main.GroupOf(tab);
            if (!ReferenceEquals(group.Selection, tab)) return true;   // no view to commit
            return _floating.TryGetValue(group, out var window) ? window.CommitOpenCellEdit() : CommitOpenCellEdit();
        };
        main.FloatingGroups.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
                foreach (TabGroup group in e.NewItems!) OpenFloatingWindow(main, group);
            foreach (var group in _floating.Keys.Where(g => !main.FloatingGroups.Contains(g)).ToList())
                if (_floating.Remove(group, out var window))
                {
                    _used.Remove(window);
                    window.Close();
                }
        };
        // A tab picked from elsewhere (quick open, palette, an exit prompt, a new script) brings its window forward.
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.ActiveTab) || main.ActiveTab is not { } tab) return;
            Window target = _floating.TryGetValue(main.GroupOf(tab), out var floating) ? floating : this;
            if (target.IsActive || (target == this && !_floating.Values.Any(w => w.IsActive))) return;
            Dispatcher.UIThread.Post(target.Activate);
        };
    }

    private void OpenFloatingWindow(MainViewModel main, TabGroup group)
    {
        var window = new DetachedTabWindow(this, main, group);
        if (_floatAt is { } at)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = at;
        }
        _floating[group] = window;
        if (_ghost is { } ghost)
        {
            _ghost = null;
            window.ViewsReady += ghost.Close;
        }
        // Closed by the user: its tabs go back to the main window (Ctrl+W is what closes a tab).
        window.Closed += (_, _) =>
        {
            _used.Remove(window);
            if (!_floating.Remove(group)) return;   // closed by us
            foreach (var tab in group.Tabs.ToList()) main.DockTab(tab);
        };
        window.Show();
        Used(window);
    }

    // Not while an overlay is up: a floating window opened it here, and it acts on that window's tab.
    private void OnMainActivated()
    {
        Used(this);
        if (DataContext is MainViewModel { QuickOpen: null, SearchOverlay: null, CommandPalette: null, IsShortcutsVisible: false } main
            && main.IsFloating(main.ActiveTab))
            main.ActivateDocked();
    }

    private void CloseDetachedWindows()
    {
        var windows = _floating.Values.ToList();
        _floating.Clear();   // the app is closing: nothing goes back to the strip
        foreach (var window in windows) window.Close();
    }
}
