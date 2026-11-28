namespace DbExplorer.Core.Runs;

/// <summary>
/// Runs database work on the pool and waits for it so that a cancel returns control at once, yet still shows what
/// finished: after the cancel the work gets a short grace to end; work that outlives it is abandoned.
/// </summary>
public static class CancelGrace
{
    /// <summary>
    /// Starts <paramref name="work"/> on the pool (SQLite executes synchronously: the caller's thread must never open or
    /// run it) and returns its result. When <paramref name="ct"/> is cancelled, waits at most <paramref name="grace"/> for
    /// the work to end: its result if it ended successfully in time, null otherwise (the work is left to end on its own and
    /// a later fault is observed). A failure of the work before the cancel is thrown as is.
    /// </summary>
    public static async Task<T?> RunAsync<T>(Func<Task<T>> work, TimeSpan grace, CancellationToken ct) where T : class
    {
        var running = Task.Run(work, CancellationToken.None);
        try
        {
            return await running.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            var winner = await Task.WhenAny(running, Task.Delay(grace, CancellationToken.None)).ConfigureAwait(false);
            if (winner == running && running.IsCompletedSuccessfully) return running.Result;
            if (!running.IsCompleted)
                _ = running.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            else _ = running.Exception;   // ended in time but faulted or cancelled: nothing to show
            return null;
        }
    }
}
