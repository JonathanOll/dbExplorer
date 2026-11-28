namespace DbExplorer.Core.Runs;

/// <summary>Connection helpers shared by the multi-database runners.</summary>
internal static class MemberConnect
{
    /// <summary>
    /// Waits for <paramref name="connecting"/>, giving up when <paramref name="token"/> is cancelled even if the connect
    /// ignores it (an unreachable server must not hold the run); a connection that arrives after that is disposed.
    /// </summary>
    public static async Task<T> WaitAsync<T>(Task<T> connecting, CancellationToken token) where T : class, IDisposable
    {
        try
        {
            return await connecting.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = connecting.ContinueWith(
                t => { if (t.IsCompletedSuccessfully) DisposeQuietly(t.Result); else _ = t.Exception; },
                TaskScheduler.Default);
            throw;
        }
    }

    public static void DisposeQuietly(IDisposable? connection)
    {
        try { connection?.Dispose(); }
        catch (Exception) { /* nothing more to do for a connection being released */ }
    }

    public static async ValueTask DisposeQuietlyAsync(IAsyncDisposable? connection)
    {
        try { if (connection is not null) await connection.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { /* nothing more to do for a connection being released */ }
    }
}
