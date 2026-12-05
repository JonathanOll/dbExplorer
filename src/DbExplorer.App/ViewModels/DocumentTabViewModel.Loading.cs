using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.App.Settings;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

public sealed partial class DocumentTabViewModel
{
    public const string ScanCancelledText = "Scan cancelled.";
    public const string ConnectionClosedText = "The connection was closed. Press F5 to reconnect and read again.";
    public const string EmptyPageWithCursorText = "No matches on this page, but the read is not finished: press Next to keep reading.";
    public const string ShortPageText = "This page is short: the filter is applied after reading.";
    public const string NoItemsText = "No items";

    /// <summary>The read behind the rows on screen: what Next and Previous replay with another cursor.</summary>
    private sealed record AppliedRead(string ModeText, DocumentMode Mode, DocumentPageRequest Request);

    private enum Move { First, Next, Previous }

    private readonly DocumentCursorStack _cursors = new();
    private readonly DocumentColumns _columns = new();
    // Items returned by each page since page 1 (index 0 is page 1): the Query running total.
    private readonly List<int> _pageCounts = [];
    private AppliedRead? _applied;
    private CancellationTokenSource? _loadCts;
    private int _loadVersion;
    // Bumped by every move of the cursor stack: a load that failed undoes its own move only if nothing moved it since.
    private int _cursorMoves;
    private bool _started;

    [ObservableProperty] private ObservableCollection<RowViewModel> _rows = [];
    [ObservableProperty] private IReadOnlyList<DocumentItem> _items = [];
    [ObservableProperty] private IReadOnlyList<ResultColumn> _gridColumns = [];
    [ObservableProperty] private TableDescription? _description;
    [ObservableProperty] private string _modeText = "";
    [ObservableProperty] private string _totalText = "";
    [ObservableProperty] private string _statusText;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _pageHint;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _notLoaded;
    [ObservableProperty] private bool _canNext;
    [ObservableProperty] private bool _canPrevious;
    [ObservableProperty] private int _pageNumber = 1;

    /// <summary>
    /// The first load of a tab the user just opened (the shell calls it when the tab is selected); idempotent. A restored tab
    /// does nothing here: it waits for F5 or Apply.
    /// </summary>
    public Task EnsureLoadedAsync() => _restored || _started ? Task.CompletedTask : ApplyAsync();

    /// <summary>Plans the filter bar, asks before a big Scan, and reads page 1. Never throws.</summary>
    public Task ApplyAsync() => LoadAsync(Move.First, forceDescribe: false);

    /// <summary>F5: describes the table again (keys, indexes and size may have changed), then like <see cref="ApplyAsync"/>.</summary>
    public Task RefreshAsync() => LoadAsync(Move.First, forceDescribe: true);

    /// <summary>Reads the page after this one. Never asks the Scan guard: the user already agreed to this read.</summary>
    public Task NextPageAsync() => _applied is not null && _cursors.CanGoNext ? LoadAsync(Move.Next, false) : Task.CompletedTask;

    /// <summary>Reads the page before this one again (there is no page cache: items may have changed).</summary>
    public Task PreviousPageAsync() => _applied is not null && _cursors.CanGoBack ? LoadAsync(Move.Previous, false) : Task.CompletedTask;

    /// <summary>Stops the running load; the rows on screen stay and nothing is reported.</summary>
    public void Cancel()
    {
        _loadCts?.Cancel();
        _sampleCts?.Cancel();
    }

    /// <summary>The tab was closed: stops its load.</summary>
    public void Close()
    {
        Cancel();
        _writeCts?.Cancel();
    }

    partial void OnItemsChanged(IReadOnlyList<DocumentItem> value) => RaiseEditingState();

    partial void OnDescriptionChanged(TableDescription? value)
    {
        RaiseEditingState();
        OnPropertyChanged(nameof(IndexChoices));
        OnPropertyChanged(nameof(IndexChoice));
        OnKeySchemaChanged();
        StructureChanged();
    }

