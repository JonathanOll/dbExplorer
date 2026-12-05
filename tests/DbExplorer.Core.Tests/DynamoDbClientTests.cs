using Amazon.Runtime;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

/// <summary>
/// The credentials of a DynamoDB client are resolved once and kept (an SSO exchange costs about 0.6 s). No real ~/.aws: the
/// resolver is a counting stand-in, and the only network is a closed loopback port.
/// </summary>
[Collection(AwsEnvironmentCollection.Name)]
public sealed class DynamoDbClientTests
{
    private const string ClosedPort = "http://127.0.0.1:1";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private static ConnectionConfig Local() =>
        new(Guid.NewGuid(), "local", DbKind.DynamoDb, null, null, null, "", null, null, false, false, true)
        {
            Aws = new AwsConfig("", AwsAuthKind.Local, null, ClosedPort),
        };

    private static (AWSCredentials, string) LocalKeys() => (new BasicAWSCredentials("local", "local"), "us-east-1");

    /// <summary>
    /// Keys that pass the client's first fetch (the build) and fail every later one, which the SDK makes to sign a request:
    /// a call then fails as soon as it reaches the built client, with no network.
    /// </summary>
    private sealed class SigningFails(Func<Exception> failure, Action? onSign = null) : AWSCredentials
    {
        private int _fetches;

        public override ImmutableCredentials GetCredentials() => Fetch();

        public override Task<ImmutableCredentials> GetCredentialsAsync() => Task.FromResult(Fetch());

        private ImmutableCredentials Fetch()
        {
            if (Interlocked.Increment(ref _fetches) == 1) return new ImmutableCredentials("local", "local", null);
            onSign?.Invoke();
            throw failure();
        }
    }

    private static (AWSCredentials, string) Unsignable() =>
        (new SigningFails(() => new HttpRequestException("refused")), "us-east-1");

    [Fact]
    public async Task Credentials_AreResolvedOnce_AcrossCalls()
    {
        using var env = new AwsEnvironmentScope();
        var calls = 0;
        using var client = new DynamoDbClient(Local(), null, 100, () =>
        {
            Interlocked.Increment(ref calls);
            return LocalKeys();
        });

        var first = await Assert.ThrowsAsync<ConnectionStageException>(() => client.TestAsync(CancellationToken.None));
        var second = await Assert.ThrowsAsync<ConnectionStageException>(() => client.TestAsync(CancellationToken.None));

        // Both reached the endpoint: the client was built, then kept.
        Assert.Equal(ConnectionStage.AwsEndpoint, first.Stage);
        Assert.Equal(ConnectionStage.AwsEndpoint, second.Stage);
        Assert.Equal(1, calls);
        Assert.True(client.HasClient);
    }

    [Fact]
    public async Task FailedResolution_IsNotKept_TheNextCallRetries()
    {
        using var env = new AwsEnvironmentScope();
        var calls = 0;
        using var client = new DynamoDbClient(Local(), null, 100, () =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new ConnectionStageException(ConnectionStage.AwsCredentials, "Choose an AWS profile.");
            return Unsignable();
        });

        var first = await Assert.ThrowsAsync<ConnectionStageException>(() => client.TestAsync(CancellationToken.None));
        Assert.Equal(ConnectionStage.AwsCredentials, first.Stage);
        Assert.False(client.HasClient);

