using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Querying;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>What a table tab needs from the shell.</summary>
/// <param name="ResolveSession">Returns the live session of the tab's connection (reopening it when it was closed),
/// or null when the connection no longer exists. Used by Reload after Disconnect or a config edit.</param>
/// <param name="OpenTable">Opens a table in a new tab, optionally with column filters (<c>column -&gt; filter text</c>).</param>
/// <param name="Dialogs">Prompts of the editing flow (SQL preview, save/discard, virtual key). Without it nothing can be saved.</param>
/// <param name="GetConfig">The live application config (virtual keys live in it). Without it a private empty one is used.</param>
/// <param name="SetVirtualKey">Stores a virtual key in the config and saves it; false when it could not be saved (kept for this session).</param>
/// <param name="Switch">Lets the tab switch between the members of its connection's group; without it the tab never switches.
/// When given, Reload resolves the session through it too, so it follows the connection the tab was switched to.</param>
/// <param name="Status">The status bar: a save or a row count shows there with its Cancel button. Without it they still run, uncancellable by the user.</param>
public sealed record TableTabHooks(
    Func<CancellationToken, Task<Session?>> ResolveSession,
    Func<Session, TableRef, IReadOnlyDictionary<string, string>?, Task> OpenTable,
    IEditDialogs? Dialogs = null,
    Func<AppConfig>? GetConfig = null,
    Func<Guid, TableRef, string[], bool>? SetVirtualKey = null,
    GroupSwitchHooks? Switch = null,
    ProductionGuard? Guard = null,
    StatusModel? Status = null);

/// <summary>
/// A table (or view) opened in its own tab: one page of rows at a time, with per-column filters, a raw WHERE,
/// server-side sort, on-demand count and foreign-key navigation. All queries run server-side through
/// <see cref="TableDataLoader"/>; a failing query leaves the previous rows in place and shows <see cref="ErrorMessage"/>.
/// </summary>
public sealed partial class TableTabViewModel : TabViewModel, ITableGridActions
{
    public const int PageSize = 200;
    public const string ConnectionClosedMessage = "Connection closed. Reload to reconnect.";

    /// <summary>The query behind the rows on screen: what paging, refresh and count reuse.</summary>
    private sealed record AppliedQuery(IReadOnlyList<ColumnFilter> Filters, string? RawWhere, SortSpec? Sort);

    private readonly TableHookState _hooks;
    private Session _session;
    private AppliedQuery? _applied;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _countCts;
    private int _loadVersion;

    [ObservableProperty] private ObservableCollection<RowViewModel> _rows = new();
    [ObservableProperty] private IReadOnlyList<ColumnInfo> _columns = [];
    [ObservableProperty] private IReadOnlyList<ResultColumn> _gridColumns = [];
    [ObservableProperty] private TableInfo? _info;
    [ObservableProperty] private StructureViewModel _structure = StructureViewModel.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _needsReload;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private int _pageIndex;
    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private long? _totalCount;
    [ObservableProperty] private string? _rawWhere;
    [ObservableProperty] private SortSpec? _sort;
    [ObservableProperty] private string _elapsedText = "";

    public TableTabViewModel(Session session, TableRef table, TableTabHooks? hooks = null) : base(session.Config)
    {
        _session = session;
        _hooks = new TableHookState(hooks);
        Table = table;
        UseSession(session);
    }

    /// <summary>
    /// A tab restored from the last run: it knows its connection and table but connects and queries nothing until
    /// <see cref="EnsureLoadedAsync"/> (the shell calls it when the tab is first selected). Until then it holds a session
    /// stand-in with no schema, which no operation reaches. Set <see cref="ColumnFilters"/>, <see cref="RawWhere"/> and
    /// <see cref="Sort"/> before the first load.
    /// </summary>
    public TableTabViewModel(ConnectionConfig config, TableRef table, TableTabHooks? hooks = null)
        : this(new Session(config, DriverFactory.For(config.Kind), []), table, hooks)
    {
        _isDeferred = true;
    }

    public TableRef Table { get; }

