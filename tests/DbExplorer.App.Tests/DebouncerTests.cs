using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Tests;

public class DebouncerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Schedule_RunsTheActionAfterTheDelay()
    {
        using var debouncer = new Debouncer();
        var ran = new TaskCompletionSource();
        debouncer.Schedule(TimeSpan.FromMilliseconds(10), () => ran.TrySetResult());
        await ran.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task Schedule_Again_DropsThePreviousRequest()
    {
        using var debouncer = new Debouncer();
        var calls = new List<int>();
        var last = new TaskCompletionSource();
        debouncer.Schedule(TimeSpan.FromMilliseconds(200), () => { lock (calls) calls.Add(1); });
        debouncer.Schedule(TimeSpan.FromMilliseconds(10), () => { lock (calls) calls.Add(2); last.TrySetResult(); });
        await last.Task.WaitAsync(Wait);
        await Task.Delay(400);
        lock (calls) Assert.Equal([2], calls);
    }

    [Fact]
    public async Task Cancel_DropsThePendingRequest()
    {
        using var debouncer = new Debouncer();
        var ran = false;
        debouncer.Schedule(TimeSpan.FromMilliseconds(50), () => ran = true);
        debouncer.Cancel();
        await Task.Delay(200);
        Assert.False(ran);
    }

    [Fact]
    public void Cancel_WithNothingPending_AndTwice_IsHarmless()
    {
        var debouncer = new Debouncer();
        debouncer.Cancel();
        debouncer.Schedule(TimeSpan.FromSeconds(10), () => { });
        debouncer.Dispose();
        debouncer.Dispose();
    }
}
