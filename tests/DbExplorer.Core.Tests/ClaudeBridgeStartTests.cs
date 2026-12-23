using DbExplorer.Core.Claude;

namespace DbExplorer.Core.Tests;

/// <summary>The MCP server starts the app when Claude asks to open a script and the app is closed.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ClaudeBridgeStartTests
{
    // One pipe per test: the tests of the class may run beside each other.
    private static string NewPipe() => "dbExplorer.test." + Guid.NewGuid().ToString("N");

    private static Task<ClaudeAppReply> Echo(ClaudeAppRequest r, CancellationToken _) => Task.FromResult(new ClaudeAppReply(true, r.Sql));

    private static ClaudeAppRequest Open(string sql = "SELECT 1") => new(ClaudeAppRequest.OpenScript, Guid.NewGuid(), "t", sql);

    [Fact]
    public async Task OpeningAScript_StartsTheClosedApp_AndWaitsForIt()
    {
        var pipe = NewPipe();
        IDisposable? listener = null;
        var starts = 0;
        var client = new ClaudeBridge.Client(pipe, () =>
        {
            starts++;
            // The app takes a moment to come up, as the real one does.
            _ = Task.Run(async () => { await Task.Delay(700); listener = ClaudeBridge.Listen(pipe, Echo); });
        }, TimeSpan.FromSeconds(20));

        try
        {
            var reply = await client.SendAsync(Open("SELECT 42"), CancellationToken.None);
            Assert.True(reply.Ok);
            Assert.Equal("SELECT 42", reply.Message);
            Assert.Equal(1, starts);

            // Running now: the next one starts nothing.
            Assert.True((await client.SendAsync(Open(), CancellationToken.None)).Ok);
            Assert.Equal(1, starts);
        }
        finally
        {
            listener?.Dispose();
        }
    }

    [Fact]
    public async Task SeveralRequestsWhileTheAppComesUp_StartOneApp()
    {
        var pipe = NewPipe();
        IDisposable? listener = null;
        var starts = 0;
        var client = new ClaudeBridge.Client(pipe, () =>
        {
            Interlocked.Increment(ref starts);
            _ = Task.Run(async () => { await Task.Delay(700); listener = ClaudeBridge.Listen(pipe, Echo); });
        }, TimeSpan.FromSeconds(20));

        try
        {
            var replies = await Task.WhenAll(Enumerable.Range(0, 3).Select(i => client.SendAsync(Open($"SELECT {i}"), CancellationToken.None)));
            Assert.All(replies, r => Assert.True(r.Ok));
            Assert.Equal(1, starts);
        }
        finally
        {
            listener?.Dispose();
        }
    }

    [Fact]
    public async Task ARunningApp_IsNotStartedAgain()
    {
        var pipe = NewPipe();
        using var listener = ClaudeBridge.Listen(pipe, Echo);
        var starts = 0;
        var client = new ClaudeBridge.Client(pipe, () => starts++);

        Assert.True((await client.SendAsync(Open(), CancellationToken.None)).Ok);
        Assert.Equal(0, starts);
    }

    [Fact]
    public async Task OpeningAnActionTab_StartsTheClosedApp_AndCarriesTheActions()
    {
        var pipe = NewPipe();
        IDisposable? listener = null;
        var starts = 0;
        var client = new ClaudeBridge.Client(pipe, () =>
        {
            starts++;
            listener = ClaudeBridge.Listen(pipe, (r, _) => Task.FromResult(new ClaudeAppReply(true, r.Actions![0].Sql)));
        }, TimeSpan.FromSeconds(20));

        try
        {
            var request = new ClaudeAppRequest(ClaudeAppRequest.OpenActions, Title: "t",
                Actions: [new ClaudeAction(Guid.NewGuid(), "a", null, "SELECT 7")]);
            var reply = await client.SendAsync(request, CancellationToken.None);
            Assert.Equal("SELECT 7", reply.Message);
            Assert.Equal(1, starts);
        }
        finally
        {
            listener?.Dispose();
        }
    }

    [Fact]
    public async Task ReadingTheActiveTab_NeverStartsTheApp()
    {
        var starts = 0;
        var client = new ClaudeBridge.Client(NewPipe(), () => starts++);

        var reply = await client.SendAsync(new ClaudeAppRequest(ClaudeAppRequest.ActiveTab), CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.Equal(ClaudeBridge.NotRunning, reply.Message);
        Assert.Equal(0, starts);
    }

    [Fact]
    public async Task WithoutAStarter_AClosedApp_IsReportedAsBefore()
    {
        var reply = await new ClaudeBridge.Client(NewPipe()).SendAsync(Open(), CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.Equal(ClaudeBridge.NotRunning, reply.Message);
    }

    [Fact]
    public async Task AnAppThatCannotBeStarted_IsSaidSo()
    {
        var client = new ClaudeBridge.Client(NewPipe(), () => throw new InvalidOperationException("no exe"));

        var reply = await client.SendAsync(Open(), CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.Equal(ClaudeBridge.StartFailed, reply.Message);
    }

    [Fact]
    public async Task AnAppThatNeverAnswers_TimesOut_WithAMessage()
    {
        var starts = 0;
        var client = new ClaudeBridge.Client(NewPipe(), () => starts++, TimeSpan.FromMilliseconds(300));

        var reply = await client.SendAsync(Open(), CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.Equal(ClaudeBridge.StartTimedOut, reply.Message);
        Assert.Equal(1, starts);
    }
}
