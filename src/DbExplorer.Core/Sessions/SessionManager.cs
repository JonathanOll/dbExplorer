using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Tunnels;

namespace DbExplorer.Core.Sessions;

/// <summary>
/// One open session per connection: a <see cref="Session"/> for a SQL engine, a <see cref="DocumentSession"/> for a document
/// engine. Opening a SQL session connects, loads the schema and writes the metadata cache; opening a document session lists
/// its tables and caches their names. Connecting always runs on the thread pool so a slow or unreachable host never blocks the caller's thread.
/// </summary>
/// <remarks>
/// A connect attempt (of either family) is shared by all concurrent callers for the same connection settings and runs on its
/// own cancellation source: it is cancelled only when the last waiting caller gives up, when the connection is
/// closed/removed, or when it is superseded by an attempt with different settings. A superseded or closed
/// attempt never registers a session nor writes the metadata cache.
/// </remarks>
public class SessionManager(
    ConfigStore configStore, MetadataCache cache, ISecretProtector protector, Func<DbKind, IDbDriver>? driverFactory = null,
    IHostKeyPrompt? hostKeyPrompt = null, SshTunnelFactory? tunnelFactory = null,
    Func<DbKind, IDocumentDriver>? documentDrivers = null)
{
    private readonly SshTunnelFactory _tunnels =
        tunnelFactory ?? SshTunnels.Factory(KnownHostsStore.NextTo(configStore.FilePath), protector, hostKeyPrompt);
    private readonly Func<DbKind, IDbDriver> _drivers =
        kind => (driverFactory ?? DriverFactory.For)(kind).WithSecrets(protector);
    private readonly Func<DbKind, IDocumentDriver> _documentDrivers = documentDrivers ?? DocumentDriverFactory.For;
    private readonly object _gate = new();

    // Orders the metadata cache writes and deletes of all connections, so disk I/O never runs under _gate (which the UI
    // thread takes): a write checks under _gate that its session is still open, then writes, all under this lock, and a
    // delete takes it after detaching. Lock order: _cacheGate, then _gate.
    private readonly object _cacheGate = new();
    private readonly Dictionary<Guid, OpenSession> _open = new();
    private readonly Dictionary<Guid, Attempt> _pending = new();

    private sealed class Attempt(ConnectionConfig config)
    {
        public ConnectionConfig Config { get; } = config;

        /// <summary>The config of the latest caller that joined (same target as <see cref="Config"/>); guarded by the gate.</summary>
        public ConnectionConfig Latest { get; set; } = config;
        public CancellationTokenSource Cts { get; } = new();
        public int Waiters { get; set; }
        public Task<OpenSession> Task { get; set; } = null!;
    }

    /// <summary>The store the app persists its config with (exposed for consumers that only hold the manager).</summary>
    public ConfigStore ConfigStore { get; } = configStore;

    /// <summary>The open SQL sessions (document sessions are not listed).</summary>
    public IReadOnlyList<Session> Open
    {
        get { lock (_gate) return _open.Values.OfType<Session>().ToList(); }
    }

    /// <summary>The open SQL session of a connection; null when not open or when it is a document connection.</summary>
    public Session? Find(Guid connectionId)
    {
        lock (_gate) return _open.GetValueOrDefault(connectionId) as Session;
    }

    /// <summary>The open document session of a connection; null when not open or when it is a SQL connection.</summary>
    public DocumentSession? FindDocument(Guid connectionId)
    {
        lock (_gate) return _open.GetValueOrDefault(connectionId) as DocumentSession;
    }

    /// <summary>The open session of either family, for callers that only apply cosmetic config changes.</summary>
    public OpenSession? FindAny(Guid connectionId)
    {
        lock (_gate) return _open.GetValueOrDefault(connectionId);
    }

    /// <summary>
    /// Returns the open session for <paramref name="c"/>, opening it first when needed. A session or attempt made
    /// with different connection settings (host, password, ...) is replaced, never reused; cosmetic differences
    /// (name, folder, read-only) are not a difference. A failed attempt leaves nothing behind, so the next call
    /// retries. Each (re)open loads a fresh schema and rewrites the metadata cache. A document connection is refused:
    /// see <see cref="GetOrOpenDocumentAsync"/>.
    /// </summary>
    public async Task<Session> GetOrOpenAsync(ConnectionConfig c, CancellationToken ct)
    {
        if (EngineCapabilities.For(c.Kind).IsDocument)
            throw new InvalidOperationException($"'{c.Name}' is a {c.Kind.Display()} connection: open it with GetOrOpenDocumentAsync.");
        return (Session)await GetOrOpenCoreAsync(c, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// As <see cref="GetOrOpenAsync"/> for a document connection: the same sharing, replacement and cancellation rules. Opening
    /// lists the tables and writes their names (only) to the metadata cache. A SQL connection is refused.
    /// </summary>
    public async Task<DocumentSession> GetOrOpenDocumentAsync(ConnectionConfig c, CancellationToken ct)
    {
        if (!EngineCapabilities.For(c.Kind).IsDocument)
            throw new InvalidOperationException($"'{c.Name}' is a {c.Kind.Display()} connection: open it with GetOrOpenAsync.");
        return (DocumentSession)await GetOrOpenCoreAsync(c, ct).ConfigureAwait(false);
    }

    private async Task<OpenSession> GetOrOpenCoreAsync(ConnectionConfig c, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Attempt? attempt;
        OpenSession? stale = null;
        lock (_gate)
        {
            if (_open.TryGetValue(c.Id, out var existing))
            {
                if (SameTarget(existing.Config, c))
                {
                    // Cosmetic differences (name, folder, read-only) take effect now: the caller's config is the latest.
                    if (existing.Config != c) existing.UpdateConfig(c);
                    return existing;
                }
                _open.Remove(c.Id);
                stale = existing;
            }

            // A completed attempt still listed here is stale: a connect that failed fast can finish before its
            // removal continuation ran (it found nothing to remove). Joining it would rethrow the old failure forever.
            if (_pending.TryGetValue(c.Id, out attempt) && (!SameTarget(attempt.Config, c) || attempt.Cts.IsCancellationRequested || attempt.Task.IsCompleted))
            {
                CancelIfRunning(attempt);
                _pending.Remove(c.Id);
                attempt = null;
            }

            if (attempt is null)
            {
                attempt = StartAttempt(c);
                _pending[c.Id] = attempt;
            }
            else
            {
                attempt.Latest = c;   // joined a connect in flight: the session it produces carries the newest cosmetic settings
            }

            attempt.Waiters++;
        }

        stale?.Dispose();
        return await WaitAsync(attempt, ct).ConfigureAwait(false);
    }

    /// <summary>Closes the session (releasing its pooled connections) and abandons any pending connect.</summary>
    public void Close(Guid id)
    {
        OpenSession? session;
        lock (_gate) session = Detach(id);
        session?.Dispose();
    }

    /// <summary>
    /// As <see cref="Close"/>, but only the detach runs on the caller's thread: <see cref="Find"/> returns null at once, and the
    /// teardown (pool clear, SSH tunnel close, which can wait on the network) runs on the thread pool.
    /// </summary>
    public Task CloseInBackground(Guid id)
    {
        OpenSession? session;
        lock (_gate) session = Detach(id);
        return session is null ? Task.CompletedTask : RunTeardown(session.Dispose);
    }

    /// <summary>Schedules the teardown of <see cref="CloseInBackground"/>; tests replace it to hold the teardown back.</summary>
    internal Func<Action, Task> RunTeardown { get; init; } = Task.Run;

    /// <summary>Closes the session and deletes its metadata cache (used when a connection is deleted).</summary>
    public void Remove(Guid id)
    {
        OpenSession? session;
        lock (_gate) session = Detach(id);
        // After the detach: a write that starts now finds the session gone; one in progress finishes first, then is deleted.
        lock (_cacheGate) cache.Delete(id);

        session?.Dispose();
    }

    /// <summary>Reloads the schema of an open session and rewrites its metadata cache. No-op when not open.</summary>
    public async Task RefreshSchemaAsync(Guid id, CancellationToken ct)
    {
        var session = Find(id);
        if (session is null) return;
        var schema = await Task.Run(async () =>
        {
            await using var connection = await session.OpenConnectionAsync(ct).ConfigureAwait(false);
            return await session.Driver.LoadSchemaAsync(connection, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        lock (_cacheGate)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_open.GetValueOrDefault(id), session)) return; // closed meanwhile: do not resurrect the cache
                session.ReplaceSchema(schema);
            }

            TrySaveCache(session.Config, schema);
        }
    }

    /// <summary>Lists the tables of an open document session again. No-op when not open; never resurrects a closed session.</summary>
    public async Task RefreshDocumentTablesAsync(Guid id, CancellationToken ct)
    {
        var session = FindDocument(id);
        if (session is null) return;
        // A close during the listing disposes this client, so the listing usually throws: the caller decides whether that
        // still matters. Only a listing that succeeds is checked below, so it never writes into a closed or replaced session.
        var client = session.Client;
        var tables = await Task.Run(() => client.ListTablesAsync(ct), ct).ConfigureAwait(false);

        lock (_cacheGate)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_open.GetValueOrDefault(id), session)) return;   // closed or replaced meanwhile
                session.ReplaceTables(tables);
            }

            TrySaveTableNames(session.Config, session.Tables);
        }
    }

    /// <summary>
    /// Reads the procedures and functions of an open session (once, see <see cref="Session.LoadRoutinesAsync"/>) and writes
    /// them to the metadata cache, for the search across connections.
    /// </summary>
    public async Task<IReadOnlyList<RoutineInfo>> LoadRoutinesAsync(Session session, CancellationToken ct)
    {
        var routines = await session.LoadRoutinesAsync(ct).ConfigureAwait(false);
        lock (_cacheGate)
        {
            if (!IsOpen(session)) return routines;   // closed meanwhile
            try { cache.SaveRoutines(session.Config.Id, routines); }
            catch (Exception) { /* like the table cache: only the search across connections misses them */ }
        }

        return routines;
    }

    /// <summary>Opens a throw-away direct connection with the given plain password to validate the settings.</summary>
    public static Task TestConnectionAsync(ConnectionConfig config, string? plainPassword, CancellationToken ct) =>
        EngineCapabilities.For(config.Kind).IsDocument
            ? TestDocumentAsync(DocumentDriverFactory.For, config, plainPassword, ct)
            : TestAsync(() => new ConnectionLink(DriverFactory.For(config.Kind), null), config, plainPassword, ct);

    /// <summary>
    /// Opens a throw-away connection the way a session would (SSH tunnel, host key check, authentication). A failure is a
    /// <see cref="ConnectionStageException"/> that says which step failed. A document connection makes a throw-away client.
    /// </summary>
    public Task TestAsync(ConnectionConfig config, string? plainPassword, CancellationToken ct) =>
        EngineCapabilities.For(config.Kind).IsDocument
            ? TestDocumentAsync(_documentDrivers, config, plainPassword, ct)
            : TestAsync(() => ConnectionLink.For(config, _drivers(config.Kind), _tunnels), config, plainPassword, ct);

    // No ConnectionStageException.Database wrapping here: it classifies SQL provider errors, and the client already names the
    // failing stage.
    private static Task TestDocumentAsync(
        Func<DbKind, IDocumentDriver> drivers, ConnectionConfig config, string? plainSecret, CancellationToken ct) =>
        Task.Run(async () =>
        {
            using var client = drivers(config.Kind).CreateClient(config, plainSecret);
            await client.TestAsync(ct).ConfigureAwait(false);
        }, ct);

    private static Task TestAsync(Func<ConnectionLink> createLink, ConnectionConfig config, string? plainPassword, CancellationToken ct) =>
        Task.Run(async () =>
        {
            ConnectionLink? link = null;
            try
            {
                link = createLink();
                await using var connection = await link.OpenAsync(config, plainPassword, ct).ConfigureAwait(false);
                ConnectionPools.Clear(connection);
            }
            catch (Exception e) when (e is not (OperationCanceledException or ConnectionStageException))
            {
                // A failed open leaves an entry in the provider's pool: drop it with the tunnel.
                try
                {
                    using var failed = link?.Build(config, plainPassword);
                    if (failed is not null) ConnectionPools.Clear(failed);
                }
                catch (Exception) { /* the settings are refused outright: no pool exists */ }
                ct.ThrowIfCancellationRequested();
                if (link?.Driver.DescribeTlsFailure(config, e) is { } tls)
                    throw new ConnectionStageException(ConnectionStage.Tls, tls, e);
                throw ConnectionStageException.Database(e);
            }
            finally
            {
                link?.Dispose();
            }
        }, ct);

    /// <summary>
    /// True when both configs reach the same database (everything but the name, folder, read-only flag and environment matches,
    /// the password included): a session of one can serve the other.
    /// </summary>
    public static bool SameTarget(ConnectionConfig a, ConnectionConfig b) =>
        a with { Name = b.Name, Folder = b.Folder, ReadOnly = b.ReadOnly, Environment = b.Environment } == b;

    /// <summary>
    /// As <see cref="SameTarget"/> but the password is not compared: the same server, database and login, whatever credential
    /// is stored now. Used to decide that rows loaded from one connection may be written to another.
    /// </summary>
    public static bool SameDatabase(ConnectionConfig a, ConnectionConfig b) =>
        SameTarget(a with
        {
            ProtectedPassword = b.ProtectedPassword,
            Ssh = WithSecretsOf(a.Ssh, b.Ssh),
            Tls = WithSecretsOf(a.Tls, b.Tls),
        }, b);

    private static SshTunnelConfig? WithSecretsOf(SshTunnelConfig? a, SshTunnelConfig? b) =>
        a is null || b is null ? a : a with { ProtectedPassword = b.ProtectedPassword, ProtectedPassphrase = b.ProtectedPassphrase };

    private static TlsConfig? WithSecretsOf(TlsConfig? a, TlsConfig? b) =>
        a is null || b is null ? a : a with { ProtectedKeyPassphrase = b.ProtectedKeyPassphrase };

    private void TrySaveCache(ConnectionConfig config, IReadOnlyList<TableInfo> schema)
    {
        try { cache.Save(config, schema); }
        catch (Exception) { /* disk full, locked or read-only folder: quick-open across connections just lacks this one */ }
    }

    private void TrySaveTableNames(ConnectionConfig config, IReadOnlyList<string> names)
    {
        try { cache.SaveTableNames(config, names); }
        catch (Exception) { /* as TrySaveCache: only the search across connections lacks this one */ }
    }

    private bool IsOpen(OpenSession session)
    {
        lock (_gate) return ReferenceEquals(_open.GetValueOrDefault(session.Config.Id), session);
    }

    /// <summary>Removes the open session and cancels the pending attempt of a connection. Call under the lock.</summary>
    private OpenSession? Detach(Guid id)
    {
        if (_pending.Remove(id, out var attempt)) CancelIfRunning(attempt);
        if (!_open.Remove(id, out var session)) return null;
        // Closed now, even when the teardown runs later on the thread pool: a run started right after a disconnect
        // must fail like one started after the dispose, not still reach the server through the detached session.
        session.MarkClosed();
        return session;
    }

    /// <summary>
    /// Cancels an attempt still in flight. A finished attempt needs no cancel and its source may already be disposed: a
    /// connect that fails fast can run its completion inline, under the (reentrant) lock, before it is listed in _pending.
    /// </summary>
    private static void CancelIfRunning(Attempt attempt)
    {
        if (!attempt.Task.IsCompleted) attempt.Cts.Cancel();
    }

    private Attempt StartAttempt(ConnectionConfig c)
    {
        var attempt = new Attempt(c);
        attempt.Task = Task.Run(() => OpenCoreAsync(attempt), attempt.Cts.Token);
        _ = attempt.Task.ContinueWith(t =>
            {
                _ = t.Exception; // observe: an abandoned attempt must not raise an unobserved task exception
                lock (_gate)
                {
                    if (_pending.TryGetValue(c.Id, out var current) && current == attempt) _pending.Remove(c.Id);
                    // Nothing cancels a finished attempt any more: it is out of _pending and WaitAsync skips completed tasks.
                    attempt.Cts.Dispose();
                }
            },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return attempt;
    }

    private async Task<OpenSession> WaitAsync(Attempt attempt, CancellationToken ct)
    {
        try
        {
            return await attempt.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
                if (--attempt.Waiters == 0 && !attempt.Task.IsCompleted) attempt.Cts.Cancel();
        }
    }

    private Task<OpenSession> OpenCoreAsync(Attempt attempt) => EngineCapabilities.For(attempt.Config.Kind).Family switch
    {
        EngineFamily.Relational => OpenRelationalAsync(attempt),
        EngineFamily.Document => OpenDocumentAsync(attempt),
        var family => throw new NotSupportedException($"No session for the {family} family."),
    };

    /// <summary>
    /// Registers the session <paramref name="create"/> builds, unless the attempt was cancelled, superseded or closed meanwhile:
    /// then it returns null and builds nothing. The session is built under the lock with the latest joiner's config, so a
    /// caller that joins up to the last moment still gets its cosmetic settings.
    /// </summary>
    private OpenSession? TryRegister(Attempt attempt, Func<ConnectionConfig, OpenSession> create)
    {
        var id = attempt.Config.Id;
        lock (_gate)
        {
            if (attempt.Cts.IsCancellationRequested || !_pending.TryGetValue(id, out var current) || current != attempt) return null;
            var session = create(attempt.Latest);
            _open[id] = session;
            return session;
        }
    }

    private static OperationCanceledException Superseded() => new("The connection was closed or changed while it was opening.");

    private async Task<OpenSession> OpenRelationalAsync(Attempt attempt)
    {
        var c = attempt.Config;
        var ct = attempt.Cts.Token;
        var password = string.IsNullOrEmpty(c.ProtectedPassword) || !AuthModes.UsesPassword(c.Auth)
            ? null
            : protector.Unprotect(c.ProtectedPassword);
        var driver = _drivers(c.Kind);
        var link = ConnectionLink.For(c, driver, _tunnels);
        var owned = false;
        try
        {
            await using var connection = await link.OpenAsync(c, password, ct).ConfigureAwait(false);
            var schema = await driver.LoadSchemaAsync(connection, ct).ConfigureAwait(false);

            var session = TryRegister(attempt, latest => new Session(latest, link, schema, protector));
            if (session is null)
            {
                ConnectionPools.Clear(connection);
                throw Superseded();
            }

            owned = true;

            // The cache only feeds the search: a write failure must not fail the connect. Skipped when closed meanwhile.
            lock (_cacheGate)
                if (IsOpen(session)) TrySaveCache(session.Config, schema);
            return session;
        }
        finally
        {
            if (!owned) link.Dispose();
        }
    }

    // Only the table names reach the metadata cache (the search across connections opens them as document tabs), never routines.
    // The cache fingerprint covers the AWS settings, so names listed for another region or endpoint are never offered.
    private async Task<OpenSession> OpenDocumentAsync(Attempt attempt)
    {
        var c = attempt.Config;
        var ct = attempt.Cts.Token;
        var secret = string.IsNullOrEmpty(c.ProtectedPassword) ? null : protector.Unprotect(c.ProtectedPassword);
        var driver = _documentDrivers(c.Kind);
        IDocumentClient? client = null;
        var owned = false;
        try
        {
            client = driver.CreateClient(c, secret);
            var tables = await client.ListTablesAsync(ct).ConfigureAwait(false);
            var session = TryRegister(attempt, latest => new DocumentSession(latest, driver, client, tables)) ?? throw Superseded();
            owned = true;

            // Like the relational cache write: a failure must not fail the connect, and a session closed meanwhile writes nothing.
            lock (_cacheGate)
                if (IsOpen(session)) TrySaveTableNames(session.Config, ((DocumentSession)session).Tables);   // sorted, as listed
            return session;
        }
        finally
        {
            if (!owned) client?.Dispose();
        }
    }
}
