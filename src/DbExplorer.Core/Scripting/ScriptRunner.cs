using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Scripting;

public sealed record ResultSet(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, bool Truncated);

/// <param name="Sets">Result sets returned by the statement; empty for statements that return no columns.</param>
/// <param name="RowsAffected">Null when the provider reports none (SELECT, DDL).</param>
/// <param name="Error">Null on success; the failure message otherwise.</param>
/// <param name="Messages">What the server said while this statement ran (see <see cref="ScriptOptions.Statistics"/>); null when
/// messages were not captured.</param>
/// <param name="ErrorAt">Where the error points inside <see cref="ScriptStatement.Text"/>, when the engine said; null otherwise.</param>
/// <param name="AbortedAtLimit">The command was cancelled at the row limit instead of ending by itself: the connection may need a check.</param>
public sealed record StatementResult(
    ScriptStatement Statement,
    IReadOnlyList<ResultSet> Sets,
    int? RowsAffected,
    TimeSpan Duration,
    string? Error,
    IReadOnlyList<ServerMessage>? Messages = null,
    Drivers.ErrorSpan? ErrorAt = null,
    bool AbortedAtLimit = false);

/// <param name="Kind">Database kind of the connection, when known; lets the read-only guard lex like that database.
/// Null makes the guard use its most conservative, kind-agnostic check.</param>
/// <param name="Statistics">SQL Server only: the run sets <c>STATISTICS IO / TIME</c> on the connection around the statements and
/// captures the server's messages into <see cref="StatementResult.Messages"/>. Ignored for other kinds by
/// <see cref="ScriptConnection"/> and the session overload of <see cref="ScriptRunner.RunAsync(Session, IReadOnlyList{ScriptStatement}, ScriptOptions, CancellationToken)"/>.
/// The connection overload trusts it: the caller applies it only to SQL Server.</param>
/// <param name="Plan">Ask the server for the execution plan: <see cref="Plans.PlanMode.Estimated"/> runs nothing (the statement is only
/// compiled), <see cref="Plans.PlanMode.Actual"/> runs it and adds the plan. The plan comes back as result sets that
/// <see cref="Plans.PlanCapture.Extract"/> picks out. Needs <see cref="Kind"/>. SQL Server sets the option on the connection
/// itself (<see cref="ScriptConnection"/> does it; the connection overload trusts the caller).</param>
/// <param name="CaptureMessages">Capture the server's messages (PRINT, notices) into <see cref="StatementResult.Messages"/>
/// without asking for statistics.</param>
/// <param name="Parameters">The values of the statements' parameters by name (<see cref="ScriptParameters"/>), bound as real
/// command parameters. Null: the statements are sent as written. Needs <see cref="Kind"/>.</param>
public sealed record ScriptOptions(int MaxRows = 1000, bool ReadOnly = false, DbKind? Kind = null, bool Statistics = false, Plans.PlanMode Plan = Plans.PlanMode.None,
    bool CaptureMessages = false, IReadOnlyDictionary<string, ParameterValue>? Parameters = null);

public static class ScriptRunner
{
    /// <summary>
    /// Runs the statements in order on an open connection. A failing or refused statement yields a result with
    /// <see cref="StatementResult.Error"/> set and ends the script. Cancelling cancels the running command and ends
    /// the enumeration quietly: no result is yielded for the interrupted statement and nothing is thrown.
    /// </summary>
    public static async IAsyncEnumerable<StatementResult> RunAsync(
        DbConnection c,
        IReadOnlyList<ScriptStatement> stmts,
        ScriptOptions o,
        [EnumeratorCancellation] CancellationToken ct,
        DbTransaction? transaction = null)
    {
        // Only while the user's statements run: what the statistics settings themselves print never lands on a statement.
        using var capture = o.Statistics || o.CaptureMessages ? ServerMessageCapture.Start(c) : null;
        foreach (var stmt in stmts)
        {
            if (ct.IsCancellationRequested) yield break;

            capture?.Drain();
            // An estimated plan executes nothing, so a read-only connection may ask it for a write statement.
            var result = o.ReadOnly && o.Plan != Plans.PlanMode.Estimated && IsRefused(stmt, o)
                ? new StatementResult(stmt, [], null, TimeSpan.Zero, "Refused: this connection is read-only, write statements are not allowed.")
                : await ExecuteAsync(c, transaction, stmt, o, ct);

            if (result is null) yield break;   // cancelled
            if (capture is not null && AsksForWarnings(result, stmts, o)) await capture.ReadMySqlWarningsAsync(c, transaction, ReadsTable(result.Statement.Text), ct);
            if (capture is not null) result = result with { Messages = MergeMessages(capture.Drain(), result.Messages) };
            yield return result;
            if (result.Error is not null) yield break;
        }
    }

