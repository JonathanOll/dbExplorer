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

    // One entry per table, the shared request itself: a second caller waits on it instead of describing again. The request
    // is bound to the session's life, not to the first caller, so one caller giving up never cancels the others.
    private readonly object _describeLock = new();
    // Ordinal: DynamoDB table names are case-sensitive, and the cached description's name is the target of every read.
    private readonly Dictionary<string, Task<TableDescription>> _described = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AttributeSample> _samples = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();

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

    /// <summary>The table list changed (a refresh): what was learned about a table may be stale, so the cache starts over.</summary>
    internal void ReplaceTables(IReadOnlyList<string> tables)
    {
        _tables = Sorted(tables);
        lock (_describeLock)
        {
            _described.Clear();
            _samples.Clear();
        }
    }

    /// <summary>The attribute sample the user asked for, when there is one; never reads anything.</summary>
    public bool TryGetSample(string table, out AttributeSample sample)
    {
        lock (_describeLock) return _samples.TryGetValue(table, out sample!);
    }

    public void SetSample(string table, AttributeSample sample)
    {
        lock (_describeLock) _samples[table] = sample;
    }

    /// <summary>
    /// Keys, indexes and settings of a table, from the cache after the first call (metadata only, no item is read).
    /// Concurrent calls share one request; a failed request is never cached. <paramref name="ct"/> only ends this caller's
    /// wait. <paramref name="forceRefresh"/> asks the engine again and replaces the entry. Throws
    /// <see cref="ObjectDisposedException"/> once the session is closed.
    /// </summary>
    public Task<TableDescription> DescribeAsync(string table, CancellationToken ct, bool forceRefresh = false)
    {
        var client = Client;
        Task<TableDescription> request;
        lock (_describeLock)
        {
            if (forceRefresh) _samples.Remove(table);
            if (forceRefresh || !_described.TryGetValue(table, out request!) || request.IsFaulted || request.IsCanceled)
            {
                var token = _lifetime.Token;
                request = Task.Run(() => client.DescribeTableAsync(table, token), token);
                _described[table] = request;
                var started = request;
                // Forgets a failure; a refresh or a clear may have replaced the entry meanwhile, which stays.
                _ = request.ContinueWith(t =>
                {
                    lock (_describeLock)
                    {
                        if (_described.TryGetValue(table, out var current) && ReferenceEquals(current, started)) _described.Remove(table);
                    }

                    _ = t.Exception;   // observed here: the callers see it through their own await
                }, CancellationToken.None, TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        return request.WaitAsync(ct);
    }

    /// <summary>
    /// The description of <paramref name="table"/> when a describe already completed successfully: never starts one, never
    /// waits, never touches the network (the live scan warning and completion use it).
    /// </summary>
    public bool TryGetDescription(string table, out TableDescription description)
    {
        lock (_describeLock)
        {
            if (_described.TryGetValue(table, out var task) && task.IsCompletedSuccessfully)
            {
                description = task.Result;
                return true;
            }
        }

        description = null!;
        return false;
    }

    public override void Dispose()
    {
        if (!TryBeginDispose()) return;
        // A cancellation callback that throws must not leave the client (and its HTTP handler) open.
        try
        {
            _lifetime.Cancel();
        }
        finally
        {
            _client.Dispose();
            _lifetime.Dispose();
        }
    }

    private static IReadOnlyList<string> Sorted(IReadOnlyList<string> tables) =>
        tables.Order(StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly();
}