    /// <summary>True for a restored tab that has not loaded yet (it shows nothing until it is selected).</summary>
    public bool IsDeferred => _isDeferred;

    private bool _isDeferred;
    private Task? _deferredLoad;

    /// <summary>
    /// First load of a restored tab: connects (through the shell, so the tree follows) and runs the saved query, like Reload.
    /// Idempotent: later calls return the same task. A connection that cannot be reached leaves the usual error with the
    /// Reload button. Never throws.
    /// </summary>
    public Task EnsureLoadedAsync()
    {
        if (!_isDeferred) return _deferredLoad ?? Task.CompletedTask;
        _isDeferred = false;
        OnPropertyChanged(nameof(IsDeferred));
        return _deferredLoad = ReloadAsync();
    }

    public override string Title => $"{Connection.Name} · {Table.Name}";
    public override string TabTitle => $"{Table.Name} · {Connection.Name}";

    public bool IsView => Info?.IsView ?? false;

    /// <summary>
    /// Filter-box text per column name (see <see cref="FilterParser"/> for the syntax). Not observable: after changing
    /// it in code call <see cref="NotifyFiltersChanged"/> so the filter row repaints. Nothing is queried until
    /// <see cref="ApplyFiltersAsync"/> runs.
    /// </summary>
    public Dictionary<string, string> ColumnFilters { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised (with the column index) when something asks the view to scroll to and select a column.</summary>
    public event Action<int>? FocusColumnRequested;

    /// <summary>Zero-based index of the column in <see cref="Columns"/> (and in every row's values), or null.</summary>
    public int? FindColumn(string name)
    {
        var columns = Columns;
        for (var i = 0; i < columns.Count; i++)
            if (string.Equals(columns[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    /// <summary>Asks the view to scroll to and select the column (used by the column jump). False when there is none.</summary>
    public bool FocusColumn(string name)
    {
        if (FindColumn(name) is not { } index) return false;
        FocusColumnRequested?.Invoke(index);
        return true;
    }

    /// <summary>Asks the view to scroll to the column at <paramref name="index"/>.</summary>
    public void RequestFocusColumn(int index)
    {
        if (index >= 0 && index < Columns.Count) FocusColumnRequested?.Invoke(index);
    }

    public string RangeText
    {
        get
        {
            if (Rows.Count == 0) return "No rows";
            var from = PageIndex * PageSize + 1;
            var text = $"Rows {from:N0}–{from + Rows.Count - 1:N0}";
            return TotalCount is { } total ? $"{text} of {total:N0}" : text;
        }
    }

    // ---- loading and paging ----

    /// <summary>
    /// Runs the query described by the filter boxes, the raw WHERE and the current sort, from the first page.
    /// Also the initial load. Never throws: failures set <see cref="ErrorMessage"/> and keep the previous rows.
    /// </summary>
    public async Task LoadAsync()
    {
        if (_isDeferred)   // restored and not loaded yet (F5, Apply): the first load connects first
        {
            await EnsureLoadedAsync();
            return;
        }
        if (_deferredLoad is { IsCompleted: false } first) await first;   // still connecting: no table info to query with yet
        if (_deferredLoad is not null && Info is null)
        {
            // A restored tab whose first load did not get a real session: retry the reconnect, not a query on the stand-in.
            await ReloadAsync();
            return;
        }
        if (!await ConfirmLeaveAsync()) return;
        await RunAsync(CurrentInputs(Sort), 0);
    }

    /// <summary>Same as <see cref="LoadAsync"/>: explicit apply (Enter in a filter box, the apply button).</summary>
    [RelayCommand]
    public Task ApplyFiltersAsync() => LoadAsync();

    /// <summary>Re-runs the query behind the rows on screen, on the same page (the filter boxes are not re-read).</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (_applied is not { } q)
        {
            await LoadAsync();
            return;
        }
        if (!await ConfirmLeaveAsync()) return;
        await RunAsync(q, PageIndex);
    }

    [RelayCommand(CanExecute = nameof(CanGoToNextPage))]
    public async Task NextPage()
    {
        if (!HasNextPage || _applied is not { } q || !await ConfirmLeaveAsync()) return;
        await RunAsync(q, PageIndex + 1);
    }

    [RelayCommand(CanExecute = nameof(CanGoToPreviousPage))]
    public async Task PrevPage()
    {
        if (PageIndex <= 0 || _applied is not { } q || !await ConfirmLeaveAsync()) return;
        await RunAsync(q, PageIndex - 1);
    }

    /// <summary>Sort on the column: none → ascending → descending → none. Switching column starts ascending.</summary>
    [RelayCommand]
    public async Task ToggleSortAsync(string column)
    {
        if (FindColumn(column) is not { } index || !await ConfirmLeaveAsync()) return;
        var name = Columns[index].Name;
        SortSpec? next = Sort switch
        {
            { } s when string.Equals(s.Column, name, StringComparison.OrdinalIgnoreCase) =>
                s.Descending ? null : new SortSpec(name, true),
            _ => new SortSpec(name, false),
        };
        var basis = _applied ?? CurrentInputs(null);
        await RunAsync(basis with { Sort = next }, 0);
    }

    /// <summary>
    /// Total rows matching the query on screen. Runs only when asked (never on load); returns -1 when it failed
    /// (the reason is in <see cref="ErrorMessage"/>).
    /// </summary>
    [RelayCommand]
    public async Task<long> CountAsync()
    {
        if (Info is not { } info)
        {
            SetError(TableMissingMessage());
            return -1;
        }

        var applied = _applied ?? CurrentInputs(Sort);
        var session = _session;
        CancelCount();   // a second count replaces the first
        var cts = _countCts = new CancellationTokenSource();
        try
        {
            using var busy = _hooks.Busy($"Counting the rows of {Table.Name}…", cts.Cancel);
            var total = await TableDataLoader.CountAsync(session, ToQuery(info, applied, 0), cts.Token);
            if (cts.IsCancellationRequested) return -1;
            if (ReferenceEquals(_session, session) && (_applied is null || ReferenceEquals(_applied, applied)))
            {
                TotalCount = total;
            }
            return total;
        }
        catch (Exception) when (cts.IsCancellationRequested)
        {
            return -1;   // cancelled by the user, a reload or the tab closing: not a failure
        }
        catch (ObjectDisposedException)
        {
            SetClosed();
            return -1;
        }
        catch (Exception e)
        {
            SetError(ErrorText.Describe(e));
            return -1;
        }
        finally
        {
            if (ReferenceEquals(_countCts, cts)) _countCts = null;
            cts.Dispose();   // its own run is over: nothing holds the token any more
        }
    }

    private void CancelCount() => _countCts?.Cancel();

    /// <summary>The tab was closed: stops its page load and row count (a save never runs then: closing asks first and refuses while saving).</summary>
    public void Close()
    {
        _loadCts?.Cancel();
        CancelCount();
    }

    // ---- filters ----

    public string GetFilter(string column) => ColumnFilters.GetValueOrDefault(column) ?? "";

    public void SetFilter(string column, string text)
    {
        if (string.IsNullOrEmpty(text)) ColumnFilters.Remove(column);
        else ColumnFilters[column] = text;
        OnPropertyChanged(nameof(IsFilterDirty));
        OnPropertyChanged(nameof(NotAppliedText));
    }

    /// <summary>Sort on the column in the given direction (<c>null</c> = no sort), from the first page.</summary>
    public async Task SortAsync(string column, bool? descending)
    {
        if (FindColumn(column) is not { } index || !await ConfirmLeaveAsync()) return;
        var name = Columns[index].Name;
        var basis = _applied ?? CurrentInputs(null);
        await RunAsync(basis with { Sort = descending is { } d ? new SortSpec(name, d) : null }, 0);
    }

    /// <summary>Repaints the filter row after <see cref="ColumnFilters"/> was changed in code.</summary>
    public void NotifyFiltersChanged() => OnPropertyChanged(nameof(ColumnFilters));

    /// <summary>
    /// Filters the column on the value of the cell (<c>=value</c>, or <c>null</c> for a NULL cell) and applies, keeping
    /// the other filters. Binary cells cannot be filtered on.
    /// </summary>
    public async Task FilterByCellAsync(int rowIndex, string column)
    {
        if (rowIndex < 0 || rowIndex >= Rows.Count || FindColumn(column) is not { } index) return;
        if (!await ConfirmLeaveAsync()) return;   // before the filter box changes: a cancelled apply must leave it alone
        string text;
        try
        {
            text = CellFormatter.FilterText(Rows[rowIndex].Values[index], Columns[index].Name);
        }
        catch (FilterException e)
        {
            SetError(e.Message);
            return;
        }

        ColumnFilters[Columns[index].Name] = text;
        NotifyFiltersChanged();
        await ApplyFiltersAsync();
    }

    /// <summary>Drops the rows that have the value of the cell (<c>!=value</c>, or <c>!null</c>) and applies, keeping the other filters.</summary>
    public async Task ExcludeByCellAsync(int rowIndex, string column)
    {
        if (rowIndex < 0 || rowIndex >= Rows.Count || FindColumn(column) is not { } index) return;
        if (!await ConfirmLeaveAsync()) return;
        string text;
        try
        {
            text = CellFormatter.ExcludeText(Rows[rowIndex].Values[index], Columns[index].Name);
        }
        catch (FilterException e)
        {
            SetError(e.Message);
            return;
        }

        ColumnFilters[Columns[index].Name] = text;
        NotifyFiltersChanged();
        await ApplyFiltersAsync();
    }

    // ---- foreign keys ----

    public bool IsForeignKeyColumn(string column) => ForeignKeyFor(column) is not null;

    public ForeignKeyInfo? ForeignKeyFor(string column) =>
        Info?.ForeignKeys.FirstOrDefault(f => f.Columns.Contains(column, StringComparer.OrdinalIgnoreCase));

    public Task FollowForeignKeyAsync(int rowIndex, string column) =>
        ForeignKeyFor(column) is { } fk ? FollowForeignKeyAsync(rowIndex, fk) : Task.CompletedTask;

    /// <summary>
    /// Opens a new tab on the referenced table filtered on the referenced columns (<c>=value</c> for each key part of
    /// this row). Does nothing when any key part is NULL (no referenced row exists).
    /// </summary>
    public async Task FollowForeignKeyAsync(int rowIndex, ForeignKeyInfo fk)
    {
        if (rowIndex < 0 || rowIndex >= Rows.Count || fk.Columns.Count != fk.RefColumns.Count) return;
        var row = Rows[rowIndex];
        var filters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            for (var i = 0; i < fk.Columns.Count; i++)
            {
                if (FindColumn(fk.Columns[i]) is not { } index || row.Values[index] is not { } value) return;
                filters[fk.RefColumns[i]] = CellFormatter.FilterText(value, fk.Columns[i]);
            }
            await OpenTableAsync(fk.RefTable, filters);
        }
        catch (Exception e)
        {
            SetError(ErrorText.Describe(e));
        }
    }

    // ---- reload after the connection was closed ----

    /// <summary>
    /// Re-resolves the live session of this connection (reopening it if needed), refreshes the schema info and reruns
    /// the query on screen. The way out of "Connection closed".
    /// With pending edits the user is asked FIRST and nothing changes until they answered: Cancel leaves the tab exactly
    /// as it was; Discard drops the edits and reloads; Save reconnects (only when the table's columns are the ones the
    /// pending rows were loaded with, otherwise the save is refused and the edits stay) and saves through the preview.
    /// </summary>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        if (IsSaving) return;   // a save is in flight: asking to discard would continue into a reload underneath it
        if (IsSwitching) return;   // the tab is moving to another database: a reload now would reinstall the old session
        if (HasPendingEdits)
        {
            switch (await AskPendingAsync())
            {
                case SaveChoice.Discard:
                    Revert();
                    break;
                case SaveChoice.Save:
                    if (!await ReconnectKeepingEditsAsync()) return;
                    await ReviewAndSaveAsync();   // reloads the page itself on success
                    return;
                default:
                    return;   // Cancel: nothing changes at all
            }
        }

        CancelCount();   // counted on the query and connection being reloaded
        if (await ResolveLiveSessionAsync() is not { } live) return;
        UseSession(live);
        if (_applied is { } q) await RunAsync(q, PageIndex);
        else await RunAsync(CurrentInputs(Sort), 0);
    }

    // ---- switching to another member of the group ----

    protected override GroupSwitchHooks? GroupHooks => _hooks.Switch;

    protected override void ReportSwitchProblem(string message) => SetError(message);

    /// <summary>
    /// Reloads the SAME table from another database of the group: same filters, raw WHERE and sort, from page 0. Everything
    /// that can fail happens before anything changes, so a failed switch leaves the tab exactly as it was (connection, rows,
    /// pending state): pending edits are asked about first (Cancel keeps the tab), the target must connect, have the table
    /// and answer the query. Only then the tab takes the target's session (so the edit rules, key and read-only state are
    /// those of the NEW connection) and its rows. The old session is never used after that.
    /// </summary>
    protected override async Task<bool> SwitchCoreAsync(ConnectionConfig target)
    {
        if (IsSaving)
        {
            SetError("A save is running: wait for it to finish before switching.");
            return false;
        }
        if (IsLoading)
        {
            // Includes a Reload that is still reconnecting: it would finish on the connection the tab is leaving.
            SetError("The table is still loading or reconnecting: try again when it has finished.");
            return false;
        }
        if (!await ConfirmLeaveAsync()) return false;

        Session? live;
        IsLoading = true;
        try
        {
            live = await _hooks.ResolveSessionAsync(target.Id);
        }
        catch (Exception e)
        {
            IsLoading = false;
            SetError($"Could not connect to {target.Name}: {ErrorText.Describe(e)} The tab stays on {Connection.Name}.");
            return false;
        }

        if (live is null)
        {
            IsLoading = false;
            SetError($"{target.Name} no longer exists. The tab stays on {Connection.Name}.");
            return false;
        }
        if (FindInfo(live) is not { } info)
        {
            IsLoading = false;
            SetError($"Table '{Table}' does not exist in {target.Name}. The tab stays on {Connection.Name}.");
            return false;
        }

        var query = _applied ?? CurrentInputs(Sort);
        var before = ErrorMessage;
        var loaded = await RunAsync(query, 0, live, info, commit: () =>
        {
            CancelCount();   // it counts the database the tab is leaving
            Connection = live.Config;
            UseSession(live);
            TotalCount = null;   // counted on the other database
        });
        if (!loaded && ErrorMessage is { } failure && failure != before)
            ErrorMessage = $"Could not switch to {target.Name}: {failure} The tab stays on {Connection.Name}.";
        return loaded;
    }

    /// <summary>
    /// The live session of the connection the tab is on now (it follows a switch), or null after setting the error state (and
    /// the Reload button). A slow resolve can straddle a group switch: when the tab moved to another connection (or a switch
    /// is in progress) meanwhile, its outcome, success or failure, is about a connection the tab is leaving. It is then
    /// discarded (null) WITHOUT touching the session, the error or the loading state: those belong to the switch.
    /// </summary>
    private async Task<Session?> ResolveLiveSessionAsync()
    {
        var id = Connection.Id;
        bool Stale() => Connection.Id != id || IsSwitching;
        IsLoading = true;
        try
        {
            var live = await _hooks.ResolveSessionAsync(id);
            if (Stale()) return null;
            if (live is null)
            {
                SetError("The connection no longer exists — close this tab.");
                NeedsReload = true;
            }
            return live;
        }
        catch (Exception e)
        {
            if (Stale()) return null;
            SetError("Could not reconnect: " + ErrorText.Describe(e));
            NeedsReload = true;
            return null;
        }
        finally
        {
            if (!Stale()) IsLoading = false;
        }
    }
    [RelayCommand]
    public void DismissError() => ErrorMessage = null;

    // ---- internals ----

    private AppliedQuery CurrentInputs(SortSpec? sort)
    {
        var filters = ColumnFilters
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .Select(kv => new ColumnFilter(kv.Key, kv.Value))
            .ToList();
        return new AppliedQuery(filters, string.IsNullOrWhiteSpace(RawWhere) ? null : RawWhere, sort);
    }

    private static TableQuery ToQuery(TableInfo info, AppliedQuery q, int page) =>
        new(info, q.Filters, q.RawWhere, q.Sort is null ? [] : [q.Sort], page * PageSize, PageSize);

    /// <summary>
    /// Runs the query and replaces the rows. True when the page was loaded. Never asks about pending edits: callers do.
    /// A group switch passes the target's <paramref name="targetSession"/> and its table info, and a
    /// <paramref name="commit"/> that adopts them: it runs only once the page was read, so a query that fails there changes nothing.
    /// </summary>
    private async Task<bool> RunAsync(
        AppliedQuery query, int page, Session? targetSession = null, TableInfo? targetInfo = null, Action? commit = null)
    {
        if ((targetInfo ?? Info) is not { } info)
        {
            SetError(TableMissingMessage());
            return false;
        }

        _loadCts?.Cancel();   // the superseded run disposes its own source when it ends
        var cts = _loadCts = new CancellationTokenSource();
        var version = ++_loadVersion;
        var session = targetSession ?? _session;
        IsLoading = true;
        try
        {
            var result = await TableDataLoader.LoadPageAsync(session, ToQuery(info, query, page), PageSize, cts.Token);
            if (version != _loadVersion) return false;   // a newer request replaced this one

            commit?.Invoke();
            ApplyReaderColumns(result.ColumnNames);
            _rowColumns = Columns.Select(c => c.Name).ToArray();
            var rows = new ObservableCollection<RowViewModel>();
            foreach (var values in result.Rows) rows.Add(new RowViewModel(values));

            var queryChanged = _applied is null || !SameQuery(_applied, query);
            _applied = query;
            Sort = query.Sort;
            Rows = rows;
            ClearPending();
            PageIndex = page;
            HasNextPage = result.HasMore;
            if (queryChanged) TotalCount = null;
            // A last page is its own count: no query needed to know the total.
            if (!result.HasMore && (rows.Count > 0 || page == 0)) TotalCount = (long)page * PageSize + rows.Count;
            ErrorMessage = null;
            NeedsReload = false;
            _loadFailed = false;
            ElapsedText = $"{result.Duration.TotalMilliseconds:N0} ms";
            OnPropertyChanged(nameof(RangeText));
            RefreshFilterState();
            return true;
        }
        catch (OperationCanceledException) when (version != _loadVersion || cts.IsCancellationRequested)
        {
            // superseded by a newer request
        }
        catch (ObjectDisposedException)
        {
            if (version == _loadVersion)
            {
                _loadFailed = true;
                SetClosed();
            }
        }
        catch (Exception e)
        {
            if (version == _loadVersion)
            {
                _loadFailed = true;
                SetError(ErrorText.Describe(e));
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts)) _loadCts = null;
            cts.Dispose();
            if (version == _loadVersion)
            {
                IsLoading = false;
                NotifyViewState();
            }
        }
        return false;
    }

    private static bool SameQuery(AppliedQuery a, AppliedQuery b) =>
        a.RawWhere == b.RawWhere && Equals(a.Sort, b.Sort) && a.Filters.SequenceEqual(b.Filters);

    partial void OnTotalCountChanged(long? value) => OnPropertyChanged(nameof(RangeText));

    partial void OnPageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(CanGoToPreviousPage));
        OnPropertyChanged(nameof(PrevPageTip));
        PrevPageCommand.NotifyCanExecuteChanged();
    }

    partial void OnInfoChanged(TableInfo? value)
    {
        OnPropertyChanged(nameof(IsView));
        OnPropertyChanged(nameof(IconKey));
        OnPropertyChanged(nameof(CanDefineKey));
    }

    /// <summary>This table's schema info in the session's schema, or null when it has no such table.</summary>
    private TableInfo? FindInfo(Session session) =>
        session.Schema.FirstOrDefault(t => t.Ref == Table)
        ?? session.Schema.FirstOrDefault(t => string.Equals(t.Ref.Name, Table.Name, StringComparison.OrdinalIgnoreCase)
                                              && string.Equals(t.Ref.Schema, Table.Schema, StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes <paramref name="session"/> as the live one and re-reads this table's schema info from it.</summary>
    private void UseSession(Session session)
    {
        _session = session;
        var info = FindInfo(session);
        Info = info;
        Columns = info is null ? [] : info.Columns.OrderBy(c => c.Ordinal).ToList();
        GridColumns = BuildGridColumns();
        // A refresh or a reconnect rebuilds the page: the text typed in its filter box must survive it.
        var filter = Structure.FilterText;
        Structure = info is null
            ? new StructureViewModel(null, _ => Task.CompletedTask) { FilterText = filter }
            : new StructureViewModel(info, t => OpenTableAsync(t, null), name => FocusColumn(name)) { FilterText = filter };
        RefreshEditState();
    }

    /// <summary>
    /// The result's column names are the truth for the row layout. When the schema in memory is stale (a column was
    /// added or dropped meanwhile) the column list is rebuilt from the reader instead of misaligning cells.
    /// </summary>
    private void ApplyReaderColumns(IReadOnlyList<string> names)
    {
        var current = Columns;
        if (names.Count == current.Count && names.Select((n, i) => string.Equals(n, current[i].Name, StringComparison.OrdinalIgnoreCase)).All(x => x))
            return;

        Columns = names.Select((name, i) =>
            current.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { } known
                ? known with { Ordinal = i }
                : new ColumnInfo(name, "", typeof(object), true, false, i)).ToList();
        GridColumns = BuildGridColumns();
    }

    private IReadOnlyList<ResultColumn> BuildGridColumns() =>
        Columns.Select(c => new ResultColumn(
            c.Name, c.DataType, c.ClrType, c.IsPrimaryKey,
            ForeignKeyFor(c.Name) is { } fk ? StructureViewModel.Describe(fk) : null)).ToList();

    private Task OpenTableAsync(TableRef table, IReadOnlyDictionary<string, string>? filters) =>
        _hooks.OpenTableAsync(_session, table, filters);

    private string TableMissingMessage() =>
        $"Table '{Table}' was not found in the connection's schema. Refresh the schema and reopen it.";

    private void SetError(string message) => ErrorMessage = message;

    private void SetClosed()
    {
        ErrorMessage = ConnectionClosedMessage;
        NeedsReload = true;
    }

    /// <summary>Null-safe wrapper over the optional hooks.</summary>
    private sealed class TableHookState(TableTabHooks? hooks)
    {
        public GroupSwitchHooks? Switch => hooks?.Switch;

        /// <summary>The live session of the connection <paramref name="connectionId"/> (the tab's current one: it follows a switch).</summary>
        public Task<Session?> ResolveSessionAsync(Guid connectionId) =>
            hooks is null ? Task.FromResult<Session?>(null)
            : hooks.Switch is { } sw ? sw.ResolveSession(connectionId, CancellationToken.None)
            : hooks.ResolveSession(CancellationToken.None);

        public Task OpenTableAsync(Session session, TableRef table, IReadOnlyDictionary<string, string>? filters) =>
            hooks is null ? Task.CompletedTask : hooks.OpenTable(session, table, filters);

        public IEditDialogs? Dialogs => hooks?.Dialogs;
        public ProductionGuard Guard => hooks?.Guard ?? new ProductionGuard();   // no dialog: refuses on production

        public Func<Guid, TableRef, string[], bool>? SetVirtualKey => hooks?.SetVirtualKey;

        public AppConfig? GetConfig() => hooks?.GetConfig?.Invoke();

        /// <summary>Shows <paramref name="text"/> in the status bar with a Cancel button until disposed (a no-op without a status bar).</summary>
        public IDisposable Busy(string text, Action cancel) => hooks?.Status?.Busy(text, cancel) ?? NoScope.Instance;

        private sealed class NoScope : IDisposable
        {
            public static readonly NoScope Instance = new();
            public void Dispose() { }
        }
    }
}
