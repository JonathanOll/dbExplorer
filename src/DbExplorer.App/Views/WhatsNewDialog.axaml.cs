using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The What's new window: a scrollable list of the changes since the last version the user ran (content and wording in
/// <see cref="WhatsNewViewModel"/>). Code-behind only does what needs a visual: focus, keyboard scrolling, the link.
/// </summary>
public partial class WhatsNewDialog : Window
{
    private const double LineStep = 32;

    public WhatsNewDialog()
    {
        InitializeComponent();
        // The primary button has the focus: Enter and Esc close, and the keys below still move the list.
        Opened += (_, _) => CloseButton.Focus();
        KeyDown += OnKeyDown;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnOlderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is WhatsNewViewModel { ReleasesUrl: { } url }) ShellLauncher.OpenUrl(url);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Opening the releases page failed: {ex.Message}");
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var scroller = Scroller;
        var offset = scroller.Offset;
        var page = scroller.Viewport.Height * 0.9;
        var y = e.Key switch
        {
            Key.Down => offset.Y + LineStep,
            Key.Up => offset.Y - LineStep,
            Key.PageDown => offset.Y + page,
            Key.PageUp => offset.Y - page,
            Key.Home => 0,
            Key.End => scroller.Extent.Height,
            _ => double.NaN,
        };
        if (double.IsNaN(y)) return;
        scroller.Offset = new Avalonia.Vector(offset.X, Math.Max(0, y));
        e.Handled = true;
    }
}
