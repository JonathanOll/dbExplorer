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

    private static async Task Pump()
    {
        for (var i = 0; i < 8; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private static TabItem HeaderOf(MainWindow window, object tab) =>
        window.FindControl<TabControl>("DocTabs")!.GetVisualDescendants().OfType<TabItem>().First(i => ReferenceEquals(i.DataContext, tab));

    [AvaloniaFact]
    public async Task Detach_TakesTheTabOffTheStrip_AndKeepsItOpenAndActive()
    {
        var (main, a, b, c) = await ThreeTabs();

        main.DetachTab(b);

        Assert.Equal([a, b, c], main.Tabs.ToArray());
        Assert.Equal([a, c], main.DockedTabs.ToArray());
        Assert.Equal([b], main.DetachedTabs.ToArray());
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
        Assert.Empty(main.DetachedTabs);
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
        Assert.Empty(main.DetachedTabs);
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

        await main.CloseAllTabsCommand.ExecuteAsync(null);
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
        Assert.Same(b, detached.Tab);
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
        Assert.Equal([b], main.DetachedTabs.ToArray());
    }

    [AvaloniaFact]
    public async Task DraggingATabOutOfTheWindow_DetachesIt()
    {
        var (main, _, b, _) = await ThreeTabs();
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var header = HeaderOf(window, b);
        var from = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        var outside = new Point(from.X + 40, -80);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(20, 0), RawInputModifiers.LeftMouseButton);   // the drag starts in the strip
        window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
        window.MouseUp(outside, MouseButton.Left);
        await Pump();

        Assert.Equal([b], main.DetachedTabs.ToArray());
        window.Close();
    }
}
