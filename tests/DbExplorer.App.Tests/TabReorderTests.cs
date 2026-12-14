using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>Reordering the document tabs: the view model move, the drop position maths, the saved order and the mouse drag.</summary>
public class TabReorderTests : ShellTestBase
{
    private TabSessionStore SessionStore => new(Path.Combine(T.Fx.Dir, "session.json"));

    private MainViewModel Saving()
    {
        var main = NewMain();
        main.UseTableTabs(T.Fx.Sessions);
        main.UseTabSession(SessionStore, null);
        main.SessionSaveDelay = TimeSpan.FromMinutes(5);   // only explicit flushes write
        main.RestoreTabs();
        return main;
    }

    private async Task<(MainViewModel Main, TabViewModel A, TabViewModel B, TabViewModel C, TabViewModel D)> FourTabs(Func<MainViewModel>? make = null)
    {
        var main = make?.Invoke() ?? NewMain();
        var a = await AddTable(main, "a", activate: false);
        var b = await AddTable(main, "b", activate: false);
        var c = await AddTable(main, "c", activate: false);
        var d = await AddTable(main, "d", activate: false);
        return (main, a, b, c, d);
    }

    // ---- view model ----

    [Fact]
    public async Task MoveTab_PutsTheTabAtTheIndex()
    {
        var (main, a, b, c, d) = await FourTabs();

        main.MoveTab(a, 2);
        Assert.Equal([b, c, a, d], main.Tabs.ToArray());

        main.MoveTab(d, 0);
        Assert.Equal([d, b, c, a], main.Tabs.ToArray());
    }

    [Fact]
    public async Task MoveTab_KeepsTheActiveTab_WhetherItIsTheMovedOneOrAnother()
    {
        var (main, a, b, c, _) = await FourTabs();

        main.ActiveTab = b;
        main.MoveTab(a, 3);
        Assert.Same(b, main.ActiveTab);

        main.MoveTab(b, 0);
        Assert.Same(b, main.ActiveTab);

        main.MoveTab(c, 1);
        Assert.Same(b, main.ActiveTab);
    }

    [Fact]
    public async Task MoveTab_OutOfRangeIndex_IsClamped_AndAnUnknownTabIsIgnored()
    {
        var (main, a, b, c, d) = await FourTabs();

        main.MoveTab(b, 99);
        Assert.Equal([a, c, d, b], main.Tabs.ToArray());

        main.MoveTab(b, -5);
        Assert.Equal([b, a, c, d], main.Tabs.ToArray());

        var stranger = new PlaceholderTabViewModel(T.Config, new TableRef(null, "x"));
        main.MoveTab(stranger, 1);
        Assert.Equal([b, a, c, d], main.Tabs.ToArray());
    }

