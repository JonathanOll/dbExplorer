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

    /// <summary>Keys, indexes and settings of one table. Metadata only: no item is read.</summary>
    Task<TableDescription> DescribeTableAsync(string table, CancellationToken ct);

    /// <summary>One Scan or Query call, one page, no loop: the caller decides whether to ask for the next one.</summary>
    Task<DocumentPage> ReadPageAsync(DocumentPageRequest request, CancellationToken ct);

    /// <summary>One PartiQL <c>ExecuteStatement</c> call, one page, no loop. Failures are <c>ConnectionStageException</c>s.</summary>
    Task<PartiQlPage> ExecutePartiQlAsync(PartiQlRequest request, CancellationToken ct);

    /// <summary>
    /// One PutItem call, no loop. A failed condition is an outcome (<see cref="WriteOutcome.ConditionFailed"/>); every
    /// other failure is a <c>ConnectionStageException</c>.
    /// </summary>
    Task<DocumentWriteResult> PutItemAsync(PutItemRequest request, CancellationToken ct);

    /// <summary>One UpdateItem call; same failure rule as <see cref="PutItemAsync"/>.</summary>
    Task<DocumentWriteResult> UpdateItemAsync(UpdateItemRequest request, CancellationToken ct);

    /// <summary>One DeleteItem call; same failure rule as <see cref="PutItemAsync"/>.</summary>
    Task<DocumentWriteResult> DeleteItemAsync(DeleteItemRequest request, CancellationToken ct);
}
