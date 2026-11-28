using DbExplorer.Core.Model;

namespace DbExplorer.Core.Runs;

/// <summary>
/// One database of a multi-database run (a group run, an upgrade): its own cancellation, linked to the run's, so one
/// member can be stopped alone. Cancelling after the run ended is a no-op.
/// </summary>
internal sealed class MemberSlot : IDisposable
{
    private readonly CancellationTokenSource _cts;
    private int _disposed;

    public MemberSlot(ConnectionConfig config, CancellationToken runToken)
    {
        Config = config;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        Token = _cts.Token;
    }

    public ConnectionConfig Config { get; }
    public CancellationToken Token { get; }

    public void Cancel()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { /* the run has ended */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _cts.Dispose();
    }
}
