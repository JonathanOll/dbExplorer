using System.Data.Common;
using DbExplorer.Core.Config;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Sessions;

/// <summary>
/// An opened connection target: its config, driver and loaded schema. It holds no live connection; every
/// operation gets its own pooled connection from <see cref="OpenConnectionAsync"/>. Disposing (done by
/// <see cref="SessionManager.Close"/>) closes the pooled connections and makes further opens fail.
/// </summary>
public partial class Session : OpenSession
{
    private readonly ISecretProtector? _protector;
    private readonly ConnectionLink _link;

    /// <param name="protector">Used to decrypt <c>Config.ProtectedPassword</c> on each open, so no plain password is kept in memory.</param>
    public Session(ConnectionConfig config, IDbDriver driver, IReadOnlyList<TableInfo> schema, ISecretProtector? protector = null)
        : this(config, new ConnectionLink(driver, null), schema, protector)
    {
    }

    /// <summary>A session that takes over <paramref name="link"/> (and its SSH tunnel) and closes it when disposed.</summary>
    internal Session(ConnectionConfig config, ConnectionLink link, IReadOnlyList<TableInfo> schema, ISecretProtector? protector)
        : base(config)
    {
        _link = link;
        Driver = link.Driver;
        Schema = schema;
        _protector = protector;
    }

    /// <summary>False when the SSH tunnel dropped: connections held through it are dead and must be replaced.</summary>
    internal bool IsRouteAlive => _link.IsAlive;

    public IDbDriver Driver { get; }

    /// <summary>Last loaded schema; replaced as a whole by <see cref="SessionManager.RefreshSchemaAsync"/>.</summary>
    public IReadOnlyList<TableInfo> Schema { get; private set; }

    /// <summary>Opens a new connection; the caller disposes it. Throws <see cref="ObjectDisposedException"/> once the session is closed.</summary>
    public async Task<DbConnection> OpenConnectionAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(IsClosed, this);
        DbConnection connection;
        try
        {
            connection = await _link.OpenAsync(Config, PlainPassword(), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (IsClosed && e is not ObjectDisposedException)
        {
            // Closed while opening: the failure (tunnel torn down, pool cleared) is a consequence of the close.
            throw new ObjectDisposedException(nameof(Session), e);
        }

        if (!IsClosed) return connection;
        await connection.DisposeAsync().ConfigureAwait(false);
        throw new ObjectDisposedException(nameof(Session));
    }

    public override void UpdateConfig(ConnectionConfig config)
    {
        var readOnlyChanged = config.ReadOnly != Config.ReadOnly;
        base.UpdateConfig(config);

        // A dedicated script connection is opened for one read-only setting (SQLite opens read-only files in another mode):
        // the next run of each uses a new one.
        if (readOnlyChanged)
            foreach (var script in DedicatedConnections()) script.Invalidate();
    }

    internal void ReplaceSchema(IReadOnlyList<TableInfo> schema)
    {
        Schema = schema;
        Routines = null;   // read again on demand
    }

    // ---- dedicated script connections (see ScriptConnection) ----

    private readonly object _dedicatedGate = new();
    private readonly List<Scripting.ScriptConnection> _dedicated = [];

    internal void Register(Scripting.ScriptConnection script)
    {
        lock (_dedicatedGate) _dedicated.Add(script);
    }

    internal void Unregister(Scripting.ScriptConnection script)
    {
        lock (_dedicatedGate) _dedicated.Remove(script);
    }

    private List<Scripting.ScriptConnection> DedicatedConnections()
    {
        lock (_dedicatedGate) return [.. _dedicated];
    }

    public override void Dispose()
    {
        // Set first and atomically: concurrent disposes (a close racing a replace) must tear down only once.
        if (!TryBeginDispose()) return;
        _lifetime.Cancel();   // reads of definitions and routines in flight
        // Held connections first: closing them returns them to the pool, which is cleared right after.
        foreach (var script in DedicatedConnections()) script.Dispose();
        try
        {
            // Null: a tunnel that never opened has no pool to clear.
            using var connection = _link.Build(Config, PlainPassword());
            if (connection is not null) ConnectionPools.Clear(connection);
        }
        catch (Exception)
        {
            // Releasing pooled connections is best effort (e.g. the password cannot be decrypted any more).
        }
        finally
        {
            _link.Dispose();   // after the pool: its connections go through the tunnel
            _lifetime.Dispose();
            _routineGate.Dispose();
        }
    }

    private string? PlainPassword() =>
        string.IsNullOrEmpty(Config.ProtectedPassword) || _protector is null || !AuthModes.UsesPassword(Config.Auth)
            ? null
            : _protector.Unprotect(Config.ProtectedPassword);
}