    /// <summary>
    /// Opens a connection of the session for the duration of the enumeration and runs the statements on it. When
    /// <see cref="ScriptOptions.ReadOnly"/> is set the connection is also put in a read-only context
    /// (<see cref="Querying.TableDataLoader.BeginReadOnlyContextAsync"/>) as defence in depth behind the lexical guard.
    /// Throws what opening the connection throws (<see cref="ObjectDisposedException"/> for a closed session);
    /// cancelling ends the enumeration quietly or throws <see cref="OperationCanceledException"/> while connecting.
    /// </summary>
    public static async IAsyncEnumerable<StatementResult> RunAsync(
        Session session,
        IReadOnlyList<ScriptStatement> stmts,
        ScriptOptions o,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await using var connection = await session.OpenConnectionAsync(ct).ConfigureAwait(false);
        var statistics = o.Statistics && session.Driver.Kind == DbKind.SqlServer;
        o = o with { Statistics = statistics, Plan = Plans.PlanMode.None };   // plans are the script tab's: its own connection sets the option
        // Before the read-only transaction (a command needs cmd.Transaction while one is pending; SET options outlive it anyway).
        if (statistics) await StatisticsSession.EnableAsync(connection, ct).ConfigureAwait(false);
        var tx = o.ReadOnly
            ? await Querying.TableDataLoader.BeginReadOnlyContextAsync(connection, session.Driver.Kind, ct).ConfigureAwait(false)
            : null;
        try
        {
            await foreach (var result in RunAsync(connection, stmts, o, ct, tx).ConfigureAwait(false))
                yield return result;
        }
        finally
        {
            if (tx is not null)
            {
                try { await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception) { /* nothing was committed; the connection is about to be closed */ }
                await tx.DisposeAsync().ConfigureAwait(false);
            }
            // The connection is closed right after: the provider's pool reset undoes the options even when this fails.
            if (statistics) await StatisticsSession.DisableAsync(connection).ConfigureAwait(false);
        }
    }

    // MySqlConnector raises no event for the warnings of a statement that returns rows: they are asked for. Not when the
    // script reads FOUND_ROWS(), which the extra statement would overwrite.
    private static bool AsksForWarnings(StatementResult result, IReadOnlyList<ScriptStatement> script, ScriptOptions o) =>
        o.Kind == DbKind.MySql && o.Plan == Plans.PlanMode.None && result.Error is null
        && result.Sets.Count > 0 && !result.Sets.Any(s => s.Truncated)
        && !result.Statement.Text.StartsWith("SHOW", StringComparison.OrdinalIgnoreCase)
        && !script.Any(s => s.Text.Contains("FOUND_ROWS", StringComparison.OrdinalIgnoreCase));

    private static bool ReadsTable(string sql) => SqlLexer.Tokenize(sql, SqlLexOptions.For(DbKind.MySql))
        .Any(t => t.Kind == SqlTokenKind.Word && sql.AsSpan(t.Start, t.End - t.Start).Equals("FROM", StringComparison.OrdinalIgnoreCase));

    private static bool IsRefused(ScriptStatement stmt, ScriptOptions o) =>
        o.Kind is { } kind ? ReadOnlyGuard.IsWrite(stmt.Text, kind) : ReadOnlyGuard.IsWrite(stmt.Text);

    /// <summary>
    /// Adds the statement's parameters to <paramref name="cmd"/> and returns the text to send; null with
    /// <paramref name="error"/> set when a value is missing or not of its type, null without error when there is none.
    /// </summary>
    private static string? BindParameters(DbCommand cmd, string sql, DbKind kind, IReadOnlyDictionary<string, ParameterValue> given, out string? error)
    {
        error = null;
        var found = ScriptParameters.Find(sql, kind);
        if (found.Count == 0) return null;
        var values = new List<object>(found.Count);
        foreach (var p in found)
        {
            var value = given.TryGetValue(p.Name, out var v) ? v
                : given.FirstOrDefault(g => string.Equals(g.Key, p.Name, StringComparison.OrdinalIgnoreCase)).Value;
            if (value is null)
            {
                error = $"No value was given for the parameter {p.Name}.";
                return null;
            }
            if (!ParameterValues.TryConvert(value, kind, out var converted, out var why))
            {
                error = $"The value of {p.Name} is not valid: {why}.";
                return null;
            }
            values.Add(converted);
        }
        return Drivers.DriverFactory.For(kind).BindParameters(cmd, sql, found, values);
    }

