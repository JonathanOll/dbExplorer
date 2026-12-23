using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Model;
using DbExplorer.Core.Plans;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>One button of an action tab, with the result of its last run.</summary>
public sealed partial class ActionCardViewModel : ObservableObject
{
    /// <summary>More result blocks than this freeze the UI (a script of thousands of INSERTs).</summary>
    private const int MaxResults = 20;

    private readonly ActionCard _action;
    private readonly ActionTabHooks _hooks;
    private readonly Guid? _connectionId;   // decided when the tab opens: a button never moves to another connection later
    private CancellationTokenSource? _cts;
    private Task? _winding;   // the database work of the latest run; it can outlive a cancelled one
    private bool _closed;

    public ActionCardViewModel(ActionCard action, ConnectionConfig? connection, ActionTabHooks hooks, TileWidth width = TileWidth.Full,
        Guid? boundId = null)
    {
        _width = width;
        _tileHeight = action.Height;
        _isSqlVisible = action.ShowSql;
        _isMinimised = action.Minimised;
        _action = action;
        _hooks = hooks;
        _connectionId = connection?.Id ?? boundId;
        Results.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasSeveralResults));
            OnOutputChanged();
        };
        Refresh();
    }

    /// <summary>How Claude names this button; an update keeps it for the action it changes.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>"New" or "Changed by Claude" after an update, until the tile is run or the mark dismissed.</summary>
    [ObservableProperty] private string? _changeMark;

    [RelayCommand]
    private void DismissMark() => ChangeMark = null;

    public string DismissName => $"Dismiss the change mark of {Label}";

    public string Label => _action.Label;

    public string? Description => _action.Description;

    public string Sql => _action.Sql;

    /// <summary>The saved connection as of the last <see cref="Refresh"/>; null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionName), nameof(ChipColor), nameof(Environment), nameof(Kind), nameof(IsReadOnly))]
    private ConnectionConfig? _connection;

    public string ConnectionName => Connection?.Name ?? _action.ConnectionName;

    public string ChipColor => ConnectionPalette.ColorFor(Connection?.Id ?? _action.ConnectionId);

    public DbEnvironment Environment => Connection?.Environment ?? DbEnvironment.None;

    public DbKind Kind => Connection?.Kind ?? DbKind.Sqlite;

    public bool IsReadOnly => Connection?.ReadOnly ?? false;

    // ---- the tile ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThird), nameof(IsHalf), nameof(IsTwoThirds), nameof(IsFull))]
    private TileWidth _width;

    public const int MinTileHeight = TileWidths.MinHeight;

    partial void OnWidthChanged(TileWidth value)
    {
        var columns = Math.Clamp((int)value, TileWidths.MinColumns, TileWidths.Columns);
        if (columns != (int)value) Width = (TileWidth)columns;
    }

    /// <summary>The height the user gave the tile; null when the content decides.</summary>
    [ObservableProperty] private int? _tileHeight;

    partial void OnTileHeightChanged(int? value)
    {
        if (value is { } height && Math.Clamp(height, TileWidths.MinHeight, TileWidths.MaxHeight) is var clamped && clamped != height)
            TileHeight = clamped;
    }

    [RelayCommand]
    private void AutoHeight() => TileHeight = null;

    public bool IsThird => Width == TileWidth.Third;

    public bool IsHalf => Width == TileWidth.Half;

    public bool IsTwoThirds => Width == TileWidth.TwoThirds;

    public bool IsFull => Width == TileWidth.Full;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SqlTip), nameof(ShowsSql))]
    private bool _isSqlVisible;

    public string SqlTip => IsSqlVisible ? "Hide the SQL" : "Show the SQL";

    /// <summary>The tile takes the whole tab, to read its result; not saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnlargeTip), nameof(CanResizeHeight))]
    private bool _isEnlarged;

    public string EnlargeTip => IsEnlarged ? "Back to all tiles (Esc)" : "Enlarge this tile";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsResults), nameof(ResultsTip))]
    private bool _isResultsCollapsed;

    public string ResultsTip => IsResultsCollapsed ? "Show the result" : "Hide the result";

    public bool HasResults => Results.Count > 0 || MoreResultsText is not null;

    public bool ShowsResults => HasResults && !IsResultsCollapsed && !IsMinimised;

    public bool CanClear => HasFooter && !IsRunning;

    /// <summary>The last run left something: a status, an error or a result.</summary>
    public bool HasFooter => StatusText is not null || HasResults || ErrorMessage is not null;

    /// <summary>What running the SQL can do, to mark the tiles that change data.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Writes), nameof(IsDestructive))]
    private ActionRisk _risk;

    /// <summary>Changes data without removing anything.</summary>
    public bool Writes => Risk == ActionRisk.Write;

    public bool IsDestructive => Risk == ActionRisk.Destructive;

    public string SqlName => $"Show or hide the SQL of {Label}";

    public string WidthName => $"Width of {Label}";

    public string EnlargeName => $"Enlarge or restore {Label}";

    public string ResultsName => $"Show or hide the result of {Label}";

    public string ClearName => $"Clear the result of {Label}";

    [RelayCommand]
    private void SetWidth(TileWidth width) => Width = width;

    /// <summary>One size narrower (-1) or wider (+1).</summary>
    public void StepWidth(int delta)
    {
        TileWidth[] sizes = [TileWidth.Third, TileWidth.Half, TileWidth.TwoThirds, TileWidth.Full];
        // From a width set with the mouse, the first step goes to the nearest preset that way.
        for (; delta > 0; delta--) Width = sizes.FirstOrDefault(s => s > Width, TileWidth.Full);
        for (; delta < 0; delta++) Width = sizes.LastOrDefault(s => s < Width, TileWidth.Third);
    }

    [RelayCommand]
    private void ToggleSql() => IsSqlVisible = !IsSqlVisible;

    [RelayCommand]
    private void ToggleEnlarged() => IsEnlarged = !IsEnlarged;

    [RelayCommand]
    private void ToggleResults() => IsResultsCollapsed = !IsResultsCollapsed;

    [RelayCommand]
    private void ClearResults()
    {
        if (IsRunning) return;
        StatusText = null;
        ErrorMessage = null;
        FailedStatement = null;
        MoreResultsText = null;
        ClearVerdict();
        Results.Clear();
        OnOutputChanged();
    }

    private void OnOutputChanged()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowsResults));
        OnPropertyChanged(nameof(HasFooter));
        OnPropertyChanged(nameof(CanClear));
    }

    private ActionRisk RiskOf(DbKind kind)
    {
        var statements = ScriptSplitter.SplitForRun(Sql, kind).Select(s => s.Text).ToList();
        if (DestructiveStatements.Summary(statements, kind) is not null) return ActionRisk.Destructive;
        return ProductionWrites.In(statements, kind, PlanMode.None).Count > 0 ? ActionRisk.Write : ActionRisk.Read;
    }

    /// <summary>Why Run is off; null when it can be pressed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRun), nameof(IsBlocked), nameof(RunTip), nameof(OpenTip), nameof(ShowsBlockedInHeader))]
    private string? _disabledReason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRun), nameof(RunTip), nameof(CanClear))]
    private bool _isRunning;

    public bool IsBlocked => DisabledReason is not null;

    public bool CanRun => !IsBlocked && !IsRunning;

    public string RunTip => DisabledReason ?? (IsRunning ? "This action is running" : $"Run this SQL on {ConnectionName}");

    public string OpenTip => DisabledReason ?? "Open the SQL in a script tab, to read or edit it";

    public string RunName => $"Run {Label}";

    public string StopName => $"Stop {Label}";

    public string OpenName => $"Open {Label} in a script tab";

    /// <summary>How the last run went, in one line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFooter), nameof(CanClear), nameof(ShowsStatusInHeader))]
    private string? _statusText;

    /// <summary>Why the run did not happen (cannot connect...); a failed statement says it in its own result.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFooter), nameof(CanClear), nameof(FailureText), nameof(ShowsFailureInHeader),
        nameof(ShowsVerdictInHeader), nameof(ShowsStatusInHeader))]
    private string? _errorMessage;

    /// <summary>The statements of the last run that have something to show.</summary>
    public ObservableCollection<StatementResultViewModel> Results { get; } = [];

    /// <summary>Each result is then named: with one, the card's own status line is enough.</summary>
    public bool HasSeveralResults => Results.Count > 1;

    /// <summary>"and N more statements" when not every result is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults), nameof(ShowsResults), nameof(HasFooter))]
    private string? _moreResultsText;

    internal Guid? BoundId => _connectionId;

    /// <summary>The action as the tab got it, without what the layout changes.</summary>
    internal ActionCard Source => _action;

    internal ActionCard ToAction()
    {
        var action = Connection is { } c && c.Id == _action.ConnectionId ? _action with { ConnectionName = c.Name } : _action;
        return action with { Width = Width, ShowSql = IsSqlVisible, Height = TileHeight, Minimised = IsMinimised };
    }

    /// <summary>Reads the connection from the saved configuration again.</summary>
    public void Refresh()
    {
        Connection = _connectionId is { } id ? _hooks.GetConfig().Connections.FirstOrDefault(c => c.Id == id) : null;
        DisabledReason =
            Connection is { } c ? (EngineCapabilities.For(c.Kind).HasSqlScripts ? null : ConnectionNodeViewModel.NotAvailableTip(c.Kind))
            : _connectionId is null ? $"No saved connection, or more than one, is named \"{_action.ConnectionName}\"."
            : $"The connection \"{_action.ConnectionName}\" no longer exists.";
        Risk = RiskOf(Kind);
    }

    [RelayCommand]
    public void Stop()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { /* the run just finished */ }
    }

    /// <summary>The tab is closing: the run stops and nothing is reported any more.</summary>
    internal void Close()
    {
        _closed = true;
        Stop();
    }

    [RelayCommand]
    private void OpenInScript()
    {
        Refresh();
        if (IsBlocked || Connection is not { } connection)
        {
            _hooks.Status.Info(DisabledReason ?? "This action has no connection.");
            return;
        }
        _hooks.OpenInScript(connection, Label, Sql);
    }

    // Not the async command's own guard: a second click while it runs must do nothing, from any caller.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunAsync()
    {
        if (IsRunning || _closed) return;
        Refresh();
        if (IsBlocked || Connection is not { } config) return;

        IsRunning = true;
        IsResultsCollapsed = false;
        StatusText = null;
        ErrorMessage = null;
        FailedStatement = null;
        Results.Clear();
        MoreResultsText = null;
        ClearVerdict();
        var shown = new List<StatementResultViewModel>();
        using var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        var ran = 0;
        var ms = 0d;
        Guid? schemaChangedOn = null;
        try
        {
            var statements = ScriptSplitter.SplitForRun(Sql, config.Kind);
            if (statements.Count == 0)
            {
                StatusText = "Nothing to run.";
                return;
            }
            if (await ConfirmAsync(config, statements) is not { } readOnly)
            {
                StatusText = "Nothing was run.";
                return;
            }
            ct.ThrowIfCancellationRequested();
            Refresh();
            if (Connection != config)
            {
                StatusText = "Nothing was run: the connection changed meanwhile. Press Run again.";
                return;
            }

            StatusText = "Running…";
            ChangeMark = null;
            if (_winding is { IsCompleted: false } winding) await winding.WaitAsync(ct);
            var session = await _hooks.ResolveSession(config.Id, ct).WaitAsync(ct);
            if (session is null)
            {
                StatusText = null;
                ErrorMessage = "The connection no longer exists.";
                return;
            }
            if (_closed) return;

            var maxRows = Settings.SettingsService.Instance.Current.Results.DefaultRowLimit;
            var kind = session.Config.Kind;
            var options = new ScriptOptions(maxRows, readOnly || session.Config.ReadOnly, kind);
            var channel = Channel.CreateUnbounded<StatementResult>();
            // A connection of its own for each run, off the UI thread (SQLite executes synchronously).
            var script = new ScriptConnection(session);
            var work = Task.Run<(Exception? Failure, bool LeftTransaction)>(async () =>
            {
                try
                {
                    await foreach (var r in script.RunAsync(statements, options, ct)) channel.Writer.TryWrite(r);
                    var left = !options.ReadOnly && !ct.IsCancellationRequested && await script.HasOpenTransactionAsync();
                    return (null, left);
                }
                catch (Exception e)
                {
                    return (e, false);
                }
                finally
                {
                    script.Dispose();   // rolls back what the SQL left open
                    channel.Writer.Complete();
                }
            }, CancellationToken.None);
            _winding = work;

            StatementResultViewModel? failed = null;
            StatementResultViewModel? last = null;
            await foreach (var r in channel.Reader.ReadAllAsync(ct))
            {
                last = new StatementResultViewModel(++ran, r, maxRows);
                ms += r.Duration.TotalMilliseconds;
                Record(session.Config, r);
                if (r.Error is not null) failed = last;
                else if (SchemaChanges.Changes(r.Statement.Text, kind)) schemaChangedOn = session.Config.Id;
                if (last.IsQuiet) continue;
                shown.Add(last);
                if (Results.Count < MaxResults) Results.Add(last);
            }

            var (failure, leftTransaction) = await work;
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            ct.ThrowIfCancellationRequested();

            StatusText = failed is not null ? $"Statement {failed.Index} failed."
                : ran == 1 && last is not null ? last.StatusText
                : $"{ran} statements completed · {((long)ms).ToString(CultureInfo.InvariantCulture)} ms";
            if (leftTransaction) StatusText += " · The transaction left open was rolled back.";
            if (failed is null) Judge(shown);
            else FailedStatement = $"Statement {failed.Index} failed: {failed.Error}";
            if (failed is not null) _hooks.Status.Error($"{Label}: statement {failed.Index} failed: {failed.Error}");
            else _hooks.Status.Info($"{Label}: {StatusText}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StatusText = ran == 0 ? "Cancelled." : $"Cancelled. {(ran == 1 ? "1 statement" : $"{ran} statements")} had already run.";
        }
        catch (ObjectDisposedException)
        {
            StatusText = null;
            ErrorMessage = ScriptTabViewModel.ConnectionClosedMessage + ", then press Run again.";
        }
        catch (Exception e)
        {
            StatusText = null;
            ErrorMessage = ErrorText.Describe(e);
            _hooks.Status.Error($"{Label}: {ErrorMessage}");
        }
        finally
        {
            CapResults(shown);
            _cts = null;
            IsRunning = false;
            if (schemaChangedOn is { } changed && !_closed && _hooks.RefreshSchema is { } refresh) _ = refresh(changed, CancellationToken.None);
        }
    }

    // The judged (last) result set, then errors, result sets, then the rest: the ones kept stay in the order they ran.
    private void CapResults(List<StatementResultViewModel> all)
    {
        if (all.Count <= MaxResults) return;
        var judged = all.LastOrDefault(r => r.HasSets);
        var kept = all.OrderBy(r => r == judged ? -1 : r.HasError ? 0 : r.HasSets ? 1 : 2).Take(MaxResults).OrderBy(r => r.Index).ToList();
        Results.Clear();
        foreach (var result in kept) Results.Add(result);
        var more = all.Count - kept.Count;
        MoreResultsText = more == 1 ? "and 1 more statement" : $"and {more} more statements";
    }

    /// <summary>
    /// Null when nothing may run, else whether the run must be read-only. Only SQL that may write is asked about, and only
    /// a confirmed run can write; a read-only connection refuses writes by itself. Whatever <see cref="ProductionWrites.MayWrite"/>
    /// lets through, the read-only guard of the runner accepts too (the former starts with the latter).
    /// </summary>
    private async Task<bool?> ConfirmAsync(ConnectionConfig config, IReadOnlyList<ScriptStatement> statements)
    {
        if (config.ReadOnly) return true;
        var writes = ProductionWrites.In(statements.Select(s => s.Text), config.Kind, PlanMode.None);
        if (writes.Count == 0) return true;

        var everyRow = ScriptTabViewModel.FindUnboundedWrites(statements, Sql, config.Kind)
            .Select(f => f.Verb).Distinct()
            .Select(verb => $"{verb} without WHERE: it affects every row.")
            .ToList();
        var destructive = DestructiveStatements.Summary(statements.Select(s => s.Text), config.Kind) is { } summary
            ? $"Destructive statements: {summary}."
            : null;
        StatusText = "Waiting for your confirmation…";
        if (_hooks.Guard.IsProduction(config))
        {
            var action = $"Run \"{Label}\", which may write";
            var notes = everyRow.Prepend(destructive).OfType<string>().ToList();
            if (notes.Count > 0) action += ". " + string.Join(" ", notes);
            return await _hooks.Guard.AllowAsync([config], action, DestructiveFirst(writes, config.Kind)) && !_closed ? false : null;
        }

        var environment = config.Environment == DbEnvironment.None ? "" : $" ({config.Environment.Label()})";
        var message = $"This may change data on {config.Name}{environment}.";
        if (destructive is not null) message += " " + destructive;
        var detail = Sql.Trim();
        if (everyRow.Count > 0) detail = string.Join("\n", everyRow) + "\n\n" + detail;
        return await _hooks.Confirm.ConfirmAsync(new ConfirmRequest($"Run \"{Label}\"?", message, "Run", detail,
                   destructive is not null || everyRow.Count > 0 ? DialogTone.Danger : DialogTone.Warning))
               && !_closed ? false : null;
    }

    // The production dialog shows only the start of the first few: the destructive ones, each from its first such word.
    private static List<string> DestructiveFirst(IReadOnlyList<string> writes, DbKind kind)
    {
        var found = writes.Select(sql => (Sql: sql, Words: DestructiveStatements.Find(sql, kind))).ToList();
        return found.Where(f => f.Words.Count > 0).Select(f => f.Sql[f.Words[0].Offset..])
            .Concat(found.Where(f => f.Words.Count == 0).Select(f => f.Sql))
            .ToList();
    }

    private void Record(ConnectionConfig config, StatementResult r)
    {
        if (_hooks.History is not { } history || !_hooks.GetConfig().RecordHistory) return;
        long? rows = r.Sets.Count > 0 ? r.Sets.Sum(s => (long)s.Rows.Count) : r.RowsAffected;
        history.Append(new HistoryEntry(
            Guid.NewGuid(), DateTime.UtcNow, config.Id, config.Name, config.Kind, config.Database, r.Statement.Text,
            (long)r.Duration.TotalMilliseconds, rows, r.Error, PlanMode.None));
    }
}