    [Fact]
    public async Task MoveTab_ToItsOwnIndex_ChangesNothing()
    {
        var (main, a, b, c, d) = await FourTabs();
        var changes = 0;
        main.Tabs.CollectionChanged += (_, _) => changes++;

        main.MoveTab(c, 2);

        Assert.Equal([a, b, c, d], main.Tabs.ToArray());
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task ClosingATab_AfterAReorder_StillReturnsToTheTabActiveBeforeIt()
    {
        var (main, a, b, c, d) = await FourTabs();
        main.ActiveTab = b;
        main.ActiveTab = d;   // history: b, d

        main.MoveTab(b, 3);   // a c d b: b is no longer next to d
        main.MoveTab(a, 2);   // c d a b
        await main.CloseTabCommand.ExecuteAsync(d);

        Assert.Same(b, main.ActiveTab);   // the one active before d, not its new neighbour
        Assert.Equal([c, a, b], main.Tabs.ToArray());
    }

    [Fact]
    public async Task MoveTab_DoesNotTouchTheActivationHistory()
    {
        var (main, a, b, c, d) = await FourTabs();
        main.ActiveTab = a;
        main.ActiveTab = c;   // history: a, c

        main.MoveTab(d, 0);
        main.MoveTab(b, 0);   // moving other tabs never counts as activating them
        await main.CloseTabCommand.ExecuteAsync(c);

        Assert.Same(a, main.ActiveTab);
    }

    [Fact]
    public async Task MoveTab_WritesTheNewOrderToTheSession_AndRestartKeepsIt()
    {
        var main = Saving();
        var a = await AddTable(main, "customers", activate: false);
        var b = await AddTable(main, "orders", activate: false);
        var c = await AddTable(main, "items");
        main.PersistSession();
        Assert.Equal(["customers", "orders", "items"], SessionStore.Load().Session!.Tabs.Select(t => t.Table));

        main.MoveTab(a, 2);   // orders items customers
        main.PersistSession();

        var saved = SessionStore.Load().Session!;
        Assert.Equal(["orders", "items", "customers"], saved.Tabs.Select(t => t.Table));
        Assert.Equal(1, saved.ActiveIndex);   // the active tab (items) moved one place left

        var again = NewMain();
        again.UseTableTabs(T.Fx.Sessions);
        again.UseTabSession(SessionStore, saved);
        again.SessionSaveDelay = TimeSpan.FromMinutes(5);
        again.RestoreTabs();
        Assert.Equal(["orders", "items", "customers"], again.Tabs.Select(t => t.Title.Split(' ').Last()));
        Assert.Equal("items", again.ActiveTab!.Title.Split(' ').Last());
        _ = (b, c);
    }

    [Fact]
    public async Task MoveTab_SchedulesTheSessionSave()
    {
        var main = Saving();
        var a = await AddTable(main, "customers", activate: false);
        await AddTable(main, "orders");
        main.SessionSaveDelay = TimeSpan.FromMilliseconds(40);

        main.MoveTab(a, 1);

        await WaitFor(() => SessionStore.Load().Session is { Tabs: [{ Table: "orders" }, { Table: "customers" }] });
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition(), "timed out");
    }

    // ---- drop position ----

    private static readonly (double Left, double Width)[] Strip = [(0, 100), (100, 300), (400, 100), (500, 200)];

    [Theory]
    [InlineData(0, 10, 0)]      // pointer on its own left half: stays
    [InlineData(0, 140, 0)]     // not yet past the centre of the next tab (250)
    [InlineData(0, 260, 1)]     // past the centre of tab 1
    [InlineData(0, 460, 2)]     // past the centres of tabs 1 and 2
    [InlineData(0, 5000, 3)]    // far right: last
    [InlineData(3, 5, 0)]       // far left: first
    [InlineData(3, 440, 2)]     // between tab 1 (centre 250) and tab 2 (centre 450)... left of 450: stops before it
    [InlineData(3, 460, 3)]
    [InlineData(1, -50, 0)]
    public void TargetIndex_CountsTheOtherTabsWhoseCentreIsLeftOfThePointer(int dragged, double x, int expected) =>
        Assert.Equal(expected, TabReorder.TargetIndex(Strip, dragged, x));

    [Fact]
    public void TargetIndex_IsStableAfterTheMoveItAskedFor()
    {
        // 0 dragged to 1: tab 1 now starts at 0 (width 300) and the dragged one (100) at 300; the same pointer must say "1" again
        var after = new (double Left, double Width)[] { (0, 300), (300, 100), (400, 100), (500, 200) };
        Assert.Equal(1, TabReorder.TargetIndex(after, 1, 260));
    }

    // ---- mouse ----

    private static async Task Pump(int rounds = 8)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private static TabItem HeaderOf(MainWindow window, object tab) =>
        window.FindControl<TabControl>("DocTabs")!.GetVisualDescendants().OfType<TabItem>().First(i => ReferenceEquals(i.DataContext, tab));

