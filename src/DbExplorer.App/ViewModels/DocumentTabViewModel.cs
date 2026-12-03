using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Config;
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

    // ---- saved between runs (session.json) ----

    public const string DroppedFiltersText = "Some saved filters were not understood and were dropped.";

    // Armed only by Restore (the session restore), never by the restored flag: a closed tab reopened is not a request to read.
    private bool _reloadWhenSelected;

    /// <summary>The tab as the session file keeps it: connection, table and filter bar; never items, a cursor or the description.</summary>
    public SavedTab ToSavedState()
    {
        var spec = CurrentSpec();
        return new SavedTab(SavedTabKind.Document, Connection.Id, Table: Table, Document: new SavedDocumentQuery(
            spec.Index,
            string.IsNullOrEmpty(spec.PartitionText) ? null : spec.PartitionText,
            spec.Sort?.Op.ToString(),
            spec.Sort?.Text,
            spec.Sort?.Text2,
            spec.Filters.Count == 0 ? null : spec.Filters.Select(f => new SavedDocumentFilter(f.Name, f.Op.ToString(), f.Value, f.Type)).ToList()));
    }

    /// <summary>
    /// A tab of the last run, not loaded: it neither connects, describes nor reads until F5 or Read. A filter or sort operator
    /// this build does not know is dropped and the tab says so (<see cref="DroppedFiltersText"/>); the rest is kept.
    /// </summary>
    public static DocumentTabViewModel Restore(ConnectionConfig config, SavedTab saved, DocumentTabHooks hooks)
    {
        var query = saved.Document ?? new SavedDocumentQuery();
        var dropped = false;
        DocumentSortSpec? sort = null;
        if (!string.IsNullOrEmpty(query.SortOp))
        {
            if (TryParseName<SortOp>(query.SortOp, out var op)) sort = new DocumentSortSpec(op, query.SortText ?? "", query.SortText2);
            else dropped = true;
        }
        var filters = new List<DocumentFilterSpec>();
        foreach (var filter in query.Filters ?? [])
        {
            // A null entry or name comes from a hand-edited file: the JSON reader does not enforce the annotations.
            if (filter is null || !TryParseName<FilterOp>(filter.Op, out var op))
            {
                dropped = true;
                continue;
            }
            filters.Add(new DocumentFilterSpec(filter.Name ?? "", op, filter.Value, string.IsNullOrEmpty(filter.Type) ? "S" : filter.Type));
        }

        var spec = new DocumentQuerySpec(string.IsNullOrWhiteSpace(query.Index) ? null : query.Index, query.PartitionText ?? "", sort, filters);
        var tab = new DocumentTabViewModel(config, saved.Table!, hooks, spec, restored: true)
        {
            _reloadWhenSelected = !string.IsNullOrWhiteSpace(spec.PartitionText),
        };
        if (dropped) tab.PageHint = DroppedFiltersText;
        return tab;
    }

    /// <summary>
    /// The shell selected this tab. A Query tab restored from the last run reads once, on its first selection, when the user
    /// opted in (<c>ReloadRestoredQueries</c>); every other tab does nothing. Never throws.
    /// </summary>
    public Task OnSelectedAsync(bool reloadRestoredQueries)
    {
        if (!_reloadWhenSelected || _started || !reloadRestoredQueries) return Task.CompletedTask;
        _reloadWhenSelected = false;
        return RefreshAsync();
    }

    // Exact names only: Enum.TryParse also takes "42", "1" or "Eq, Lt" and returns some operator for them.
    private static bool TryParseName<T>(string? name, out T value) where T : struct, Enum =>
        Enum.TryParse(name, ignoreCase: false, out value) && Enum.IsDefined(value)
        && string.Equals(value.ToString(), name, StringComparison.Ordinal);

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
