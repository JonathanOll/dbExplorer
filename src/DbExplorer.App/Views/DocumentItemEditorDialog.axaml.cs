using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AvaloniaEdit.Document;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// The item editor: typed DynamoDB JSON in a text editor, its errors under it, Save and Cancel. All logic is in
/// <see cref="DocumentItemEditorViewModel"/>; this only keeps the editor and the view model's text in step, moves the focus
/// and the caret, and closes the window.
/// </summary>
public partial class DocumentItemEditorDialog : Window
{
    private bool _syncing;

    public DocumentItemEditorDialog()
    {
        InitializeComponent();
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 2;
        Editor.TextChanged += OnEditorTextChanged;
        Opened += (_, _) => Editor.Focus();
        DataContextChanged += OnDataContextChanged;
    }

    public DocumentItemEditorDialog(DocumentItemEditorViewModel viewModel) : this() => DataContext = viewModel;

    private DocumentItemEditorViewModel? ViewModel => DataContext as DocumentItemEditorViewModel;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm) return;
        Editor.Text = vm.Text;
        vm.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        if (e.PropertyName == nameof(DocumentItemEditorViewModel.Text) && !string.Equals(Editor.Text, vm.Text, StringComparison.Ordinal))
        {
            // Replace through the document: the user's own text stays in the editor's undo history.
            _syncing = true;
            try { Editor.Document.Replace(0, Editor.Document.TextLength, new StringTextSource(vm.Text)); }
            finally { _syncing = false; }
        }
        else if (e.PropertyName == nameof(DocumentItemEditorViewModel.IsClosed) && vm.IsClosed)
        {
            Close(new DocumentItemEditResult(vm.Saved));
        }
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_syncing || ViewModel is not { } vm) return;
        vm.Text = Editor.Text;
    }

    // A click on an error puts the caret on its line and column.
    private void OnErrorSelected(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (ErrorList.SelectedItem is not DocumentEditorError { Line: > 0 } error) return;
            var line = Math.Min(error.Line, Editor.Document.LineCount);
            var column = Math.Max(1, error.Column);
            var docLine = Editor.Document.GetLineByNumber(line);
            Editor.CaretOffset = docLine.Offset + Math.Min(column - 1, docLine.Length);
            Editor.ScrollToLine(line);
            Editor.Focus();
            ErrorList.SelectedItem = null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // The text changed under the list: the next check rebuilds it.
        }
    }
}
