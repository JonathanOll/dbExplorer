using CommunityToolkit.Mvvm.Input;
using DbExplorer.App.Settings;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

public sealed partial class PartiQlTabViewModel
{
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _moreCts;
    private int _runVersion;
    private readonly ProductionApproval _productionApproval = new();

    /// <summary>Ctrl+Enter: the selection when there is one, else the statement the caret is in.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task RunStatementAsync() => RunAsync(StatementsAtCaretOrSelection());

    /// <summary>Every statement of the script, in order; the run stops at the first error or refusal.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task RunScriptAsync() => RunAsync(PartiQlSplitter.Split(Text));

    /// <summary>Stops the run and any page being loaded; ends quietly.</summary>
    [RelayCommand]
    public void Cancel()
    {
        _runCts?.Cancel();
        _moreCts?.Cancel();
    }

    private IReadOnlyList<ScriptStatement> StatementsAtCaretOrSelection()
    {
        if (SelectionLength > 0)
        {
            var start = Math.Clamp(SelectionStart, 0, Text.Length);
            var length = Math.Clamp(SelectionLength, 0, Text.Length - start);
            return PartiQlSplitter.Split(Text.Substring(start, length))
                .Select(s => s with { Start = s.Start + start, End = s.End + start }).ToList();
        }
        return PartiQlSplitter.StatementAtCaret(Text, CaretOffset) is { } one ? [one] : [];
    }

