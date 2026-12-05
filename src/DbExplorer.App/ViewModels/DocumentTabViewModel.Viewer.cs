using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Sessions;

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
        _structure ??= new DocumentStructureViewModel(Description, Description is null ? ErrorMessage : null, RefreshAsync,
            _sample, _sampleError, SampleAsync);

    private AttributeSample? _sample;
    private string? _sampleError;
    private CancellationTokenSource? _sampleCts;

    private void ClearSample()
    {
        if (_sample is null && _sampleError is null) return;
        _sample = null;
        _sampleError = null;
        StructureChanged();   // the describe may come back equal: no property change would rebuild the panel
    }

    /// <summary>
    /// The one read of the attribute sample, only on the user's request: a single Scan of the table (never the tab's index or
    /// filters) with <see cref="DocumentAttributeSample.Limit"/> items, no confirmation (it costs one ordinary page).
    /// A failure keeps the previous sample.
    /// </summary>
    public async Task SampleAsync()
    {
        if (Description is not { } description || _sampleCts is not null) return;
        var cts = _sampleCts = new CancellationTokenSource();
        var ct = cts.Token;
        DocumentSession? session = null;
        try
        {
            DocumentPage page;
            using (Busy($"Sampling {Table}…", cts))
            {
                session = await _hooks.ResolveSessionAsync(Config, ct);
                var client = session.Client;
                var request = new DocumentPageRequest(Table, null, null, [], null, DocumentAttributeSample.Limit);
                page = await Task.Run(() => client.ReadPageAsync(request, ct), ct).WaitAsync(ct);
            }

            var sample = DocumentAttributeSample.Build(Table, page.Items, page.Next is not null, description.Keys.Select(k => k.Name).ToList());
            session.SetSample(Table, sample);
            _sample = sample;
            _sampleError = null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && session is not { IsClosed: true })
        {
            // Cancelled by the user or the tab closing: the previous state stays and nothing is reported.
        }
        catch (Exception e) when (e is ObjectDisposedException || (e is OperationCanceledException && session is { IsClosed: true }))
        {
            _sampleError = ConnectionClosedText;
        }
        catch (Exception e)
        {
            _sampleError = ErrorText.Describe(e);
        }
        finally
        {
            _sampleCts = null;
            cts.Dispose();
            StructureChanged();
        }
    }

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