    private static Point Center(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static Border Marker(MainWindow window) =>
        window.FindControl<TabControl>("DocTabs")!.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TabDropMarker");

    [AvaloniaFact]
    public async Task DraggingATabOverANeighbour_ShowsTheLine_AndReordersOnRelease_KeepingItSelected()
    {
        var (main, a, b, c, d) = await FourTabs();
        main.ActiveTab = c;
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var from = Center(window, HeaderOf(window, a));
        var to = Center(window, HeaderOf(window, c)) + new Point(20, 0);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(12, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        await Pump(3);
        Assert.Equal([a, b, c, d], main.Tabs.ToArray());   // nothing moves while the button is down
        Assert.True(Marker(window).IsVisible);             // the line shows where it will land
        Assert.Contains("dragging", HeaderOf(window, a).Classes);
        window.MouseUp(to, MouseButton.Left);
        await Pump();

        Assert.Equal([b, c, a, d], main.Tabs.ToArray());
        Assert.Same(a, main.ActiveTab);   // pressing a tab selects it, like a click
        Assert.False(Marker(window).IsVisible);
        Assert.DoesNotContain("dragging", HeaderOf(window, a).Classes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DraggingATabToTheLeft_PutsItBeforeTheTabUnderThePointer()
    {
        var (main, a, b, c, d) = await FourTabs();
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var from = Center(window, HeaderOf(window, d));
        var to = Center(window, HeaderOf(window, b)) - new Point(30, 0);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from - new Point(15, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        await Pump(3);
        window.MouseUp(to, MouseButton.Left);
        await Pump();

        Assert.Equal([a, d, b, c], main.Tabs.ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task MovingTabs_WithTheWindowShown_KeepsTheSelection_OfTheMovedTabAndOfOthers()
    {
        var (main, a, b, _, _) = await FourTabs();
        main.ActiveTab = a;
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();
        var active = new List<string?>();
        main.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ActiveTab)) active.Add(main.ActiveTab?.Title); };
        var tabs = window.FindControl<TabControl>("DocTabs")!;

        main.MoveTab(a, 3);   // the selected tab itself
        await Pump();
        Assert.Same(a, tabs.SelectedItem);
        main.MoveTab(b, 3);   // a tab across the selected one
        await Pump();

        Assert.Same(a, tabs.SelectedItem);
        Assert.Same(a, main.ActiveTab);
        Assert.Empty(active);   // never the neighbour, not even for a moment (that would load it)
        window.Close();
    }


    [AvaloniaFact]
    public async Task PressingTheCloseButton_AndMoving_DoesNotDragTheTab()
    {
        var (main, a, b, c, d) = await FourTabs();
        main.ActiveTab = b;   // the close button of the selected tab is the one that takes clicks
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var close = HeaderOf(window, b).GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("close"));
        var p = Center(window, close);
        window.MouseDown(p, MouseButton.Left);
        window.MouseMove(p + new Point(40, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(p + new Point(200, 0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(p + new Point(200, 0), MouseButton.Left);
        await Pump();

        Assert.Equal([a, b, c, d], main.Tabs.ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingATab_WithoutMoving_SelectsItAndReordersNothing()
    {
        var (main, a, b, c, d) = await FourTabs();
        main.ActiveTab = d;
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var p = Center(window, HeaderOf(window, b));
        window.MouseDown(p, MouseButton.Left);
        window.MouseMove(p + new Point(2, 1), RawInputModifiers.LeftMouseButton);   // under the drag threshold
        window.MouseUp(p + new Point(2, 1), MouseButton.Left);
        await Pump();

        Assert.Equal([a, b, c, d], main.Tabs.ToArray());
        Assert.Same(b, main.ActiveTab);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ReleasingFarOutsideTheStrip_CancelsTheDrag()
    {
        var (main, a, b, c, d) = await FourTabs();
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var from = Center(window, HeaderOf(window, a));
        var away = Center(window, HeaderOf(window, c)) + new Point(0, 400);   // well below the strip, over the tab's content
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(30, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(away, RawInputModifiers.LeftMouseButton);
        await Pump(3);
        Assert.False(Marker(window).IsVisible);
        window.MouseUp(away, MouseButton.Left);
        await Pump();
        window.MouseMove(Center(window, HeaderOf(window, d)), RawInputModifiers.None);   // no button: no drag
        await Pump(3);

        Assert.Equal([a, b, c, d], main.Tabs.ToArray());
        Assert.DoesNotContain("dragging", HeaderOf(window, a).Classes);
        window.Close();
    }
}