    private async Task LoadAsync(Move move, bool forceDescribe)
    {
        _started = true;
        _loadCts?.Cancel();   // the superseded load disposes its own source when it ends
        var cts = _loadCts = new CancellationTokenSource();
        var ct = cts.Token;
        var version = ++_loadVersion;
        bool Current() => version == _loadVersion;
        // Captured now: what is typed while the session opens belongs to the next Apply.
        var spec = move == Move.First ? CurrentSpec() : null;
        Action? undo = null;
        DocumentSession? session = null;
        IsLoading = true;
        try
        {
            DocumentPageRequest request;
            DocumentReadPlan? plan = null;
            using (Busy($"Reading {Table}…", cts))
            {
                session = await _hooks.ResolveSessionAsync(Config, ct);
                if (move == Move.First)
                {
                    var described = await session.DescribeAsync(Table, ct, forceDescribe);
                    if (!Current()) return;
                    if (forceDescribe) ClearSample();   // F5 starts the table over, as the session's describe cache does
                    Description = described;
                }
            }

            if (move == Move.First)
            {
                plan = DocumentQueryPlanner.Plan(Description!, spec!);
                SetFieldErrors(plan.Errors);
                if (plan.FirstRequest is not { } first)
                {
                    // An inline error: nothing is sent, the rows stay, and a banner about an earlier read would mislead.
                    ErrorMessage = null;
                    return;
                }

                // A Scan on an index reads the index, not the table: its own size is the cost (the table's when unknown).
                var index = ReadIndex(first.Index);
                var size = index?.SizeBytes ?? Description!.SizeBytes;
                if (ScanGuard.NeedsConfirmation(plan.Mode, size, SettingsService.Instance.Current.Data.ScanConfirmMegabytes))
                {
                    var confirmed = await _hooks.Dialogs.ConfirmAsync(new ConfirmRequest(
                        "Scan table", ScanGuard.ConfirmMessage(Table, size!.Value, first.Index), "Scan", Tone: DialogTone.Danger));
                    if (!Current() || ct.IsCancellationRequested) return;
                    if (!confirmed)
                    {
                        StatusText = ScanCancelledText;
                        ErrorMessage = null;
                        return;
                    }
                }
                request = first;
            }
            else
            {
                // The stack moves now so the request has its cursor; a read that does not land moves it back.
                var cursor = move == Move.Next ? _cursors.Advance() : _cursors.Back();
                var moved = ++_cursorMoves;
                undo = () =>
                {
                    if (_cursorMoves != moved) return;
                    _cursorMoves++;
                    if (move == Move.Next) _cursors.Back();
                    else _cursors.Advance();
                };
                request = DocumentQueryPlanner.WithCursor(_applied!.Request, cursor);
            }

            DocumentPage page;
            using (Busy($"Reading {Table}…", cts))
            {
                // The client may do synchronous work before its first await: keep it off the UI thread.
                var client = session.Client;
                page = await Task.Run(() => client.ReadPageAsync(request, ct), ct).WaitAsync(ct);
            }
            if (!Current())
            {
                // Superseded after the page landed: a newer load that stopped early (an input error, a declined Scan)
                // never touched the stack, so this move must be taken back like a failed one.
                undo?.Invoke();
                return;
            }

            undo = null;
            _cursorMoves++;
            if (plan is not null)
            {
                _applied = new AppliedRead(plan.ModeText, plan.Mode, request);
                _cursors.Reset();
                _columns.Reset(Description!.Keys);
                GridColumns = [];
                _pageCounts.Clear();
            }
            _cursors.Record(page.Next);
            Show(page);
        }
        catch (Exception) when (!Current())
        {
            undo?.Invoke();   // superseded by a newer load, which owns everything else
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            undo?.Invoke();   // cancelled by the user or the tab closing: not a failure
        }
        // Closing the session cancels its shared describe: that surfaces as a cancellation the tab did not ask for.
        catch (Exception e) when (e is ObjectDisposedException || (e is OperationCanceledException && session is { IsClosed: true }))
        {
            undo?.Invoke();
            Fail(ConnectionClosedText);
        }
        catch (Exception e)
        {
            undo?.Invoke();
            Fail(ErrorText.Describe(e));
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
            cts.Dispose();
            if (Current()) IsLoading = false;
        }
    }

    private void Fail(string message)
    {
        ErrorMessage = message;
        NotLoaded = false;
    }

