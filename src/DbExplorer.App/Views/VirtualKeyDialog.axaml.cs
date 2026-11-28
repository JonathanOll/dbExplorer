using Avalonia.Controls;
using Avalonia.Interactivity;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// Chooses the columns that identify a row of a table without a primary key. The rules (what "all columns" means,
/// which types are unusable, what the footer says) live in <see cref="VirtualKeyDialogViewModel"/>; this window only binds to them.
/// "Use this key" stays disabled until a choice is made. Closes with the chosen columns (<c>["*"]</c> = all) or null.
/// </summary>
public partial class VirtualKeyDialog : Window
{
    public VirtualKeyDialog() => InitializeComponent();

    public VirtualKeyDialog(VirtualKeyDialogViewModel viewModel) : this() => DataContext = viewModel;

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is VirtualKeyDialogViewModel { Result: { } result }) Close(result);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);
}
