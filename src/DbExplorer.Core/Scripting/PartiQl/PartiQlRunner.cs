using System.Diagnostics;
using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>What the connection allows: <paramref name="AllowWrites"/> is false on a read-only connection and while item editing is off.</summary>
public sealed record PartiQlOptions(bool ReadOnly, bool AllowWrites = false);

/// <param name="Error">Refusal text (prefixed <c>Refused:</c>, <paramref name="Refused"/> true) or the server message; null on success.</param>
public sealed record PartiQlStatementResult(
    ScriptStatement Statement, IReadOnlyList<DocumentItem> Items, string? NextToken, double? ConsumedCapacity,
    TimeSpan Duration, string? Error, bool Refused, PartiQlStatementKind Kind = PartiQlStatementKind.Select);

/// <summary>Runs one PartiQL statement page: guard first, then one <c>ExecuteStatement</c> call. Failures come back as results.</summary>
public static class PartiQlRunner
{
    public const int PageSize = 100;
    public const string RefusedPrefix = "Refused: ";

    /// <param name="table">The description of the statement's table, fetched by the caller (the runner never describes); a write without it is refused.</param>
    public static async Task<PartiQlStatementResult> ExecuteAsync(
        IDocumentClient client, ScriptStatement statement, PartiQlOptions options, string? nextToken, CancellationToken ct,
        TableDescription? table = null)
    {
        var verdict = PartiQlWriteGuard.Check(statement.Text, table, options.AllowWrites && !options.ReadOnly);
        var kind = verdict.Kind;
        if (!verdict.Allowed) return Failed(statement, TimeSpan.Zero, RefusedPrefix + verdict.Refusal, true, kind);

        var clock = Stopwatch.StartNew();
        try
        {
            var page = await client.ExecutePartiQlAsync(new PartiQlRequest(statement.Text, nextToken, PageSize), ct).ConfigureAwait(false);
            // A write has no rows to page: whatever the service echoes is dropped.
            return kind == PartiQlStatementKind.Select
                ? new PartiQlStatementResult(statement, page.Items, page.NextToken, page.ConsumedCapacity, clock.Elapsed, null, false, kind)
                : new PartiQlStatementResult(statement, [], null, page.ConsumedCapacity, clock.Elapsed, null, false, kind);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return Failed(statement, clock.Elapsed, ex.Message, false, kind);
        }
    }

    private static PartiQlStatementResult Failed(ScriptStatement s, TimeSpan duration, string error, bool refused, PartiQlStatementKind kind) =>
        new(s, [], null, null, duration, error, refused, kind);
}