    /// <summary>Puts a page on screen: rows replaced, columns grown, paging and texts updated.</summary>
    private void Show(DocumentPage page)
    {
        var applied = _applied!;
        _columns.Add(page.Items);
        var names = _columns.Names;
        if (GridColumns.Count != names.Count) GridColumns = BuildColumns(names);

        var rows = BuildRows(page.Items, names);

        var pageIndex = _cursors.PageNumber - 1;
        if (_pageCounts.Count > pageIndex) _pageCounts.RemoveRange(pageIndex, _pageCounts.Count - pageIndex);
        _pageCounts.Add(page.Items.Count);

        Items = page.Items;
        Rows = rows;
        PageNumber = _cursors.PageNumber;
        CanNext = _cursors.CanGoNext;
        CanPrevious = _cursors.CanGoBack;
        ModeText = applied.ModeText;
        TotalText = applied.Mode == DocumentMode.Query
            ? $"{Count(_pageCounts.Sum(), "item")} so far"
            : (ReadIndex(applied.Request.Index)?.ItemCount ?? Description?.ItemCount) is { } estimate
                ? $"about {estimate.ToString("N0", CultureInfo.InvariantCulture)} (AWS estimate)"
                : "";
        PageHint = page.Next is not null && page.Items.Count == 0 ? EmptyPageWithCursorText
            : page.Next is not null && page.Items.Count < page.ScannedCount ? ShortPageText
            : page.Items.Count == 0 ? NoItemsText
            : null;
        StatusText = BuildStatus(applied, page);
        ErrorMessage = null;
        NotLoaded = false;
    }

    private static ObservableCollection<RowViewModel> BuildRows(IReadOnlyList<DocumentItem> items, IReadOnlyList<string> names)
    {
        var maxLength = SettingsService.Instance.Current.Results.MaxCellLength;
        var rows = new ObservableCollection<RowViewModel>();
        foreach (var item in items)
        {
            var values = new object?[names.Count];
            for (var i = 0; i < names.Count; i++) values[i] = CellValue(item, names[i], maxLength);
            rows.Add(new RowViewModel(values));
        }
        return rows;
    }

    /// <summary>The description of the index a request reads; null for the table itself.</summary>
    private IndexDescription? ReadIndex(string? name) =>
        name is null ? null : Description?.Indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.Ordinal));

    private string BuildStatus(AppliedRead applied, DocumentPage page)
    {
        var returned = page.Items.Count;
        List<string> parts = [applied.ModeText, $"page {PageNumber}", Count(returned, "item")];
        if (applied.Request.Filters.Count > 0)
            parts.Add($"read {page.ScannedCount.ToString("N0", CultureInfo.InvariantCulture)}, returned {returned.ToString("N0", CultureInfo.InvariantCulture)}");
        if (page.ConsumedCapacity is { } rcu) parts.Add($"{rcu.ToString("0.###", CultureInfo.InvariantCulture)} RCU");
        return string.Join(" · ", parts);
    }

    private IReadOnlyList<ResultColumn> BuildColumns(IReadOnlyList<string> names)
    {
        var keys = Description?.Keys ?? [];
        return names.Select(name =>
        {
            var key = keys.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.Ordinal));
            return new ResultColumn(name, key?.Type ?? "", IsPrimaryKey: key is not null);
        }).ToList();
    }

    /// <summary>
    /// A grid cell: "" for an attribute the item does not have, null for a NULL (the grid shows its null label), otherwise the
    /// one-line cell text. The item itself keeps the full value for the viewer.
    /// </summary>
    private static object? CellValue(DocumentItem item, string name, int maxLength)
    {
        if (!item.TryGet(name, out var value)) return "";
        if (value is DocNull) return null;
        return OneLine(DocumentValueFormat.CellText(value, maxLength));
    }

    /// <summary>
    /// Each CR, LF and tab becomes one space: a grid row is one line, and replacing char for char keeps the length the
    /// truncation was measured on.
    /// </summary>
    internal static string OneLine(string text) =>
        text.AsSpan().IndexOfAny('\r', '\n', '\t') < 0
            ? text
            : string.Create(text.Length, text, static (span, source) =>
            {
                for (var i = 0; i < source.Length; i++) span[i] = source[i] is '\r' or '\n' or '\t' ? ' ' : source[i];
            });

    private static string Count(int n, string noun) =>
        $"{n.ToString("N0", CultureInfo.InvariantCulture)} {noun}{(n == 1 ? "" : "s")}";

    private IDisposable Busy(string text, CancellationTokenSource cts) =>
        _hooks.Status?.Busy(text, () => cts.Cancel()) ?? NoScope.Instance;

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();
        public void Dispose() { }
    }
}
