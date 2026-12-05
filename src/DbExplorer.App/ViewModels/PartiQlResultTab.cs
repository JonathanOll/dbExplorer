using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting.PartiQl;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The result of one PartiQL statement: a grid that grows page after page (Load more), or the reason nothing ran. Cells are
/// the one-line text of each value; an attribute the item lacks is null, a stored NULL reads <c>NULL</c>.
/// </summary>
public sealed partial class PartiQlResultTab : ObservableObject, IResultTab
{
    public const string EmptyPageText = "No item in this page, but the read is not finished. Load more reads the next page.";
    public const string NotConfirmedText = "Not run: the scan was not confirmed.";
    public const string WriteNotConfirmedText = "Not run: the write was not confirmed.";

    private readonly DocumentColumns _known = new();
    private readonly List<DocumentItem> _items = [];
    private readonly IReadOnlyList<KeyAttribute> _keys;
    private readonly int _maxCellLength;
    private readonly Func<PartiQlResultTab, Task>? _loadMore;
    private bool _isWrite;
    private TimeSpan _duration;
    private double? _rcu;

    /// <param name="index">1-based position of the statement in the run.</param>
    /// <param name="result">The first page, or the refusal / error.</param>
    /// <param name="keys">Key attributes of the table, shown first; empty when the table is unknown.</param>
    /// <param name="notRun">The statement was not sent (a scan the user declined): not shown as a failure.</param>
    /// <param name="loadMore">What the Load more button does; the tab only guards against a second click.</param>
    public PartiQlResultTab(
        int index, PartiQlStatementResult result, IReadOnlyList<KeyAttribute> keys, int maxCellLength,
        bool notRun = false, Func<PartiQlResultTab, Task>? loadMore = null)
    {
        Index = index;
        StatementText = result.Statement.Text;
        StartOffset = result.Statement.Start;
        EndOffset = result.Statement.End;
        IsBlocked = result.Refused;
        IsNotRun = notRun;
        _keys = keys;
        _maxCellLength = maxCellLength;
        _loadMore = loadMore;
        _known.Reset(keys);

        ErrorText = result.Error;
        Header = $"{index} · {StatementResultViewModel.Preview(StatementText)}";
        ToolTipText = HasError ? $"{(IsBlocked ? "Refused" : IsNotRun ? "Not run" : "Failed")} · {StatementText}" : StatementText;
        AutomationName = HasError && !IsBlocked && !IsNotRun ? $"Failed: {Header}" : Header;

        if (result.Error is null) Append(result);
        else StatusText = IsBlocked ? "Blocked" : IsNotRun ? "Not run" : "Failed";
        RebuildColumns();
    }

    public int Index { get; }
    public string StatementText { get; }
    public int StartOffset { get; }
    public int EndOffset { get; }
    public string Header { get; }
    public string? ToolTipText { get; }
    public string AutomationName { get; }
    public string? ErrorText { get; }

    /// <summary>The statement was not sent because the user declined the scan.</summary>
    public bool IsNotRun { get; }

    public bool IsBlocked { get; }
    public bool HasError => ErrorText is not null;
    public bool ShowOk => false;
    public bool IsGrid => false;
    public bool ShowFailure => HasError && !IsBlocked && !IsNotRun;

    /// <summary>The session the statement ran on; Load more reads through it and does nothing once it is closed.</summary>
    internal DocumentSession? Session { get; set; }

    [ObservableProperty] private IReadOnlyList<ResultColumn> _columns = [];
    [ObservableProperty] private ObservableCollection<object?[]> _rows = [];
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isLoadingMore;

    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    [ObservableProperty] private bool _hasMore;

    /// <summary>The token of the next page; null once the read is over.</summary>
    internal string? NextToken { get; private set; }


    /// <summary>Reads the next page. A second click while one is loading is ignored.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_loadMore is null || IsLoadingMore || !HasMore) return;
        IsLoadingMore = true;
        try
        {
            await _loadMore(this);
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    /// <summary>Adds a page: rows appended, columns grown (the rows already shown are widened, never reordered).</summary>
    internal void Append(PartiQlStatementResult page)
    {
        _isWrite = page.Kind != PartiQlStatementKind.Select;
        _items.AddRange(page.Items);
        _duration += page.Duration;
        if (page.ConsumedCapacity is { } rcu) _rcu = (_rcu ?? 0) + rcu;
        NextToken = page.NextToken;
        HasMore = page.NextToken is not null;

        var before = _known.Names.Count;
        _known.Add(page.Items);
        if (_known.Names.Count != before)
        {
            RebuildColumns();
            Rows = new ObservableCollection<object?[]>(_items.Select(Row));
        }
        else
        {
            foreach (var item in page.Items) Rows.Add(Row(item));
        }
        StatusText = _isWrite ? WriteStatus() : BuildStatus(page.Items.Count);
    }

    /// <summary>A failed Load more: the rows stay, the status line says why, and the button can be pressed again.</summary>
    internal void FailMore(string message) => StatusText = $"Load more failed: {message}";

    /// <summary>A write has no rows, no grid and no Load more: one line with what it cost.</summary>
    private string WriteStatus()
    {
        List<string> parts = ["Done", $"{((long)_duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms"];
        if (_rcu is { } wcu) parts.Add($"{wcu.ToString("0.###", CultureInfo.InvariantCulture)} WCU");
        return string.Join(" · ", parts);
    }

    private string BuildStatus(int pageItems)
    {
        if (pageItems == 0 && HasMore) return EmptyPageText;
        List<string> parts = [Count(_items.Count), $"{((long)_duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms"];
        if (_rcu is { } rcu) parts.Add($"{rcu.ToString("0.###", CultureInfo.InvariantCulture)} RCU");
        if (HasMore) parts.Add("more available");
        return string.Join(" · ", parts);
    }

    private static string Count(int n) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} item{(n == 1 ? "" : "s")}";

    private void RebuildColumns() =>
        Columns = _known.Names.Select(name =>
        {
            var key = _keys.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal));
            return new ResultColumn(name, key?.Type ?? "", IsPrimaryKey: key is not null);
        }).ToList();

    private object?[] Row(DocumentItem item)
    {
        var names = _known.Names;
        var values = new object?[names.Count];
        for (var i = 0; i < names.Count; i++)
            values[i] = item.TryGet(names[i], out var value)
                ? DocumentTabViewModel.OneLine(DocumentValueFormat.CellText(value, _maxCellLength))
                : null;
        return values;
    }
}
