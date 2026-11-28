using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Tests;

public class CancellationSourcesTests
{
    [Fact]
    public void CancelQuietly_CancelsALiveSource()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelQuietly();
        Assert.True(cts.IsCancellationRequested);
    }

    [Fact]
    public void CancelQuietly_OnADisposedOrMissingSource_DoesNothing()
    {
        var cts = new CancellationTokenSource();
        cts.Dispose();
        cts.CancelQuietly();
        ((CancellationTokenSource?)null).CancelQuietly();
    }
}
