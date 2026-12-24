using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// One window per tab of MainViewModel.DetachedTabs: opened and closed as that list changes.
public partial class MainWindow
{
    private readonly Dictionary<TabViewModel, DetachedTabWindow> _detachedWindows = new();

    /// <summary>Where the next detached window opens (the drop point of a dragged tab); null: the platform decides.</summary>
    private PixelPoint? _detachAt;

    /// <summary>The detached windows now open.</summary>
    internal IReadOnlyCollection<DetachedTabWindow> DetachedWindows => _detachedWindows.Values;

    /// <summary>The window that shows the active tab: what a dialog about it must sit on.</summary>
    internal Window FrontWindow() =>
        DataContext is MainViewModel { ActiveTab: { } tab } && _detachedWindows.TryGetValue(tab, out var window) ? window : this;

    private void HookDetachedWindows(MainViewModel main)
    {
        main.DetachedTabs.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
                foreach (TabViewModel tab in e.NewItems!) OpenDetachedWindow(main, tab);
            foreach (var tab in _detachedWindows.Keys.Where(t => !main.DetachedTabs.Contains(t)).ToList())
                if (_detachedWindows.Remove(tab, out var window)) window.Close();
        };
        // A tab picked from elsewhere (quick open, palette, an exit prompt) brings its window forward.
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab) && main.ActiveTab is { } tab
                && _detachedWindows.TryGetValue(tab, out var window) && !window.IsActive)
                Dispatcher.UIThread.Post(window.Activate);
        };
    }

    private void OpenDetachedWindow(MainViewModel main, TabViewModel tab)
    {
        var window = new DetachedTabWindow(main, tab) { MainWindow = this };
        if (_detachAt is { } at)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = at;
        }
        _detachedWindows[tab] = window;
        // Closed by the user: the tab goes back to the main window (Ctrl+W is what closes a tab).
        window.Closed += (_, _) =>
        {
            if (!_detachedWindows.Remove(tab)) return;   // closed by us
            main.DockTab(tab);
        };
        window.Show();
    }

    // Not while an overlay is up: a detached window opened it here, and it acts on that window's tab.
    private void OnMainActivated()
    {
        if (DataContext is MainViewModel { QuickOpen: null, SearchOverlay: null, CommandPalette: null, IsShortcutsVisible: false } main
            && main.ActiveTab is { } tab && main.DetachedTabs.Contains(tab))
            main.ActivateDocked();
    }

    private void Detach(TabViewModel tab, PixelPoint? at)
    {
        if (DataContext is not MainViewModel main) return;
        if (ReferenceEquals(tab, main.ActiveTab) && !CommitOpenCellEdit()) return;   // like Ctrl+W
        _detachAt = at;
        try { main.DetachTab(tab); }
        finally { _detachAt = null; }
    }

    private void OnDetachTabClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TabViewModel tab) Detach(tab, null);
    }

    private void CloseDetachedWindows()
    {
        var windows = _detachedWindows.Values.ToList();
        _detachedWindows.Clear();   // the app is closing: nothing goes back to the strip
        foreach (var window in windows) window.Close();
    }
}
