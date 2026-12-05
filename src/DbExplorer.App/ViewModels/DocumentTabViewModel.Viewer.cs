using CommunityToolkit.Mvvm.ComponentModel;

namespace DbExplorer.App.ViewModels;

// The Structure sub-tab and the item viewer beside the grid: both show what the tab already holds (the cached describe,
// the items of the page) and read nothing by themselves.
public sealed partial class DocumentTabViewModel
{
    public const string NoItemSelectedText = "Select an item to read its attributes.";

    private DocumentStructureViewModel? _structure;

    /// <summary>The grid row the user is on (set by the view from the grid's selection); -1 when none.</summary>
    [ObservableProperty] private int _selectedRowIndex = -1;

    /// <summary>The item viewer panel is open beside the grid.</summary>
    [ObservableProperty] private bool _showItemViewer;

    [ObservableProperty] private DocumentItemViewModel? _selectedItem;

    /// <summary>The cached describe as the Structure sub-tab shows it; its Reload is F5.</summary>
    public DocumentStructureViewModel Structure =>
        _structure ??= new DocumentStructureViewModel(Description, Description is null ? ErrorMessage : null, RefreshAsync);

    /// <summary>A row is selected: the viewer has an item to show.</summary>
    public bool CanShowItem => SelectedItem is not null;

    /// <summary>What the viewer says instead of an item; null when it shows one.</summary>
    public string? ItemViewerHint => SelectedItem is null ? NoItemSelectedText : null;

    partial void OnSelectedRowIndexChanged(int value)
    {
        UpdateSelectedItem();
        RaiseEditingState();
    }

    partial void OnSelectedItemChanged(DocumentItemViewModel? value)
    {
        OnPropertyChanged(nameof(CanShowItem));
        OnPropertyChanged(nameof(ItemViewerHint));
    }

    partial void OnErrorMessageChanged(string? value) => StructureChanged();

    private void StructureChanged()
    {
        _structure = null;
        OnPropertyChanged(nameof(Structure));
    }

    /// <summary>A new page replaced the rows: the old row number means another item now, so the selection goes.</summary>
    private void RowsReplaced()
    {
        if (SelectedRowIndex == -1) UpdateSelectedItem();
        else SelectedRowIndex = -1;
    }

    private void UpdateSelectedItem()
    {
        var index = SelectedRowIndex;
        SelectedItem = index >= 0 && index < Items.Count ? new DocumentItemViewModel(Items[index]) : null;
    }
}
