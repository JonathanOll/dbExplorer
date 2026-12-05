using System.Diagnostics;
using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>Connection facts that only change the wording of a refusal: phase 3 refuses writes either way.</summary>
public sealed record PartiQlOptions(bool ReadOnly);

/// <param name="Error">Refusal text (prefixed <c>Refused:</c>, <paramref name="Refused"/> true) or the server message; null on success.</param>
public sealed record PartiQlStatementResult(
    ScriptStatement Statement, IReadOnlyList<DocumentItem> Items, string? NextToken, double? ConsumedCapacity,
    TimeSpan Duration, string? Error, bool Refused);

/// <summary>Runs one PartiQL statement page: guard first, then one <c>ExecuteStatement</c> call. Failures come back as results.</summary>
public static class PartiQlRunner
{
    public const int PageSize = 100;
    public const string RefusedPrefix = "Refused: ";

    public static async Task<PartiQlStatementResult> ExecuteAsync(
        IDocumentClient client, ScriptStatement statement, PartiQlOptions options, string? nextToken, CancellationToken ct)
    {
        var refusal = Refusal(statement.Text, options);
        if (refusal is not null) return Failed(statement, TimeSpan.Zero, RefusedPrefix + refusal, true);

        var clock = Stopwatch.StartNew();
        try
        {
            var page = await client.ExecutePartiQlAsync(new PartiQlRequest(statement.Text, nextToken, PageSize), ct).ConfigureAwait(false);
            return new PartiQlStatementResult(statement, page.Items, page.NextToken, page.ConsumedCapacity, clock.Elapsed, null, false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return Failed(statement, clock.Elapsed, ex.Message, false);
        }
    }

    private static PartiQlStatementResult Failed(ScriptStatement s, TimeSpan duration, string error, bool refused) =>
        new(s, [], null, null, duration, error, refused);

    private static string? Refusal(string text, PartiQlOptions options)
    {
        var verdict = PartiQlGuard.Check(text);
        if (verdict.Allowed)
            return PartiQlLexer.Tokenize(text).Any(t => t.Kind == PartiQlTokenKind.Parameter)
                ? "parameters (?) are not supported yet."
                : null;

        switch (verdict.Reason)
        {
            case PartiQlRefusal.MultipleStatements: return "run one statement at a time.";
            case PartiQlRefusal.Unterminated: return "unterminated string or quoted name.";
            case PartiQlRefusal.Empty: return "this text is not a SELECT or EXISTS statement.";
        }

        var first = FirstWord(text);
        if (first is "INSERT" or "UPDATE" or "DELETE" or "REPLACE" or "UPSERT" or "REMOVE")
            return options.ReadOnly
                ? "this connection is read-only, only SELECT and EXISTS statements run."
                : "editing statements are not available yet, only SELECT and EXISTS run.";
        // A SELECT refused for a write word inside it carries the guard's quoting hint.
        return first is "SELECT" or "EXISTS" && verdict.Refusal is { } hint
            ? "this text is not a SELECT or EXISTS statement. " + hint
            : "this text is not a SELECT or EXISTS statement.";
    }

    private static string? FirstWord(string text)
    {
        foreach (var t in PartiQlLexer.Tokenize(text))
            return t.Kind == PartiQlTokenKind.Word ? text.Substring(t.Start, t.End - t.Start).ToUpperInvariant() : null;
        return null;
    }
}
