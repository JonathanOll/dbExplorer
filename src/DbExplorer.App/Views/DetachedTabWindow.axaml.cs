using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>A floating window: its own tab strip, the same views and shortcuts as the main window, a status line.</summary>
public partial class DetachedTabWindow : Window
{
    private readonly MainWindow _host;
    private readonly MainViewModel _main;
    private TabViewModel? _titled;

    public DetachedTabWindow() => throw new NotSupportedException("A floating window needs its tabs.");

    internal DetachedTabWindow(MainWindow host, MainViewModel main, TabGroup group)
    {
        InitializeComponent();
        (_host, _main, Group) = (host, main, group);
        DataContext = main;
        TabStrip = this.FindControl<TabControl>("DocTabs")!;
        TabStrip.ItemsSource = group.Tabs;
        TabStrip.SelectedItem = group.Selection;
        TabStrip.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.Source, TabStrip)) Group.Selection = TabStrip.SelectedItem as TabViewModel;
        };
        group.PropertyChanged += OnGroupChanged;
        _ = new TabDragController(host, this, TabStrip, group, CommitOpenCellEdit);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);
        Activated += (_, _) =>
        {
            _host.Used(this);
            Focused();
        };
        Deactivated += (_, _) => _main.EndTabCycle();
        AddHandler(PointerPressedEvent, (_, _) => Focused(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Closed += (_, _) =>
        {
            group.PropertyChanged -= OnGroupChanged;
            if (_titled is not null) _titled.PropertyChanged -= OnTabChanged;
            TabStrip.ItemsSource = null;   // the view lets go of the tab before another is built
        };
        ShowTitle();
    }

    /// <summary>The tabs of this window.</summary>
    public TabGroup Group { get; }

    internal TabControl TabStrip { get; }

    private void Focused() => _main.ActiveTab = Group.Selection;

    private void OnGroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(TabStrip.SelectedItem, Group.Selection)) TabStrip.SelectedItem = Group.Selection;
        ShowTitle();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e) => ShowTitle();

    private void ShowTitle()
    {
        if (!ReferenceEquals(_titled, Group.Selection))
        {
            if (_titled is not null) _titled.PropertyChanged -= OnTabChanged;
            _titled = Group.Selection;
            if (_titled is not null) _titled.PropertyChanged += OnTabChanged;
        }
        Title = _titled is { } tab ? $"{(tab.HasUnsavedWork ? "● " : "")}{tab.Title.TrimStart('•', ' ')} – dbExplorer" : "dbExplorer";
    }

    // A half-typed cell that is refused keeps the window open, as it keeps a tab.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.IsProgrammatic && !CommitOpenCellEdit()) e.Cancel = true;
    }

    internal bool CommitOpenCellEdit()
    {
        foreach (var grid in this.GetVisualDescendants().OfType<ResultGrid>())
            if (!grid.CommitPendingEdit()) return false;
        return true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        Focused();
        if (!MainShortcuts.Handle(_main, e.Key, e.KeyModifiers, CommitOpenCellEdit)) return;
        e.Handled = true;
        // The overlays and the shortcuts card are drawn by the main window: go there to use them.
        if (_main.QuickOpen is not null || _main.SearchOverlay is not null || _main.CommandPalette is not null || _main.IsShortcutsVisible)
            _host.Activate();
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (MainShortcuts.EndsTabCycle(e.Key, e.KeyModifiers)) _main.EndTabCycle();
    }
}
