namespace DbExplorer.App.ViewModels;

/// <summary>
/// The rule for a view model's cancellation source: the run that created it disposes it when it ends (and clears the field
/// if it still holds it); whoever cancels goes through <see cref="CancelQuietly"/>, as the run may end at that moment.
/// </summary>
internal static class CancellationSources
{
    /// <summary>Cancels <paramref name="cts"/>; a source its run has just disposed has nothing left to cancel.</summary>
    public static void CancelQuietly(this CancellationTokenSource? cts)
    {
        try { cts?.Cancel(); }
        catch (ObjectDisposedException) { /* the run it belonged to has ended */ }
    }
}
