using DbExplorer.Core.Model;

namespace DbExplorer.Core.Sessions;

/// <summary>
/// What every open connection shares, whatever its engine family: its config and its closed / disposed state.
/// <see cref="SessionManager"/> keeps one per connection, a <see cref="Session"/> (SQL) or a <see cref="DocumentSession"/>.
/// </summary>
public abstract class OpenSession : IDisposable
{
    private int _disposed;   // 0 open, 1 disposed: set once, atomically, by the first Dispose
    private volatile bool _closed;

    protected OpenSession(ConnectionConfig config) => Config = config;

    /// <summary>Current config. Replaced (same Id) when cosmetic settings such as the read-only flag change.</summary>
    public ConnectionConfig Config { get; protected set; }

    /// <summary>Takes a cosmetic change (name, folder, read-only, environment) of the same connection.</summary>
    public virtual void UpdateConfig(ConnectionConfig config)
    {
        if (config.Id != Config.Id) throw new ArgumentException("Config id must not change.", nameof(config));
        Config = config;
    }

    /// <summary>
    /// True once the session was closed, possibly before its teardown ran (<see cref="SessionManager.CloseInBackground"/>
    /// disposes on the thread pool): from then on nothing may open or run on it, as after <see cref="Dispose"/>.
    /// </summary>
    internal bool IsClosed => _closed || IsDisposed;

    /// <summary>Refuses further use at once; <see cref="Dispose"/> still does the teardown.</summary>
    internal void MarkClosed() => _closed = true;

    protected bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>True for the first caller only: concurrent disposes (a close racing a replace) must tear down once.</summary>
    protected bool TryBeginDispose() => Interlocked.Exchange(ref _disposed, 1) == 0;

    public abstract void Dispose();
}
