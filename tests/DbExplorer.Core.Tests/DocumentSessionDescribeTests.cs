using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

/// <summary>The per-table describe cache of a document session: one request per table until a refresh or a close.</summary>
public sealed class DocumentSessionDescribeTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbx-docdescribe-" + Guid.NewGuid().ToString("N"));

    public DocumentSessionDescribeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class IdentityProtector : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string Unprotect(string protectedValue) => protectedValue;
    }

    private static ConnectionConfig DynamoConfig() =>
        new(Guid.NewGuid(), "dynamo", DbKind.DynamoDb, null, null, null, "eu-west-3", null, "s", false, false, false)
        {
            Aws = new AwsConfig("eu-west-3"),
        };

    private static DocumentSession NewSession(FakeDocumentClient client) =>
        new(DynamoConfig(), new FakeDocumentDriver(), client, ["orders", "customers"]);

    private static async Task WaitForDescribeCallsAsync(FakeDocumentClient client, int count)
    {
        var until = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < until)
        {
            lock (client.Described) if (client.Described.Count >= count) return;
            await Task.Delay(5);
        }

        throw new TimeoutException($"Expected {count} describe call(s).");
    }

    [Fact]
    public async Task Describe_IsCachedPerTable()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);

        var first = await session.DescribeAsync("orders", CancellationToken.None);
        var again = await session.DescribeAsync("orders", CancellationToken.None);
        await session.DescribeAsync("customers", CancellationToken.None);

        Assert.Same(first, again);
        Assert.Equal(["orders", "customers"], client.Described);
    }

    // DynamoDB table names are case-sensitive: "Orders" and "orders" are two tables, and the cached name is the request target.
    [Fact]
    public async Task Describe_NamesThatDifferOnlyByCase_AreTwoTables()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);

        var lower = await session.DescribeAsync("orders", CancellationToken.None);
        var upper = await session.DescribeAsync("Orders", CancellationToken.None);

        Assert.Equal(["orders", "Orders"], client.Described);
        Assert.Equal("orders", lower.Name);
        Assert.Equal("Orders", upper.Name);
    }

    [Fact]
    public void Dispose_DisposesTheClient_EvenWhenACancellationCallbackThrows()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);
        // A describe in flight registers on the session's lifetime token; a throwing callback must not skip the client.
        var lifetime = (CancellationTokenSource)typeof(DocumentSession)
            .GetField("_lifetime", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(session)!;
        lifetime.Token.Register(() => throw new InvalidOperationException("callback"));

        Assert.ThrowsAny<Exception>(session.Dispose);

        Assert.True(client.Disposed);
    }

    [Fact]
    public async Task Describe_ConcurrentCallsShareOneRequest()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeDocumentClient { DescribeGate = gate };
        var session = NewSession(client);

        var a = session.DescribeAsync("orders", CancellationToken.None);
        var b = session.DescribeAsync("orders", CancellationToken.None);
        await WaitForDescribeCallsAsync(client, 1);
        gate.SetResult();
        var results = await Task.WhenAll(a, b).WaitAsync(Wait);

        Assert.Same(results[0], results[1]);
        Assert.Single(client.Described);
    }

    [Fact]
    public async Task TryGetDescription_NeverStartsADescribe_AndReturnsTheCompletedOne()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);

        Assert.False(session.TryGetDescription("orders", out _));
        Assert.Empty(client.Described);

        var described = await session.DescribeAsync("orders", CancellationToken.None);

        Assert.True(session.TryGetDescription("orders", out var cached));
        Assert.Same(described, cached);
        Assert.False(session.TryGetDescription("Orders", out _));
    }

    [Fact]
    public async Task TryGetDescription_FalseWhileInFlight_FalseAfterFailure_FalseAfterTableRefresh()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeDocumentClient { DescribeGate = gate };
        var session = NewSession(client);

        var pending = session.DescribeAsync("orders", CancellationToken.None);
        await WaitForDescribeCallsAsync(client, 1);
        Assert.False(session.TryGetDescription("orders", out _));
        gate.SetResult();
        await pending.WaitAsync(Wait);
        Assert.True(session.TryGetDescription("orders", out _));

        session.ReplaceTables(["orders"]);
        Assert.False(session.TryGetDescription("orders", out _));
    }

    [Fact]
    public async Task Describe_FailureIsNotCached()
    {
        var client = new FakeDocumentClient
        {
            DescribeFailure = new ConnectionStageException(ConnectionStage.AwsPermission, "DescribeTable was refused."),
        };
        var session = NewSession(client);

        await Assert.ThrowsAsync<ConnectionStageException>(() => session.DescribeAsync("orders", CancellationToken.None));
        client.DescribeFailure = null;
        var description = await session.DescribeAsync("orders", CancellationToken.None);

        Assert.Equal("orders", description.Name);
        Assert.Equal(2, client.Described.Count);
    }

    [Fact]
    public async Task Describe_ACallerThatCancels_StopsWaiting_AndLeavesTheRequestToTheOthers()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeDocumentClient { DescribeGate = gate };
        var session = NewSession(client);
        using var cts = new CancellationTokenSource();

        var impatient = session.DescribeAsync("orders", cts.Token);
        var patient = session.DescribeAsync("orders", CancellationToken.None);
        await WaitForDescribeCallsAsync(client, 1);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
        gate.SetResult();
        var description = await patient.WaitAsync(Wait);

        Assert.Equal("orders", description.Name);
        Assert.Single(client.Described);
    }

    [Fact]
    public async Task Describe_ForceRefresh_CallsAgain()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);
        var first = await session.DescribeAsync("orders", CancellationToken.None);

        client.Descriptions["orders"] = first with { ItemCount = 42 };
        var refreshed = await session.DescribeAsync("orders", CancellationToken.None, forceRefresh: true);
        var cached = await session.DescribeAsync("orders", CancellationToken.None);

        Assert.Equal(42, refreshed.ItemCount);
        Assert.Same(refreshed, cached);   // the refresh replaced the entry
        Assert.Equal(2, client.Described.Count);
    }

    [Fact]
    public async Task RefreshTables_ClearsTheCache()
    {
        var client = new FakeDocumentClient();
        var protector = new IdentityProtector();
        var manager = new SessionManager(
            new ConfigStore(Path.Combine(_dir, "config.json"), protector), new MetadataCache(Path.Combine(_dir, "cache")), protector,
            null, documentDrivers: _ => new FakeDocumentDriver { NewClient = _ => client });
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        await session.DescribeAsync("orders", CancellationToken.None);

        await manager.RefreshDocumentTablesAsync(cfg.Id, CancellationToken.None);
        await session.DescribeAsync("orders", CancellationToken.None);

        Assert.Equal(2, client.Described.Count);
        manager.Close(cfg.Id);
    }

    [Fact]
    public async Task Describe_AfterClose_Throws()
    {
        var client = new FakeDocumentClient();
        var session = NewSession(client);
        await session.DescribeAsync("orders", CancellationToken.None);

        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.DescribeAsync("orders", CancellationToken.None));
        Assert.Single(client.Described);
    }
}
