using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

// What the tab's view binds to beyond the inputs and the loading state: commands, the key bar as the chosen key schema
// shapes it, the inline errors and the texts of the controls.
public sealed partial class DocumentTabViewModel : IDocumentGridHost
{
    public const string FilterTip = "Applied after reading: the read is still billed and a page can come back short or empty.";
    public const string CopyAsSqlUnavailableText = "Not available for DynamoDB. Export as JSON or CSV.";
    public const string EditUnavailableText = "Editing DynamoDB items is not available yet.";
    public const string LastPageTip = "This is the last page: the read is finished.";
    public const string FirstPageTip = "This is the first page.";

    /// <summary>The sort operators offered, after "no condition" (position i + 1 is <c>(SortOp)i</c>).</summary>
    public static IReadOnlyList<string> SortOpChoices { get; } = ["No condition", "=", "<", "<=", ">", ">=", "between", "begins with"];

    // ---- commands ----

    // Concurrent runs are allowed on purpose: a newer read supersedes the running one, and a button that greys out while
    // reading would need a reason tooltip for a state that lasts a second.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Read() => ApplyAsync();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Reload() => RefreshAsync();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Next() => NextPageAsync();

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Previous() => PreviousPageAsync();

    [RelayCommand]
    private void AddFilter() => Filters.Add(new DocumentFilterEditor());

    [RelayCommand]
    private void RemoveFilter(DocumentFilterEditor? filter)
    {
        if (filter is not null) Filters.Remove(filter);
    }

    // ---- the key bar ----

    /// <summary>The index picker is worth showing: the table has at least one index.</summary>
    public bool ShowIndexPicker => IndexChoices.Count > 1;

    /// <summary>The keys of what is read: the chosen index, else the table. Empty until described.</summary>
    private IReadOnlyList<KeyAttribute> ChosenKeys =>
        Description is not { } d ? []
        : string.IsNullOrEmpty(IndexName) ? d.Keys
        : d.Indexes.FirstOrDefault(i => string.Equals(i.Name, IndexName, StringComparison.Ordinal))?.Keys ?? d.Keys;

    /// <summary>The label of the partition value box: the key attribute's name once described.</summary>
    public string PartitionLabel => ChosenKeys.FirstOrDefault(k => k.Role == KeyRole.Partition)?.Name ?? "Partition key";

    /// <summary>The sort key of the chosen key schema, or null when it has none (the sort fields are then hidden).</summary>
    public string? SortKeyName => ChosenKeys.FirstOrDefault(k => k.Role == KeyRole.Sort)?.Name;

    public bool HasSortKey => SortKeyName is not null;

    /// <summary>The position of <see cref="SortOp"/> in <see cref="SortOpChoices"/> (0 = no condition).</summary>
    public int SortOpChoice
    {
        get => SortOp is { } op ? (int)op + 1 : 0;
        set => SortOp = value <= 0 || value >= SortOpChoices.Count ? null : (SortOp)(value - 1);
    }

    /// <summary>A sort operator is chosen: its value box is shown.</summary>
    public bool HasSortCondition => SortOp is not null;

    /// <summary>Between is chosen: the upper bound box is shown.</summary>
    public bool IsBetween => SortOp == Core.Documents.SortOp.Between;

    public string? IndexError => FieldErrors.GetValueOrDefault("Index");
    public string? PartitionError => FieldErrors.GetValueOrDefault("Partition");
    public string? SortError => FieldErrors.GetValueOrDefault("Sort");
    public string? Sort2Error => FieldErrors.GetValueOrDefault("Sort2");

    partial void OnSortOpChanged(SortOp? value)
    {
        OnPropertyChanged(nameof(SortOpChoice));
        OnPropertyChanged(nameof(HasSortCondition));
        OnPropertyChanged(nameof(IsBetween));
    }

    partial void OnFieldErrorsChanged(IReadOnlyDictionary<string, string> value)
    {
        OnPropertyChanged(nameof(IndexError));
        OnPropertyChanged(nameof(PartitionError));
        OnPropertyChanged(nameof(SortError));
        OnPropertyChanged(nameof(Sort2Error));
    }

    /// <summary>The key bar follows the chosen key schema; a sort condition the new schema cannot have is dropped, as its
    /// boxes are hidden and its error would sit under nothing.</summary>
    private void OnKeySchemaChanged()
    {
        OnPropertyChanged(nameof(ShowIndexPicker));
        OnPropertyChanged(nameof(PartitionLabel));
        OnPropertyChanged(nameof(SortKeyName));
        OnPropertyChanged(nameof(HasSortKey));
        if (Description is not null && !HasSortKey) SortOp = null;
    }

    // ---- paging and states ----

    /// <summary>Why Next is off (its tooltip says so while it is dimmed), or what it does.</summary>
    public string NextPageTip => CanNext ? "Read the next page" : _applied is null ? "Read the table first." : LastPageTip;

    public string PreviousPageTip => CanPrevious ? "Read the previous page again" : FirstPageTip;

    /// <summary>The first read of the tab is running: nothing to show yet.</summary>
    public bool ShowFirstRead => IsLoading && Rows.Count == 0 && !NotLoaded;

    partial void OnCanNextChanged(bool value) => OnPropertyChanged(nameof(NextPageTip));

    partial void OnCanPreviousChanged(bool value) => OnPropertyChanged(nameof(PreviousPageTip));

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowFirstRead));

    partial void OnRowsChanged(System.Collections.ObjectModel.ObservableCollection<RowViewModel> value)
    {
        OnPropertyChanged(nameof(ShowFirstRead));
        RowsReplaced();
    }

    partial void OnNotLoadedChanged(bool value) => OnPropertyChanged(nameof(ShowFirstRead));

    // ---- the grid's cell menu ----

    string IDocumentGridHost.CopyAsSqlDisabledReason => CopyAsSqlUnavailableText;

    string IDocumentGridHost.EditDisabledReason => EditUnavailableText;

    /// <summary>The grid shows the items in their order, one row each, so a row index is an item index.</summary>
    public string ItemsJson(IReadOnlyList<int> rows)
    {
        var items = rows.Where(r => r >= 0 && r < Items.Count).Select(r => Items[r]).ToList();
        if (items.Count == 1) return DocumentValueFormat.ItemToJson(items[0], indented: true);
        return "[" + string.Join(",", items.Select(i => "\n" + Indent(DocumentValueFormat.ItemToJson(i, indented: true)))) + (items.Count > 0 ? "\n" : "") + "]";

        static string Indent(string json) => "  " + json.ReplaceLineEndings("\n  ");
    }
}