    /// <summary>Runs one statement. Returns null when it was interrupted by cancellation.</summary>
    private static async Task<StatementResult?> ExecuteAsync(
        DbConnection c, DbTransaction? transaction, ScriptStatement stmt, ScriptOptions o, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        CancelPump? pump = null;
        string? sent = null;
        RowLimitRewrite.Rewritten? rewrite = null;
        string? rewrittenFrom = null;
        try
        {
            await using var cmd = c.CreateCommand();
            cmd.Transaction = transaction;
            var planKind = o.Kind ?? DbKind.SqlServer;
            var mariaDb = planKind == DbKind.MySql && Drivers.MySqlDriver.IsMariaDb(c);
            if (o.Plan != Plans.PlanMode.None && Plans.PlanCapture.CannotPlan(stmt.Text, planKind, o.Plan, mariaDb) is { } cannot)
                return new StatementResult(stmt, [], null, watch.Elapsed, cannot);
            // The guard and the plan checks read the statement as written; only what is sent carries the parameters.
            var text = stmt.Text;
            if (o.Parameters is not null && o.Kind is { } kind)
            {
                var bound = BindParameters(cmd, stmt.Text, kind, o.Parameters, out var bindError);
                if (bindError is not null) return new StatementResult(stmt, [], null, watch.Elapsed, bindError);
                text = bound ?? text;
            }
            // A plan shows the user's own query; a batch holds several statements.
            if (!stmt.IsBatch && o.Plan == Plans.PlanMode.None && o.MaxRows is > 0 and < int.MaxValue && (o.Kind ?? KindOf(c)) is { } limitKind)
            {
                // One row over the limit still tells "more rows exist".
                rewrite = RowLimitRewrite.Apply(text, limitKind, o.MaxRows + 1);
                if (rewrite is not null)
                {
                    rewrittenFrom = text;
                    text = rewrite.Text;
                }
            }
            cmd.CommandText = sent = Plans.PlanCapture.Wrap(text, planKind, o.Plan, mariaDb);
            Querying.CommandTimeouts.Unbounded(cmd);   // the statement ends or the user cancels it
            pump = new CancelPump(cmd);
            using var cancelRegistration = ct.Register(pump.OnCancel);

            var sets = new List<ResultSet>();
            // An actual SQL Server plan arrives after the rows: read them all (kept up to the limit) or the plan is never sent.
            // A whole batch is drained too: aborting it at the row limit would skip the statements after the large result.
            // A statement that carries the limit sends at most one row more: reading it costs nothing and needs no cancel.
            var drain = stmt.IsBatch || o.Plan == Plans.PlanMode.Actual && planKind == DbKind.SqlServer || rewrite is not null;
            var aborted = false;
            int affected;
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                do
                {
                    ct.ThrowIfCancellationRequested();
                    if (reader.FieldCount == 0) continue;

                    var set = await ReadSetAsync(reader, o.MaxRows, ct, drain);
                    sets.Add(set);
                    if (set.Truncated && !drain)
                    {
                        // Do not drain the remaining rows (possibly millions): abort the command instead.
                        TryCancel(cmd);
                        aborted = true;
                        break;
                    }
                } while (await reader.NextResultAsync(ct));

                try { await reader.CloseAsync(); }
                // MySQL ends a command cancelled at the row limit with "query interrupted" while the reader drains.
                catch (DbException e) when (e.SqlState == "70100" && sets.Any(s => s.Truncated)) { }
                affected = reader.RecordsAffected;
            }

            // SQLite also gives a count (0, or the previous write's) for BEGIN, PRAGMA or DDL: only a data change has one.
            // MySQL gives 0 for them.
            if ((o.Kind == DbKind.Sqlite || c is Microsoft.Data.Sqlite.SqliteConnection) && !ChangesRows(stmt.Text, DbKind.Sqlite)
                || o.Kind == DbKind.MySql && affected == 0 && !ChangesRows(stmt.Text, DbKind.MySql)) affected = -1;
            return new StatementResult(stmt, sets, affected >= 0 ? affected : null, watch.Elapsed, null, AbortedAtLimit: aborted);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            // SqlClient folds the info messages still pending when an error arrives into the exception (and Message joins them
            // all): when messages are captured they go back to the messages and the error text keeps only the real errors.
            // A wrapped statement (plan) was not sent as written: a position would point into the wrapper. The row limit is
            // known text: a position is moved back past it.
            var at = sent is null ? null
                : sent == stmt.Text ? Locate(ex, stmt.Text, o.Kind ?? KindOf(c))
                : rewrite is not null && rewrittenFrom == stmt.Text && sent == rewrite.Text
                    && Locate(ex, sent, o.Kind ?? KindOf(c)) is { } inSent ? rewrite.MapBack(inSent)
                : null;
            if ((o.Statistics || o.CaptureMessages) && ServerMessageCapture.SplitSqlException(ex) is { } split)
                return new StatementResult(stmt, [], null, watch.Elapsed, split.Error, split.Messages, at);
            return new StatementResult(stmt, [], null, watch.Elapsed, ex.Message, ErrorAt: at);
        }
        finally
        {
            pump?.Stop();   // after the command is disposed: no interrupt may reach the statements that follow on this connection
        }
    }

    private static Drivers.ErrorSpan? Locate(Exception ex, string sql, DbKind? kind)
    {
        if (kind is null) return null;
        try
        {
            return Drivers.DriverFactory.For(kind.Value).TryLocateError(ex, sql) is { Length: > 0 } span && span.End <= sql.Length ? span : null;
        }
        catch (Exception)
        {
            return null;   // a position is a nicety: reading it must never hide the error itself
        }
    }

    private static DbKind? KindOf(DbConnection c) => c switch
    {
        Microsoft.Data.Sqlite.SqliteConnection => DbKind.Sqlite,
        Microsoft.Data.SqlClient.SqlConnection => DbKind.SqlServer,
        Npgsql.NpgsqlConnection => DbKind.Postgres,
        MySqlConnector.MySqlConnection => DbKind.MySql,
        _ => null,
    };

    private static bool ChangesRows(string sql, DbKind kind)
    {
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        if (tokens.Count == 0) return false;
        var first = sql.AsSpan(tokens[0].Start, tokens[0].End - tokens[0].Start);
        return first.Equals("INSERT", StringComparison.OrdinalIgnoreCase) || first.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)
            || first.Equals("DELETE", StringComparison.OrdinalIgnoreCase) || first.Equals("REPLACE", StringComparison.OrdinalIgnoreCase)
            || first.Equals("WITH", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<ServerMessage> MergeMessages(IReadOnlyList<ServerMessage> raised, IReadOnlyList<ServerMessage>? fromException)
    {
        if (fromException is not { Count: > 0 }) return raised;
        var known = raised.Select(m => m.Text).ToHashSet(StringComparer.Ordinal);
        return [.. raised, .. fromException.Where(m => !known.Contains(m.Text))];   // an event and the exception never say a line twice
    }

    private static async Task<ResultSet> ReadSetAsync(DbDataReader reader, int maxRows, CancellationToken ct, bool drain = false)
    {
        var columns = new string[reader.FieldCount];
        for (var i = 0; i < columns.Length; i++) columns[i] = reader.GetName(i);

        var rows = new List<object?[]>();
        var truncated = false;
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= maxRows)
            {
                truncated = true;
                if (!drain) break;
                continue;   // keep reading so the plan that follows is received; the extra rows are not kept
            }
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            rows.Add(Array.ConvertAll(values, v => v is DBNull ? null : v));
        }
        return new ResultSet(columns, rows, truncated);
    }

    private static void TryCancel(DbCommand cmd)
    {
        try { cmd.Cancel(); }
        catch (Exception) { /* cancellation is best effort; the command may already be finished or disposed */ }

        InterruptSqlite(cmd);
    }

    // Microsoft.Data.Sqlite's Cancel() cannot stop a statement that is already running inside sqlite3_step (a
    // slow query that returns no row yet would keep going for ever); interrupting the connection does.
    private static void InterruptSqlite(DbCommand cmd)
    {
        try
        {
            if (cmd.Connection is Microsoft.Data.Sqlite.SqliteConnection { Handle: { IsInvalid: false } handle })
                SQLitePCL.raw.sqlite3_interrupt(handle);
        }
        catch (Exception) { /* best effort */ }
    }

    /// <summary>
    /// Cancels one command. sqlite3_interrupt does nothing when no statement is running yet, so a cancel landing between "the
    /// command is prepared" and "sqlite3_step starts" would be lost and an endless statement would then run for ever (a script
    /// tab closed right after a run was started leaked a busy thread holding the database file). For SQLite the interrupt is
    /// therefore repeated until <see cref="Stop"/> says the command is done. Interrupts and <see cref="Stop"/> are serialised, so
    /// none can reach a later statement of the same connection.
    /// </summary>
    internal sealed class CancelPump(DbCommand cmd)
    {
        private readonly object _gate = new();
        private bool _stopped;

        public void OnCancel()
        {
            TryCancel(cmd);
            if (cmd.Connection is not Microsoft.Data.Sqlite.SqliteConnection) return;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(5).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_stopped) return;
                        InterruptSqlite(cmd);
                    }
                }
            });
        }

        public void Stop()
        {
            lock (_gate) _stopped = true;
        }

        /// <summary>Runs <paramref name="run"/> (everything done with <paramref name="cmd"/>) so that cancelling also stops a running SQLite statement.</summary>
        public static async Task<T> RunAsync<T>(DbCommand cmd, Func<Task<T>> run, CancellationToken ct)
        {
            var pump = new CancelPump(cmd);
            try
            {
                using (ct.Register(pump.OnCancel)) return await run();
            }
            finally
            {
                pump.Stop();
            }
        }
    }
}
