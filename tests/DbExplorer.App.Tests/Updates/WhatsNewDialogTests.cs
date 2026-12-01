using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Tests.Updates;

public class WhatsNewDialogTests
{
    private static WhatsNewDialog Open(WhatsNewViewModel vm)
    {
        var window = new WhatsNewDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static bool ShowsText(Window window, string text) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible);

    [AvaloniaFact]
    public void Shows_TheGroupsTheirEntriesAndTheScopeChips_ButNoEmptyGroup()
    {
        var vm = new WhatsNewViewModel(
            [new ChangelogRelease("1.0.5", null, [new("feat", "editor", "Ctrl+click opens a view"), new("fix", null, "Grid no longer flickers")])],
            "o/r", from: null);

        var window = Open(vm);

        Assert.Equal("What's new in 1.0.5", window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("h2")).Text);
        Assert.True(ShowsText(window, "New"));
        Assert.True(ShowsText(window, "Fixed"));
        Assert.False(ShowsText(window, "Faster"));
        Assert.True(ShowsText(window, "Ctrl+click opens a view"));
        Assert.True(ShowsText(window, "editor"));
        window.Close();
    }

    [AvaloniaFact]
    public void CloseButton_IsTheDefaultAndCancelButton_AndHasTheFocus_AndClosesTheWindow()
    {
        var vm = new WhatsNewViewModel([new ChangelogRelease("1.0.5", null, [new("feat", null, "A")])], "o/r", from: null);
        var window = Open(vm);
        var close = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Close");

        Assert.True(close.IsDefault);
        Assert.True(close.IsCancel);
        Assert.True(close.IsFocused);

        var closed = false;
        window.Closed += (_, _) => closed = true;
        close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(closed);
    }

    [AvaloniaFact]
    public void OlderLine_ShowsOnlyWhenEntriesWereCut()
    {
        var many = Enumerable.Range(0, WhatsNewViewModel.MaxEntries + 2).Select(i => new ChangelogEntry("feat", null, $"e {i}")).ToArray();
        var window = Open(new WhatsNewViewModel([new ChangelogRelease("1.0.5", null, many)], "o/r", from: null));

        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "2 older changes" && b.IsEffectivelyVisible);
        window.Close();
    }
}
