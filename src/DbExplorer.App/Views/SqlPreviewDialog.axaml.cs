using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>Lists the statements a save would run (display only) with their count and kinds; Apply or Cancel.</summary>
public partial class SqlPreviewDialog : Window
{
    // Cancel is the default and focused button: a stray Enter or Space must never execute writes. Apply is a deliberate click, Tab
    // or Ctrl+Enter.
    public SqlPreviewDialog()
    {
        InitializeComponent();
        Opened += (_, _) => CancelButton.Focus();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    public SqlPreviewDialog(IReadOnlyList<string> statements, string target) : this() =>
        DataContext = new SqlPreviewViewModel(statements, target);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Control) return;
        e.Handled = true;
        Close(true);
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is not { } clipboard || DataContext is not SqlPreviewViewModel vm) return;
        try
        {
            await clipboard.SetTextAsync(vm.CopyText);
            CopyButton.Content = "Copied";
            await Task.Delay(1500);
            CopyButton.Content = "Copy SQL";
        }
        catch (Exception)
        {
            // a clipboard that is busy must not break the review
        }
    }
}
