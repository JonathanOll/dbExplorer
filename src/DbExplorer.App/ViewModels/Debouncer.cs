namespace DbExplorer.App.ViewModels;

/// <summary>
/// Runs an action once a burst of requests has settled: every <see cref="Schedule"/> restarts the delay and drops the
/// previous request. The action runs on a pool thread. Each replaced or cancelled timer source is disposed.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private CancellationTokenSource? _pending;

    /// <summary>Runs <paramref name="action"/> after <paramref name="delay"/>, unless scheduled again or cancelled before.</summary>
    public void Schedule(TimeSpan delay, Action action)
    {
        var cts = new CancellationTokenSource();
        // The delay takes the token before the source is published: once published, another call may dispose it.
        var waiting = Task.Delay(delay, cts.Token);
        Release(Interlocked.Exchange(ref _pending, cts));
        _ = waiting.ContinueWith(
            t => { if (!t.IsCanceled) action(); },
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>Drops the pending request, if any. An action already started still runs to its end.</summary>
    public void Cancel() => Release(Interlocked.Exchange(ref _pending, null));

    public void Dispose() => Cancel();

    // Only the thread that took the source out of the field cancels and disposes it, so it is never cancelled once disposed.
    // Cancel completes the delay at once, so nothing uses the source after Dispose.
    private static void Release(CancellationTokenSource? cts)
    {
        if (cts is null) return;
        cts.Cancel();
        cts.Dispose();
    }
}
