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

// The height of a step, by its bottom edge or the keyboard.
public sealed partial class ActionTabLayoutTests
{
    [Fact]
    public async Task AResizedStep_IsDirty_AndTheFileKeepsItsHeight()
    {
        var tab = await Saved("a", "b");

        tab.Cards[0].StepHeight = 320;
        Assert.True(tab.IsLayoutDirty);
        await tab.SaveCommand.ExecuteAsync(null);

        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal(320, again.Cards[0].StepHeight);
        Assert.Null(again.Cards[1].StepHeight);
        Assert.False(again.HasUnsavedWork);
    }

    [Fact]
    public void AHeight_StaysWithinItsBounds_AndCanBeAutomaticAgain()
    {
        var card = Open("a").Cards[0];
        card.StepHeight = 10;
        Assert.Equal(ActionCard.MinHeight, card.StepHeight);
        card.StepHeight = 100_000;
        Assert.Equal(ActionCard.MaxHeight, card.StepHeight);
        card.AutoHeightCommand.Execute(null);
        Assert.Null(card.StepHeight);
    }

    private static Point Edge(ActionStepView step, Window window)
    {
        var handle = step.GetVisualDescendants().OfType<Border>().First(b => b.Name == "ResizeBottom");
        return handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
    }

    private static Border CardOf(ActionStepView step) => step.GetVisualDescendants().OfType<Border>().First(b => b.Name == "Card");

    [AvaloniaFact]
    public void DraggingTheBottomEdge_ChangesTheHeight_EscapePutsItBack_AndADoubleClickIsAutomatic()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        try
        {
            var step = Steps(view)[0];
            var card = CardOf(step);
            var before = card.Bounds.Height;

            var from = Edge(step, window);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Vector(0, 150), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((int)Math.Round(card.Bounds.Height), tab.Cards[0].StepHeight);
            Assert.InRange(card.Bounds.Height, before + 100, before + 160);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(from + new Vector(0, 150), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(tab.Cards[0].StepHeight);
            Assert.Equal(before, card.Bounds.Height);

            tab.Cards[0].StepHeight = 300;
            Dispatcher.UIThread.RunJobs();
            var edge = Edge(step, window);
            for (var i = 0; i < 2; i++)
            {
                window.MouseDown(edge, MouseButton.Left);
                window.MouseUp(edge, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.Null(tab.Cards[0].StepHeight);
            Assert.Equal("ab", Order(tab));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ATallStep_GivesTheRoomToItsResultAndSql()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x",
            [Card("a", "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 200) SELECT i FROM n")]), null)!;
        var card = tab.Cards[0];
        await card.RunCommand.ExecuteAsync(null);
        card.IsSqlVisible = true;
        var (view, window) = Show(tab);
        try
        {
            card.StepHeight = 520;
            Dispatcher.UIThread.RunJobs();
            var step = Steps(view)[0];
            var box = CardOf(step);
            var grid = step.GetVisualDescendants().OfType<ResultGrid>().Single();
            Assert.Equal(520, box.Bounds.Height, 1.0);
            var bottom = grid.TranslatePoint(new Point(0, grid.Bounds.Height), box)!.Value.Y;
            Assert.InRange(bottom, 470, 520);   // fills the card, and scrolls inside it
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ShiftAltUpDown_ChangeTheHeightOfTheFocusedStep()
    {
        var tab = Open("a", "b");
        tab.Cards[0].StepHeight = 200;   // above the least height, which a one-line step is under
        var (view, window) = Show(tab);
        try
        {
            var step = Steps(view)[0];
            var height = CardOf(step).Bounds.Height;
            Assert.Equal(200, height);
            step.Focus(NavigationMethod.Tab);

            window.KeyPress(Key.Down, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal((int)Math.Round(height) + 40, tab.Cards[0].StepHeight);
            window.KeyPress(Key.Up, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowUp, null);
            Assert.Equal((int)Math.Round(height), tab.Cards[0].StepHeight);
            Assert.Equal("ab", Order(tab));
        }
        finally
        {
            window.Close();
        }
    }
}
