namespace DbExplorer.Core.Documents;

/// <summary>A live client of a document engine, owned by one <c>DocumentSession</c> (or one connection test).</summary>
public interface IDocumentClient : IDisposable
{
    /// <summary>Every table name, all pages read.</summary>
    Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct);

    /// <summary>
    /// The cheapest call that proves the credentials, the region or endpoint and the permission. Failures are
    /// <c>ConnectionStageException</c>s that name the failing step.
    /// </summary>
    Task TestAsync(CancellationToken ct);
}
