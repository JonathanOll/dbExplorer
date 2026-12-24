using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>Tabs moved to a window of their own: the two strips, the active tab, closing, and the windows.</summary>
public class TabDetachTests : ShellTestBase
{
    private async Task<(MainViewModel Main, TabViewModel A, TabViewModel B, TabViewModel C)> ThreeTabs()
    {
        var main = NewMain();
        var a = await AddTable(main, "a", activate: false);
        var b = await AddTable(main, "b", activate: false);
        var c = await AddTable(main, "c", activate: false);
        main.ActiveTab = b;
        return (main, a, b, c);
    }

    private static TabViewModel[] Floating(MainViewModel main) => main.FloatingGroups.SelectMany(g => g.Tabs).ToArray();

    private static MainWindow PlacedWindow(MainViewModel main) => new()
    {
        DataContext = main, Width = 1200, Height = 700,
        ToScreen = (w, p) => w.Position + new PixelPoint((int)p.X, (int)p.Y),
        ToClient = (w, p) => new Point(p.X - w.Position.X, p.Y - w.Position.Y),
    };

    private static Point Middle(Window window, object tab)
    {
        var strip = window is DetachedTabWindow floating ? floating.TabStrip : window.FindControl<TabControl>("DocTabs")!;
        var header = strip.GetVisualDescendants().OfType<TabItem>().First(i => ReferenceEquals(i.DataContext, tab));
        return header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
    }

    // Press on the tab, a first move along the strip (the drag starts), then on to the drop point of the same window.
    private static async Task Drag(Window window, object tab, Point to)
    {
        var from = Middle(window, tab);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(20, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        await Pump();
    }

    private static async Task Pump()
    {
        for (var i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    [AvaloniaFact]
    public async Task Detach_TakesTheTabOffTheStrip_AndKeepsItOpenAndActive()
    {
        var (main, a, b, c) = await ThreeTabs();

        main.DetachTab(b);

        Assert.Equal([a, b, c], main.Tabs.ToArray());
        Assert.Equal([a, c], main.DockedTabs.ToArray());
        Assert.Equal([b], Floating(main));
        Assert.Same(b, main.ActiveTab);
        Assert.NotNull(main.DockedSelection);
        Assert.NotSame(b, main.DockedSelection);

        main.ActivateDocked();
        Assert.Same(main.DockedSelection, main.ActiveTab);
    }

    [AvaloniaFact]
    public async Task Dock_PutsTheTabBackAtItsPlace()
    {
        var (main, a, b, c) = await ThreeTabs();
        main.DetachTab(b);

        main.DockTab(b);

        Assert.Equal([a, b, c], main.DockedTabs.ToArray());
        Assert.Empty(main.FloatingGroups);
        Assert.Same(b, main.DockedSelection);
        Assert.Same(b, main.ActiveTab);
    }

    [AvaloniaFact]
    public async Task ClosingADetachedTab_RemovesItEverywhere()
    {
        var (main, a, b, c) = await ThreeTabs();
        main.DetachTab(b);

        await main.CloseTabCommand.ExecuteAsync(b);

        Assert.Equal([a, c], main.Tabs.ToArray());
        Assert.Empty(main.FloatingGroups);
        Assert.Contains(main.ActiveTab, new[] { a, c });
    }

    [AvaloniaFact]
    public async Task CloseAll_AndTheTabWalk_LeaveDetachedTabsAlone()
    {
        var (main, _, b, _) = await ThreeTabs();
        main.DetachTab(b);
        main.ActivateDocked();

        main.NextTab();
        main.NextTab();
        Assert.NotSame(b, main.ActiveTab);

        await main.CloseAllTabsCommand.ExecuteAsync(main.ActiveTab);
        Assert.Equal([b], main.Tabs.ToArray());
        Assert.True(main.IsEmptyState);
    }

    [AvaloniaFact]
    public async Task TheWindowFollowsTheList_AndClosingItDocksTheTab()
    {
        var (main, a, b, c) = await ThreeTabs();
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        main.DetachTab(b);
        await Pump();
        var detached = Assert.Single(window.DetachedWindows);
        Assert.Same(b, detached.Group.Selection);
        Assert.True(detached.IsVisible);
        Assert.Same(detached, window.FrontWindow());

        detached.Close();
        await Pump();
        Assert.Empty(window.DetachedWindows);
        Assert.Equal([a, b, c], main.DockedTabs.ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClosingTheMainWindow_ClosesTheDetachedOnes()
    {
        var (main, _, b, _) = await ThreeTabs();
        var window = new MainWindow { DataContext = main };
        window.Show();
        main.DetachTab(b);
        await Pump();
        var detached = Assert.Single(window.DetachedWindows);

        window.Close();
        await Pump();

        Assert.False(detached.IsVisible);
        Assert.Equal([b], Floating(main));
    }

    [AvaloniaFact]
    public async Task DraggingATabOutOfTheWindow_DetachesIt()
    {
        var (main, _, b, _) = await ThreeTabs();
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        await Drag(window, b, new Point(300, -80));

        Assert.Equal([b], Floating(main));
        window.Close();
    }

    [AvaloniaFact]
    public async Task DraggingAFloatingTabOntoTheMainWindow_MergesItBack()
    {
        var (main, a, b, c) = await ThreeTabs();
        var window = PlacedWindow(main);
        window.Show();
        main.DetachTab(b);
        await Pump();
        var floating = Assert.Single(window.DetachedWindows);
        floating.Position = new PixelPoint(3000, 0);
        await Pump();

        // the middle of the main window, in the floating window's coordinates
        await Drag(floating, b, window.ToClient(floating, window.ToScreen(window, new Point(700, 400))));

        Assert.Empty(main.FloatingGroups);
        Assert.Empty(window.DetachedWindows);
        Assert.Equal([a, c, b], main.DockedTabs.ToArray());
        Assert.Equal([a, c, b], main.Tabs.ToArray());
        Assert.Same(b, main.ActiveTab);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DraggingATabOntoAFloatingWindow_JoinsItsStrip()
    {
        var (main, a, b, c) = await ThreeTabs();
        var window = PlacedWindow(main);
        window.Show();
        main.DetachTab(b);
        await Pump();
        var floating = Assert.Single(window.DetachedWindows);
        floating.Position = new PixelPoint(3000, 0);
        await Pump();

        await Drag(window, c, window.ToClient(window, window.ToScreen(floating, new Point(500, 300))));

        Assert.Single(window.DetachedWindows);
        Assert.Equal([b, c], floating.Group.Tabs.ToArray());
        Assert.Equal([a], main.DockedTabs.ToArray());
        Assert.Same(c, floating.Group.Selection);

        floating.Close();
        await Pump();
        Assert.Equal([a, b, c], main.DockedTabs.ToArray());
        window.Close();
    }
}
