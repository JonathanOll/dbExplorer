using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Sessions;

/// <summary>
/// An open document connection: its driver, the one client kept for the session's life (credentials resolved once) and the
/// table names. Disposing (done by <see cref="SessionManager.Close"/>) disposes the client.
/// </summary>
public sealed class DocumentSession : OpenSession
{
    private readonly IDocumentClient _client;
    private volatile IReadOnlyList<string> _tables;

    public DocumentSession(ConnectionConfig config, IDocumentDriver driver, IDocumentClient client, IReadOnlyList<string> tables)
        : base(config)
    {
        Driver = driver;
        _client = client;
        _tables = Sorted(tables);
    }

    public IDocumentDriver Driver { get; }

    /// <summary>The session's client. Throws <see cref="ObjectDisposedException"/> once the session is closed.</summary>
    public IDocumentClient Client
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsClosed, this);
            return _client;
        }
    }

    /// <summary>The table names, sorted ignoring case; replaced as a whole by <see cref="SessionManager.RefreshDocumentTablesAsync"/>.</summary>
    public IReadOnlyList<string> Tables => _tables;

    internal void ReplaceTables(IReadOnlyList<string> tables) => _tables = Sorted(tables);

    public override void Dispose()
    {
        if (TryBeginDispose()) _client.Dispose();
    }

    private static IReadOnlyList<string> Sorted(IReadOnlyList<string> tables) =>
        tables.Order(StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly();
}
