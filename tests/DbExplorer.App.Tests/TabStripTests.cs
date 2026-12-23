using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

public class TabStripTests
{
    [AvaloniaFact]
    public void SelectedTab_KeepsItsFullWidth_WhenTabsShrink()
    {
        var tabs = new TabControl { ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new TabStripPanel()) };
        for (var i = 0; i < 8; i++) tabs.Items.Add(new TabItem { Header = new Border { Width = 200, Height = 20 } });
        var window = new Window { Width = 800, Height = 200, Content = tabs };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var items = tabs.Items.Cast<TabItem>().ToArray();
        Assert.True(items[5].Bounds.Width < 200);

        tabs.SelectedIndex = 5;
        Dispatcher.UIThread.RunJobs();

        Assert.True(items[5].Bounds.Width >= 200);
        Assert.True(items[0].Bounds.Width < 200);
        Assert.True(items.Sum(t => t.Bounds.Width) <= 800 + items.Length); // layout rounds each tab up
        window.Close();
    }
}
