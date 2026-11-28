using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// Shows one complete cell value (a long text, a JSON document, a binary as hex) in a window of its own, selectable and copyable,
/// because a grid cell shows only its first line. What is shown comes from <see cref="ValueViewerViewModel"/>. Code-built like
/// the other small dialogs, with the shared header and footer bands (resizable, so not <see cref="DialogShell"/>).
/// </summary>
public sealed class ValueViewerDialog : Window
{
    public ValueViewerDialog(string column, string value, bool isBinary)
    {
        var vm = new ValueViewerViewModel(column, value, isBinary);
        Title = column;
        Width = 680;
        Height = 460;
        MinWidth = 380;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var header = new DialogHeader { Icon = Icons.Find("IconColumn"), Title = vm.Column, Subtitle = vm.KindText };

        var box = new TextBox
        {
            Text = vm.Shown, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Classes = { "bare" },
            Margin = new Thickness(12, 8), Padding = new Thickness(8),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        if (Application.Current?.TryFindResource("DbxMonoFont", out var mono) == true && mono is FontFamily family) box.FontFamily = family;
        Avalonia.Automation.AutomationProperties.SetName(box, $"Value of {column}");
        var body = new Border { Child = box };
        body.Bind(Border.BackgroundProperty, body.GetResourceObservable("DbxContentBg"));

        // Like the other dialogs: the primary action first and default, Close last and the Escape button.
        var copy = DialogShell.Button("Copy", isDefault: true, primary: true);
        ToolTip.SetTip(copy, "Copy the original value to the clipboard (Enter)");
        var close = DialogShell.Button("Close", isCancel: true);
        ToolTip.SetTip(close, "Close (Esc)");
        copy.Click += async (_, _) =>
        {
            try
            {
                if (Clipboard is not { } clipboard) return;
                await clipboard.SetTextAsync(vm.CopyText);
                copy.Content = "Copied";
                await Task.Delay(1500);
                copy.Content = "Copy";
            }
            catch (Exception)
            {
                // a clipboard that is busy must not crash the app (async void handler)
            }
        };
        close.Click += (_, _) => Close();
        var footer = new DialogFooter
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { copy, close } },
        };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;
        Opened += (_, _) => box.Focus();
    }
}
