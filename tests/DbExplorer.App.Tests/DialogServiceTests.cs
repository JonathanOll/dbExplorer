using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace DbExplorer.App.Tests;

public class DialogServiceTests
{
    [AvaloniaFact]
    public void Confirm_OpensOverTheTopmostDialog_NotBesideIt()
    {
        // The Settings dialog is a modal of the main window; a question asked from it must be its child, or Settings stays usable.
        var main = new Window { Width = 400, Height = 300 };
        main.Show();
        var settings = new Window { Width = 300, Height = 200 };
        settings.Show(main);
        Dispatcher.UIThread.RunJobs();

        var answer = new DialogService(main).ConfirmAsync("Shortcut already used", "Use it here?");
        Dispatcher.UIThread.RunJobs();

        var confirm = Assert.Single(settings.OwnedWindows);
        Assert.Same(settings, confirm.Owner);
        Assert.DoesNotContain(confirm, main.OwnedWindows);

        confirm.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(answer.IsCompleted);
        settings.Close();
        main.Close();
    }
}