        var second = await Assert.ThrowsAsync<ConnectionStageException>(() => client.TestAsync(CancellationToken.None));
        Assert.Equal(ConnectionStage.AwsEndpoint, second.Stage);
        Assert.Equal(2, calls);
        Assert.True(client.HasClient);
    }

    [Fact]
    public async Task ConcurrentFirstCalls_ShareOneResolution()
    {
        using var env = new AwsEnvironmentScope();
        var calls = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var client = new DynamoDbClient(Local(), null, 100, () =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(Wait);
            return Unsignable();
        });

        // Task.Run: the resolver runs on the caller's thread and blocks it.
        var first = Task.Run(() => client.TestAsync(CancellationToken.None));
        Assert.True(entered.Wait(Wait));
        var second = Task.Run(() => client.TestAsync(CancellationToken.None));
        for (var i = 0; i < 20 && Volatile.Read(ref calls) < 2; i++) await Task.Delay(10);   // a second build would start now
        release.Set();

        var a = await Assert.ThrowsAsync<ConnectionStageException>(() => first.WaitAsync(Wait));
        var b = await Assert.ThrowsAsync<ConnectionStageException>(() => second.WaitAsync(Wait));
        Assert.Equal(ConnectionStage.AwsEndpoint, a.Stage);
        Assert.Equal(ConnectionStage.AwsEndpoint, b.Stage);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task DisposedDuringTheBuild_DropsTheBuiltClient()
    {
        using var env = new AwsEnvironmentScope();
        var calls = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var client = new DynamoDbClient(Local(), null, 100, () =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            release.Wait(Wait);
            return LocalKeys();
        });

        var call = Task.Run(() => client.TestAsync(CancellationToken.None));
        Assert.True(entered.Wait(Wait));
        client.Dispose();
        release.Set();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => call.WaitAsync(Wait));
        Assert.False(client.HasClient);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.TestAsync(CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task DisposedDuringARequest_ThrowsObjectDisposed_NotANetworkError()
    {
        using var env = new AwsEnvironmentScope();
        DynamoDbClient? client = null;
        // The SDK may fail a request whose client is disposed under it with a cancellation or a network error.
        client = new DynamoDbClient(Local(), null, 100, () =>
            (new SigningFails(() => new TaskCanceledException("A task was canceled."), () => client!.Dispose()), "us-east-1"));

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ListTablesAsync(CancellationToken.None));
    }

    private static DocumentItem Row(string pk) => new([new("pk", new DocString(pk))]);

    private static DocumentKey KeyOf(string pk) => new([new("pk", new DocString(pk))]);

    [Fact]
    public async Task Writes_FailingInTransit_AreClassifiedWithTheMaybeAppliedHint()
    {
        using var env = new AwsEnvironmentScope();
        using var client = new DynamoDbClient(Local(), null, 100, Unsignable);

        var put = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.PutItemAsync(new PutItemRequest("t", Row("a"), null), CancellationToken.None));
        var update = await Assert.ThrowsAsync<ConnectionStageException>(() => client.UpdateItemAsync(
            new UpdateItemRequest("t", KeyOf("a"), [new AttributeChange("x", new DocString("1"))], []), CancellationToken.None));
        var delete = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.DeleteItemAsync(new DeleteItemRequest("t", KeyOf("a")), CancellationToken.None));

        foreach (var ex in new[] { put, update, delete })
        {
            Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
            Assert.EndsWith("The write may have been applied: reload the item to check.", ex.Message);
        }
    }

    [Fact]
    public async Task Reads_FailingInTransit_HaveNoMaybeAppliedHint()
    {
        using var env = new AwsEnvironmentScope();
        using var client = new DynamoDbClient(Local(), null, 100, Unsignable);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(() => client.ListTablesAsync(CancellationToken.None));

        Assert.DoesNotContain("may have been applied", ex.Message);
    }

    [Fact]
    public async Task Write_CancelledByTheCaller_StaysACancellation()
    {
        using var env = new AwsEnvironmentScope();
        using var client = new DynamoDbClient(Local(), null, 100, LocalKeys);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.PutItemAsync(new PutItemRequest("t", Row("a"), null), cts.Token));
    }

    [Fact]
    public void ConditionFailed_CarriesTheStoredItem_WhenTheServiceSentIt()
    {
        var with = new Amazon.DynamoDBv2.Model.ConditionalCheckFailedException("no")
        {
            Item = new Dictionary<string, Amazon.DynamoDBv2.Model.AttributeValue> { ["pk"] = new() { S = "a" } },
        };
        var without = new Amazon.DynamoDBv2.Model.ConditionalCheckFailedException("no");

        var a = DynamoDbClient.ConditionFailed(with);
        var b = DynamoDbClient.ConditionFailed(without);

        Assert.Equal(WriteOutcome.ConditionFailed, a.Outcome);
        Assert.Equal(new DocString("a"), a.Item!.Attributes.Single().Value);
        Assert.Equal(WriteOutcome.ConditionFailed, b.Outcome);
        Assert.Null(b.Item);
    }
}
