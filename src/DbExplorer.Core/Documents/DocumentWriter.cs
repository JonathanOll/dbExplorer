using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The only caller of the client's three write methods. It judges read-only on the session's live config (a flag flipped
/// after the tab opened is honoured), so a read-only connection never reaches the client whatever the UI did: the App gate
/// explains, this check guarantees.
/// </summary>
public sealed class DocumentWriter(DocumentSession session)
{
    public Task<DocumentWriteResult> PutAsync(PutItemRequest request, CancellationToken ct) =>
        Client().PutItemAsync(request, ct);

    public Task<DocumentWriteResult> UpdateAsync(UpdateItemRequest request, CancellationToken ct) =>
        Client().UpdateItemAsync(request, ct);

    public Task<DocumentWriteResult> DeleteAsync(DeleteItemRequest request, CancellationToken ct) =>
        Client().DeleteItemAsync(request, ct);

    // Read-only first; a closed session then throws ObjectDisposedException from Client.
    private IDocumentClient Client()
    {
        ReadOnlyViolation.ThrowIf(session.Config);
        return session.Client;
    }
}