    private async Task RunAsync(IReadOnlyList<ScriptStatement> statements)
    {
        if (_closed || statements.Count == 0) return;
        _runCts?.Cancel();   // a run in flight is replaced
        _moreCts?.Cancel();
        var cts = _runCts = new CancellationTokenSource();
        var ct = cts.Token;
        var version = ++_runVersion;
        bool Current() => version == _runVersion && !_closed;

        ResultTabs.Clear();
        SelectedResultTab = null;
        IsBusy = true;
        var maxCell = SettingsService.Instance.Current.Results.MaxCellLength;
        try
        {
            using var _ = _hooks.Status?.Busy("Running PartiQL…", () => cts.Cancel());
            DocumentSession session;
            try
            {
                session = await _hooks.ResolveSessionAsync(Connection, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Show(Failed(1, statements[0], ErrorText.Describe(e)), Current);
                return;
            }

            // Read-only is judged on the live config (the flag may have changed since the tab opened), not on the tab's.
            var options = OptionsFor(session);
            var writeTables = new Dictionary<ScriptStatement, TableDescription?>();
            if (options.AllowWrites)
            {
                var gated = await DescribeWritesAsync(session, statements, writeTables, ct);
                if (gated.Count > 0 && _hooks.WriteGate is { } gate)
                {
                    var decision = await gate.AskAsync(session.Config, WriteKind.PartiQl, gated[0].Table,
                        gated.Select(g => g.Statement.Text).ToList(), _productionApproval);
                    if (!Current() || ct.IsCancellationRequested) return;
                    if (decision != WriteDecision.Allowed)
                    {
                        var declined = decision == WriteDecision.Declined;
                        var text = declined ? PartiQlResultTab.WriteNotConfirmedText : PartiQlRunner.RefusedPrefix + ReadOnlyText;
                        Show(new PartiQlResultTab(1, new PartiQlStatementResult(
                            gated[0].Statement, [], null, null, TimeSpan.Zero, text, !declined), [], maxCell, notRun: declined), Current);
                        return;
                    }
                }
            }

            var number = 0;
            foreach (var statement in statements)
            {
                number++;
                var (description, verdict) = await AnalyzeAsync(session, statement, ct);
                if (verdict == ScanVerdict.Scan && description is not null
                    && !await ConfirmScanAsync(statement, description, ct))
                {
                    if (!Current() || ct.IsCancellationRequested) return;
                    Show(new PartiQlResultTab(number, new PartiQlStatementResult(
                        statement, [], null, null, TimeSpan.Zero, PartiQlResultTab.NotConfirmedText, false), [], maxCell, notRun: true), Current);
                    return;
                }
                if (!Current() || ct.IsCancellationRequested) return;

                var client = session.Client;
                writeTables.TryGetValue(statement, out var writeTable);
                var result = await Task.Run(() => PartiQlRunner.ExecuteAsync(client, statement, options, null, ct, writeTable), ct).WaitAsync(ct);
                if (!Current()) return;
                var tab = new PartiQlResultTab(number, result, description?.Keys ?? [], maxCell, loadMore: LoadMoreAsync) { Session = session };
                Show(tab, Current);
                if (result.Error is not null) return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stop pressed, or a newer run replaced this one: not a failure, nothing to show
        }
        catch (Exception e) when (e is ObjectDisposedException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            if (Current()) Show(Failed(1, statements[0], "The connection was closed. Run the statement again to reconnect."), Current);
        }
        finally
        {
            if (ReferenceEquals(_runCts, cts)) _runCts = null;
            cts.Dispose();
            if (Current()) IsBusy = false;
        }
    }

    private const string ReadOnlyText = "this connection is read-only, only SELECT and EXISTS statements run.";

    /// <summary>Writes run only when neither the live config nor the engine forbids them and a gate can ask: otherwise the runner refuses them.</summary>
    private PartiQlOptions OptionsFor(DocumentSession session)
    {
        var readOnly = session.Config.ReadOnly || Connection.ReadOnly;
        var engine = (_hooks.ItemEditing ?? (kind => EngineCapabilities.For(kind).HasItemEditing))(Connection.Kind);
        return new PartiQlOptions(readOnly, !readOnly && engine && _hooks.WriteGate is not null);
    }

    /// <summary>
    /// Describes (metadata only, cached) the table of every statement that is not provably a SELECT and returns those the guard
    /// accepts: the ones to confirm. A refused statement is not listed (it stops the run on its own) and never reaches the network.
    /// </summary>
    private static async Task<List<(ScriptStatement Statement, string Table)>> DescribeWritesAsync(
        DocumentSession session, IReadOnlyList<ScriptStatement> statements,
        Dictionary<ScriptStatement, TableDescription?> descriptions, CancellationToken ct)
    {
        var gated = new List<(ScriptStatement, string)>();
        foreach (var statement in statements)
        {
            if (PartiQlGuard.Classify(statement.Text) == PartiQlStatementKind.Select) continue;
            if (PartiQlWriteGuard.Check(statement.Text, null, true).Source?.Table is not { } name) continue;
            TableDescription? description = null;
            try
            {
                description = await session.DescribeAsync(name, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // unknown: the guard refuses a write it cannot check
            }
            descriptions[statement] = description;
            if (PartiQlWriteGuard.Check(statement.Text, description, true).Allowed) gated.Add((statement, name));
        }
        return gated;
    }

    private void Show(PartiQlResultTab tab, Func<bool> current)
    {
        if (!current()) return;
        tab.ExportServices = ExportServices;
        ResultTabs.Add(tab);
        SelectedResultTab = tab;
    }

    private static PartiQlResultTab Failed(int number, ScriptStatement statement, string message) =>
        new(number, new PartiQlStatementResult(statement, [], null, null, TimeSpan.Zero, message, false), [],
            SettingsService.Instance.Current.Results.MaxCellLength);

    /// <summary>
    /// The description of the statement's table (cached, metadata only; a failure leaves it unknown) and what it says about a
    /// scan. A statement the guard refuses is never described: it must not reach the network at all.
    /// </summary>
    private static async Task<(TableDescription? Description, ScanVerdict Verdict)> AnalyzeAsync(
        DocumentSession session, ScriptStatement statement, CancellationToken ct)
    {
        if (!PartiQlGuard.Check(statement.Text).Allowed || PartiQlScanDetector.SourceOf(statement.Text) is not { } source)
            return (null, ScanVerdict.NotASelect);
        TableDescription? description = null;
        try
        {
            description = await session.DescribeAsync(source.Table, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // unknown: the statement still runs, without the cost question
        }
        return (description, PartiQlScanDetector.Analyze(statement.Text, description));
    }

    /// <summary>Asks once for this statement, only when the table is big. True when the run may go on.</summary>
    private async Task<bool> ConfirmScanAsync(ScriptStatement statement, TableDescription description, CancellationToken ct)
    {
        var index = PartiQlScanDetector.SourceOf(statement.Text)?.Index;
        var indexSize = index is null
            ? null
            : description.Indexes.FirstOrDefault(i => string.Equals(i.Name, index, StringComparison.Ordinal))?.SizeBytes;
        var size = indexSize ?? description.SizeBytes;
        if (!ScanGuard.NeedsConfirmation(DocumentMode.Scan, size, SettingsService.Instance.Current.Data.ScanConfirmMegabytes))
            return true;
        var confirmed = await _hooks.Dialogs.ConfirmAsync(new ConfirmRequest(
            "Scan table", ScanGuard.ConfirmMessage(description.Name, size!.Value, index), "Scan", Tone: DialogTone.Danger));
        return confirmed && !ct.IsCancellationRequested;
    }

    /// <summary>Reads the next page of one statement; never asks the scan question again (the first page was confirmed).</summary>
    private async Task LoadMoreAsync(PartiQlResultTab tab)
    {
        if (_closed || !ResultTabs.Contains(tab)) return;
        if (tab.Session is not { IsClosed: false } session)
        {
            _hooks.Status?.Info(SessionClosedText);
            return;
        }

        var cts = _moreCts = new CancellationTokenSource();
        var ct = cts.Token;
        var statement = new ScriptStatement(tab.StatementText, tab.StartOffset, tab.EndOffset);
        var options = OptionsFor(session);
        try
        {
            using var _ = _hooks.Status?.Busy("Reading the next page…", () => cts.Cancel());
            var client = session.Client;
            var result = await Task.Run(() => PartiQlRunner.ExecuteAsync(client, statement, options, tab.NextToken, ct), ct).WaitAsync(ct);
            if (ct.IsCancellationRequested || _closed) return;
            if (result.Error is { } error) tab.FailMore(error);
            else tab.Append(result);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stop pressed or a new run started: the rows on screen stay
        }
        catch (ObjectDisposedException)
        {
            _hooks.Status?.Info(SessionClosedText);
        }
        finally
        {
            if (ReferenceEquals(_moreCts, cts)) _moreCts = null;
            cts.Dispose();
        }
    }
}
