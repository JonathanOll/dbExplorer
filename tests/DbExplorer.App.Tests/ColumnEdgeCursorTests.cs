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

/// <summary>The grab zone must be visible: the pointer shows the resize cursor over it, whatever is under the pointer.</summary>
public class ColumnEdgeCursorTests
{
    // ClientSort gives the name band a hand cursor, like the table tabs: the resize cursor has to win over it.
    [AvaloniaFact]
    public void NearABorder_TheResizeCursorWinsOverTheHandOfTheName()
    {
        var grid = new ResultGrid
        {
            ClientSort = true,
            Columns = [new ResultColumn("first"), new ResultColumn("second")],
            ItemsSource = new object?[][] { ["a", "b"] },
        };
        var window = new Window { Width = 700, Height = 300, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var header = grid.GetVisualDescendants().OfType<DataGridColumnHeader>().First(h => h.Content is not null && h.Bounds.Width > 0);

        InputElement Under(double x)
        {
            var at = header.TranslatePoint(new Point(x, header.Bounds.Height / 2), window)!.Value;
            window.MouseMove(at);
            Dispatcher.UIThread.RunJobs();
            return (InputElement)window.InputHitTest(at)!;
        }

        var near = Under(header.Bounds.Width - 7);
        Assert.Equal("SizeWestEast", near.Cursor?.ToString());

        var middle = Under(header.Bounds.Width / 2);
        Assert.Equal("Hand", middle.Cursor?.ToString());
        Assert.Equal("Hand", near.Cursor?.ToString());   // the element left behind has its own cursor back
        window.Close();
    }
}
