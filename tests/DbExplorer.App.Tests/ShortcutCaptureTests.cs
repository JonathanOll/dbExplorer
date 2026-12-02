using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests;

/// <summary>The key box of the Settings > Shortcuts page: what a key press gives, and what it must never reach.</summary>
[Collection(GlobalSettingsCollection.Name)]
public class ShortcutCaptureTests
{
    private static (Window Window, ShortcutCaptureBox Box, List<Gesture> Raised) Host()
    {
        var box = new ShortcutCaptureBox { Width = 120, Height = 24 };
        var raised = new List<Gesture>();
        box.Captured += (_, e) => raised.Add(e.Gesture);
        var window = new Window { Width = 300, Height = 200, Content = new StackPanel { Children = { new Button { Content = "Before" }, box } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, box, raised);
    }

    internal static void Click(Window window, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers mods)
    {
        window.KeyPressQwerty(key, mods);
        window.KeyReleaseQwerty(key, mods);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void CaptureBox_RaisesTheGesture_OnCtrlShiftK()
    {
        var (window, box, raised) = Host();

        Click(window, box);
        Assert.True(box.IsCapturing);
        Assert.Equal("Press keys...", box.ShownText);

        // The modifiers come first, one by one: the box waits for a real key.
        Press(window, PhysicalKey.ControlLeft, RawInputModifiers.Control);
        Press(window, PhysicalKey.ShiftLeft, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Empty(raised);
        Assert.True(box.IsCapturing);

        Press(window, PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.Equal([new Gesture("K", GestureModifiers.Ctrl | GestureModifiers.Shift)], raised);
        Assert.False(box.IsCapturing);
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureBox_IsAButton_ForScreenReaders_AndInvokeStartsTheCapture()
    {
        var (window, box, _) = Host();
        AutomationProperties.SetName(box, "Add a shortcut to Go to table");

        var peer = ControlAutomationPeer.CreatePeerForElement(box);

        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.Equal("Add a shortcut to Go to table", peer.GetName());
        Assert.True(peer.IsKeyboardFocusable());
        Assert.Equal("", peer.GetHelpText());
        var invoke = Assert.IsAssignableFrom<IInvokeProvider>(peer);

        invoke.Invoke();

        Assert.True(box.IsCapturing);
        // The prompt is spoken while the box waits for the keys.
        Assert.Equal(ShortcutCaptureBox.PromptText, peer.GetHelpText());
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureBox_AltGrLikeCtrlAlt_Key_RaisesCtrlAltGesture()
    {
        var (window, box, raised) = Host();

        Click(window, box);
        // Windows reports AltGr as Ctrl then Alt.
        Press(window, PhysicalKey.ControlLeft, RawInputModifiers.Control);
        Press(window, PhysicalKey.AltRight, RawInputModifiers.Control | RawInputModifiers.Alt);
        Press(window, PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Alt);

        Assert.Equal([new Gesture("E", GestureModifiers.Ctrl | GestureModifiers.Alt)], raised);
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureBox_Tab_MovesTheFocus_WhenNotCapturing()
    {
        var (window, box, raised) = Host();
        window.GetVisualDescendants().OfType<Button>().Single().Focus(NavigationMethod.Tab);

        Press(window, PhysicalKey.Tab, RawInputModifiers.None);

        Assert.True(box.IsFocused);
        Assert.NotNull(box.FocusAdorner); // keyboard focus draws the accent ring (README rule 7)
        Assert.False(box.IsCapturing);
        Assert.Empty(raised);
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureBox_LosingTheFocus_Cancels()
    {
        var (window, box, raised) = Host();
        Click(window, box);

        window.GetVisualDescendants().OfType<Button>().Single().Focus();
        Dispatcher.UIThread.RunJobs();

        Assert.False(box.IsCapturing);
        Assert.Empty(raised);
        window.Close();
    }

    [AvaloniaFact]
    public void CaptureBox_Escape_Cancels_AndDoesNotCloseTheDialog()
    {
        var service = new SettingsService(new AppSettings());
        var previous = SettingsService.Instance;
        SettingsService.Instance = service;
        try
        {
            var vm = new SettingsViewModel(new SettingsContext(service), "shortcuts") { SearchText = "short" };
            var dialog = new SettingsDialog { DataContext = vm };
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var page = (ShortcutsSettingsPage)vm.SelectedPage!;
            var box = dialog.GetVisualDescendants().OfType<ShortcutCaptureBox>().First(b => b.DataContext == page.Row("go.table"));
            var before = page.Row("go.table")!.Gestures.Select(g => g.Text).ToList();

            Click(dialog, box);
            Assert.True(box.IsCapturing);
            Press(dialog, PhysicalKey.Escape, RawInputModifiers.None);

            Assert.False(box.IsCapturing);
            Assert.True(dialog.IsVisible);
            Assert.Equal("short", vm.SearchText);
            Assert.Equal(before, page.Row("go.table")!.Gestures.Select(g => g.Text));

            // Out of capture, Escape is the dialog's again: it clears the search.
            Press(dialog, PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal("", vm.SearchText);
            dialog.Close();
        }
        finally
        {
            SettingsService.Instance = previous;
        }
    }
}
