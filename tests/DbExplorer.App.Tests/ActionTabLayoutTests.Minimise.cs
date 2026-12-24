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

// Minimising steps to their header.
public sealed partial class ActionTabLayoutTests
{
    [Fact]
    public async Task Minimising_IsDirty_IsSaved_AndKeepsTheSize()
    {
        var tab = await Saved("a", "b");
        var card = tab.Cards[0];
        card.StepHeight = 300;
        await tab.SaveCommand.ExecuteAsync(null);

        card.ToggleMinimisedCommand.Execute(null);
        Assert.True(card.IsMinimised);
        Assert.False(card.CanResizeHeight);
        Assert.True(tab.IsLayoutDirty);
        card.ToggleMinimisedCommand.Execute(null);
        Assert.False(tab.IsLayoutDirty);
        card.ToggleMinimisedCommand.Execute(null);
        await tab.SaveCommand.ExecuteAsync(null);

        var path = tab.FilePath!;
        await _main.CloseTabCommand.ExecuteAsync(tab);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.True(again.Cards[0].IsMinimised);
        Assert.False(again.Cards[1].IsMinimised);
        Assert.Equal(300, again.Cards[0].StepHeight);
        Assert.False(again.HasUnsavedWork);
    }

    [Fact]
    public void MinimiseAll_ThenRestoreAll()
    {
        var tab = Open("a", "b");
        tab.Cards[0].ToggleEnlargedCommand.Execute(null);
        tab.Cards[1].IsMinimised = true;
        Assert.Equal("Minimise all", tab.MinimiseToggleText);

        tab.ToggleAllMinimisedCommand.Execute(null);
        Assert.All(tab.Cards, c => Assert.True(c.IsMinimised));
        Assert.Null(tab.Enlarged);
        Assert.Equal("Restore all", tab.MinimiseToggleText);
        tab.ToggleAllMinimisedCommand.Execute(null);
        Assert.All(tab.Cards, c => Assert.False(c.IsMinimised));
    }

    [Fact]
    public async Task RunningAMinimisedStep_StaysMinimised_AndShowsTheError()
    {
        var tab = _main.OpenActionSheet(new ActionSheet("x", [Card("a"), Card("b", "SELECT * FROM nowhere")]), null)!;
        var (good, bad) = (tab.Cards[0], tab.Cards[1]);
        good.IsMinimised = bad.IsMinimised = true;

        await good.RunCommand.ExecuteAsync(null);
        await bad.RunCommand.ExecuteAsync(null);

        Assert.True(good.IsMinimised);
        Assert.False(good.ShowsResults);
        Assert.True(good.ShowsStatusInHeader);
        Assert.False(good.ShowsFailureInHeader);
        Assert.True(bad.IsMinimised);
        Assert.True(bad.ShowsFailureInHeader);
        Assert.False(bad.ShowsStatusInHeader);
        Assert.Contains("nowhere", bad.FailureText);

        good.IsMinimised = false;
        Assert.True(good.ShowsResults);
        bad.ClearResultsCommand.Execute(null);
        Assert.False(bad.ShowsFailureInHeader);
    }

    [AvaloniaFact]
    public void AMinimisedStep_TakesItsHeaderHeight_KeepsItsWidth_AndComesBack()
    {
        var tab = Open("a", "b", "c");
        tab.Cards[0].StepHeight = 300;
        var (view, window) = Show(tab);
        try
        {
            var step = Steps(view)[0];
            var before = step.Bounds.Size;
            var neighbour = Steps(view)[1].Bounds.Height;

            tab.Cards[0].IsMinimised = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(step.Bounds.Height < 80, $"{step.Bounds.Height}");
            Assert.Equal(before.Width, step.Bounds.Width);
            Assert.Equal(neighbour, Steps(view)[1].Bounds.Height);   // not squashed, nor stretched to the old height
            Assert.False(step.GetVisualDescendants().OfType<Border>().First(b => b.Name == "ResizeBottom").IsVisible);

            step.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Down, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
            Assert.Equal(300, tab.Cards[0].StepHeight);

            tab.Cards[0].IsMinimised = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before.Height, step.Bounds.Height);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TheChevron_ADoubleClick_AndTheKeys_Minimise()
    {
        var tab = Open("a", "b");
        var (view, window) = Show(tab);
        try
        {
            var step = Steps(view)[0];
            var header = Header(step, window);
            window.MouseDown(header, MouseButton.Left);
            window.MouseUp(header, MouseButton.Left);
            window.MouseDown(header, MouseButton.Left);
            window.MouseUp(header, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(tab.Cards[0].IsMinimised);

            var chevron = step.GetVisualDescendants().OfType<Button>().First(b => b.Name == "Minimise");
            var at = chevron.TranslatePoint(new Point(chevron.Bounds.Width / 2, chevron.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(tab.Cards[0].IsMinimised);

            step.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.M, RawInputModifiers.Alt, PhysicalKey.M, "m");
            Assert.True(tab.Cards[0].IsMinimised);
            Assert.False(tab.Cards[1].IsMinimised);
            window.KeyPress(Key.M, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.M, "M");
            Assert.All(tab.Cards, c => Assert.True(c.IsMinimised));
            window.KeyPress(Key.M, RawInputModifiers.Alt | RawInputModifiers.Shift, PhysicalKey.M, "M");
            Assert.All(tab.Cards, c => Assert.False(c.IsMinimised));
        }
        finally
        {
            window.Close();
        }
    }
}
