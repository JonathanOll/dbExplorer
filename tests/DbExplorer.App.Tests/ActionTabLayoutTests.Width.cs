using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

public sealed partial class ActionTabLayoutTests
{
    [Fact]
    public async Task AWidenedTab_IsDirty_AndTheFileKeepsItsWidth()
    {
        var tab = await Saved("a");

        tab.Width = 1400;
        Assert.True(tab.IsLayoutDirty);
        await tab.SaveCommand.ExecuteAsync(null);

        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal(1400, again.Width);
        Assert.False(again.HasUnsavedWork);
    }

    [Fact]
    public void AWidth_StaysWithinItsBounds()
    {
        var tab = Open("a");
        tab.Width = 10;
        Assert.Equal(ActionSheet.MinWidth, tab.Width);
        tab.Width = 100_000;
        Assert.Equal(ActionSheet.MaxWidth, tab.Width);
    }

    [AvaloniaFact]
    public void DraggingTheRightEdge_WidensEveryStep_AndADoubleClickGoesBack()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        window.Width = 1600;
        Dispatcher.UIThread.RunJobs();
        try
        {
            Border Right(ActionStepView s) => s.GetVisualDescendants().OfType<Border>().First(b => b.Name == "ResizeRight");
            Point Edge(ActionStepView s)
            {
                var handle = Right(s);
                return handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
            }

            var before = CardOf(Steps(view)[1]).Bounds.Width;
            var from = Edge(Steps(view)[0]);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Vector(100, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(from + new Vector(100, 0), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            // The column is centred: its edge follows the pointer, so it grows on both sides.
            Assert.InRange(CardOf(Steps(view)[1]).Bounds.Width, before + 190, before + 210);

            var at = Edge(Steps(view)[0]);
            for (var i = 0; i < 2; i++)
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.Null(tab.Width);
        }
        finally
        {
            window.Close();
        }
    }
}
