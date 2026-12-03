using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// A document table (DynamoDB) opened in its own tab: one page of items at a time, read by Scan or by Query from the filter
/// bar. Nothing is read without a user action: Apply, F5, Next and Previous are the only reads, and a big Scan asks first.
/// Loading, paging and the texts shown live in <c>DocumentTabViewModel.Loading.cs</c>.
/// </summary>
public sealed partial class DocumentTabViewModel : TabViewModel
{
    public const string NotLoadedText = "Not loaded. Press F5 to read.";

    private readonly DocumentTabHooks _hooks;
    private readonly bool _restored;

    // ---- query inputs ----

    /// <summary>The index read from; null (or blank) reads the table itself.</summary>
    [ObservableProperty] private string? _indexName;

    /// <summary>The partition key value as typed; blank means Scan.</summary>
    [ObservableProperty] private string _partitionText = "";

    /// <summary>The sort key operator; null means no sort condition, whatever the sort boxes hold.</summary>
    [ObservableProperty] private SortOp? _sortOp;

    [ObservableProperty] private string _sortText = "";

    /// <summary>The upper bound, used only by <see cref="Core.Documents.SortOp.Between"/>.</summary>
    [ObservableProperty] private string _sortText2 = "";

    /// <summary>The planner's messages after the last Apply, keyed as <see cref="DocumentQueryError.Field"/>.</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, string> _fieldErrors = new Dictionary<string, string>();

    /// <param name="spec">The filter bar to start from (a restored tab, a reopened query); null starts with a plain Scan.</param>
    /// <param name="restored">A tab restored from the last run: it shows <see cref="NotLoadedText"/> and neither connects,
    /// describes nor reads until <see cref="RefreshAsync"/> or <see cref="ApplyAsync"/>.</param>
    public DocumentTabViewModel(
        ConnectionConfig config, string table, DocumentTabHooks hooks, DocumentQuerySpec? spec = null, bool restored = false)
        : base(config)
    {
        Table = table;
        _hooks = hooks;
        _restored = restored;
        _notLoaded = restored;
        _statusText = restored ? NotLoadedText : "";
        if (spec is not null)
        {
            _indexName = spec.Index;
            _partitionText = spec.PartitionText;
            if (spec.Sort is { } sort)
            {
                _sortOp = sort.Op;
                _sortText = sort.Text;
                _sortText2 = sort.Text2 ?? "";
            }
            foreach (var filter in spec.Filters) Filters.Add(DocumentFilterEditor.From(filter));
        }
    }

    public ConnectionConfig Config => Connection;

    public string Table { get; }

    public override string Title => Table;

    public override string IconKey => "IconTable";

    public ObservableCollection<DocumentFilterEditor> Filters { get; } = [];

    /// <summary>What can be read: the table itself first (<see cref="IndexName"/> null), then each index. Empty until described.</summary>
    public IReadOnlyList<string> IndexChoices =>
        Description is { } d ? [Table, .. d.Indexes.Select(i => i.Name)] : [];

    /// <summary>
    /// The position of <see cref="IndexName"/> in <see cref="IndexChoices"/> (0 = the table), for a picker: an index may
    /// share the table's name, so the choice is told by position, not by text. -1 (no choice) until described: a picker bound
    /// while its list is empty drops a 0, and would not take the same 0 again once the list arrives.
    /// </summary>
    public int IndexChoice
    {
        get
        {
            if (Description is not { } d) return -1;
            if (string.IsNullOrEmpty(IndexName)) return 0;
            var at = d.Indexes.ToList().FindIndex(i => string.Equals(i.Name, IndexName, StringComparison.Ordinal));
            return at < 0 ? 0 : at + 1;
        }
        set
        {
            if (Description is not { } d || value < 0 || value > d.Indexes.Count) return;
            IndexName = value == 0 ? null : d.Indexes[value - 1].Name;
        }
    }

    /// <summary>
    /// The filter bar as a spec: what Apply plans and what a saved tab keeps. The sort condition exists only once an
    /// operator is chosen, and its second value only for Between (the planner would read a leftover upper bound).
    /// </summary>
    public DocumentQuerySpec CurrentSpec()
    {
        var sort = SortOp is { } op ? new DocumentSortSpec(op, SortText, op == Core.Documents.SortOp.Between ? SortText2 : null) : null;
        return new DocumentQuerySpec(
            string.IsNullOrWhiteSpace(IndexName) ? null : IndexName,
            PartitionText,
            sort,
            Filters.Select(f => f.ToSpec()).ToList());
    }

    partial void OnIndexNameChanged(string? value)
    {
        OnPropertyChanged(nameof(IndexChoice));
        OnKeySchemaChanged();
    }

    private void SetFieldErrors(IReadOnlyList<DocumentQueryError> errors)
    {
        var byField = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var error in errors) byField.TryAdd(error.Field, error.Message);
        FieldErrors = byField;
        for (var i = 0; i < Filters.Count; i++) Filters[i].Error = byField.GetValueOrDefault($"Filter{i}");
    }
}
