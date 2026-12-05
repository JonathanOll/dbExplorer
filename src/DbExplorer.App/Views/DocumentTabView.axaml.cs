using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// A document table's tab: key bar, filters, the item grid, the cursor pager, the item viewer and the Structure sub-tab. All
/// logic is in the view model; this only passes the grid's row on, sizes the viewer's column and uses the clipboard.
/// </summary>
public partial class DocumentTabView : UserControl
{
    private const double DefaultPanelWidth = 360, PanelMinWidth = 240;

    private DocumentTabViewModel? _tab;
    // The width the user dragged the panel to: kept while it is closed, so it opens again as it was.
    private double _panelWidth = DefaultPanelWidth;

    public DocumentTabView()
    {
        InitializeComponent();
        ItemsGrid.SelectedRowsChanged += (_, _) =>
        {
            if (_tab is not null) _tab.SelectedRowIndex = ItemsGrid.CurrentRowIndex;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_tab is not null) _tab.PropertyChanged -= OnTabChanged;
        _tab = DataContext as DocumentTabViewModel;
        if (_tab is not null) _tab.PropertyChanged += OnTabChanged;
        SizePanel();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentTabViewModel.ShowItemViewer)) SizePanel();
    }

    // A hidden panel's column must give its width back to the grid: a pixel column keeps its width even when empty.
    private void SizePanel()
    {
        var column = Body.ColumnDefinitions[2];
        if (_tab?.ShowItemViewer == true)
        {
            column.MinWidth = PanelMinWidth;
            column.Width = new GridLength(_panelWidth);
        }
        else
        {
            if (column.ActualWidth >= PanelMinWidth) _panelWidth = column.ActualWidth;
            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }
    }

    private async void OnCopyItemJson(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_tab?.SelectedItem is { } item) await CopyAsync(item.ToJson());
        }
        catch (Exception)
        {
            // A clipboard held by another program: nothing was copied and there is nothing else to undo.
        }
    }

    private async void OnCopyStructureRow(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is DocumentStructureRow { CopyText: { } text }) await CopyAsync(text);
        }
        catch (Exception)
        {
            // as above
        }
    }

    private async void OnCopyNodeValue(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is ItemNodeViewModel node) await CopyAsync(node.CopyText());
        }
        catch (Exception)
        {
            // as above
        }
    }

    private async void OnCopyNodeJson(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is ItemNodeViewModel node) await CopyAsync(node.CopyJson());
        }
        catch (Exception)
        {
            // as above
        }
    }

    private Task CopyAsync(string text) =>
        TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? clipboard.SetTextAsync(text) : Task.CompletedTask;
}
