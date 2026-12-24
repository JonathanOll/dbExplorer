using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>A tab in a window of its own: the same view as in the strip, the same shortcuts, a status line.</summary>
public partial class DetachedTabWindow : Window
{
    private readonly MainViewModel _main;

    public DetachedTabWindow() => throw new NotSupportedException("A detached window needs its tab.");

    public DetachedTabWindow(MainViewModel main, TabViewModel tab)
    {
        InitializeComponent();
        _main = main;
        Tab = tab;
        DataContext = main;
        this.FindControl<ContentControl>("TabHost")!.Content = tab;
        this.FindControl<Button>("DockButton")!.Click += (_, _) =>
        {
            if (CommitOpenCellEdit()) Close();
        };
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Activated += (_, _) => _main.ActiveTab = Tab;
        AddHandler(PointerPressedEvent, (_, _) => _main.ActiveTab = Tab, RoutingStrategies.Tunnel, handledEventsToo: true);
        tab.PropertyChanged += OnTabChanged;
        Closed += (_, _) =>
        {
            tab.PropertyChanged -= OnTabChanged;
            this.FindControl<ContentControl>("TabHost")!.Content = null;   // the view lets go of the tab before another is built
        };
        ShowTab();
    }

    /// <summary>The tab this window shows.</summary>
    public TabViewModel Tab { get; }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e) => ShowTab();

    private void ShowTab()
    {
        var name = Tab.Title.TrimStart('•', ' ');
        Title = $"{(Tab.HasUnsavedWork ? "● " : "")}{name} – dbExplorer";
        this.FindControl<TextBlock>("Heading")!.Text = $"{(Tab.HasUnsavedWork ? "● " : "")}{name}";
        this.FindControl<Border>("Chip")!.Background = Tab.ChipColor is { } chip ? Brush.Parse(chip) : null;
    }

    // A half-typed cell that is refused keeps the window open, as it keeps a tab.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.IsProgrammatic && !CommitOpenCellEdit()) e.Cancel = true;
    }

    private bool CommitOpenCellEdit()
    {
        foreach (var grid in this.GetVisualDescendants().OfType<ResultGrid>())
            if (!grid.CommitPendingEdit()) return false;
        return true;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        _main.ActiveTab = Tab;
        if (!MainShortcuts.Handle(_main, e.Key, e.KeyModifiers, CommitOpenCellEdit)) return;
        e.Handled = true;
        // The overlays and the shortcuts card are drawn by the main window: go there to use them.
        if (_main.QuickOpen is not null || _main.SearchOverlay is not null || _main.CommandPalette is not null || _main.IsShortcutsVisible)
            MainWindow?.Activate();
    }

    /// <summary>The window the overlays live in.</summary>
    internal Window? MainWindow { get; init; }
}
