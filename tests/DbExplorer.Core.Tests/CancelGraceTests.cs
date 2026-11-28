using DbExplorer.Core.Runs;

namespace DbExplorer.Core.Tests;

public class CancelGraceTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RunAsync_ReturnsTheResult()
    {
        var result = await CancelGrace.RunAsync(() => Task.FromResult("done"), Long, CancellationToken.None);
        Assert.Equal("done", result);
    }

    [Fact]
    public async Task RunAsync_WorkFails_ThrowsItsFailure()
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CancelGrace.RunAsync<string>(() => throw new InvalidOperationException("boom"), Long, CancellationToken.None));
        Assert.Equal("boom", e.Message);
    }

    [Fact]
    public async Task RunAsync_Cancelled_WorkEndsWithinTheGrace_ReturnsItsResult()
    {
        using var cts = new CancellationTokenSource();
        var release = new TaskCompletionSource();
        var run = CancelGrace.RunAsync(async () => { await release.Task; return "partial"; }, Long, cts.Token);
        cts.Cancel();
        release.SetResult();
        Assert.Equal("partial", await run.WaitAsync(Long));
    }

    [Fact]
    public async Task RunAsync_Cancelled_WorkOutlivesTheGrace_ReturnsNull()
    {
        using var cts = new CancellationTokenSource();
        var never = new TaskCompletionSource<string>();
        var run = CancelGrace.RunAsync(() => never.Task, TimeSpan.FromMilliseconds(50), cts.Token);
        cts.Cancel();
        Assert.Null(await run.WaitAsync(Long));
        never.SetException(new InvalidOperationException("late"));   // observed by the helper, not thrown here
    }

    [Fact]
    public async Task RunAsync_Cancelled_WorkEndsCancelled_ReturnsNull()
    {
        using var cts = new CancellationTokenSource();
        var run = CancelGrace.RunAsync(async () => { await Task.Delay(Timeout.Infinite, cts.Token); return "x"; }, Long, cts.Token);
        cts.Cancel();
        Assert.Null(await run.WaitAsync(Long));
    }
}
