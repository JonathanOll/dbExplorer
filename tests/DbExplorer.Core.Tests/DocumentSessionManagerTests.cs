using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using Microsoft.Data.Sqlite;

namespace DbExplorer.Core.Tests;

/// <summary>A document client whose table listing waits on its own gate, so a test can hold one connect while others run.</summary>
internal sealed class FakeDocumentClient : IDocumentClient
{
    private int _disposed;

    public TaskCompletionSource ListGate { get; set; } = CompletedGate();
    public TaskCompletionSource ListEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IReadOnlyList<string> Tables { get; set; } = ["orders", "customers"];
    public Exception? ListFailure { get; set; }
    public int ListCalls;
    public bool TestCalled { get; private set; }
    public bool Disposed => Volatile.Read(ref _disposed) != 0;
    public int DisposeCount => Volatile.Read(ref _disposed);

    public async Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref ListCalls);
        ListEntered.TrySetResult();
        await ListGate.Task.ConfigureAwait(false);   // ignores ct on purpose: a close must be caught by the registration check
        if (ListFailure is { } failure) throw failure;
        return Tables;
    }

    public List<object> WriteRequests { get; } = [];

    public Task<DocumentWriteResult> PutItemAsync(PutItemRequest request, CancellationToken ct) => Record(request);
    public Task<DocumentWriteResult> UpdateItemAsync(UpdateItemRequest request, CancellationToken ct) => Record(request);
    public Task<DocumentWriteResult> DeleteItemAsync(DeleteItemRequest request, CancellationToken ct) => Record(request);

    private Task<DocumentWriteResult> Record(object request)
    {
        lock (WriteRequests) WriteRequests.Add(request);
        throw new NotSupportedException("Scripted by the editing tasks.");
    }

    public Task TestAsync(CancellationToken ct)
    {
        TestCalled = true;
        return Task.CompletedTask;
    }

    /// <summary>Canned descriptions by table name; a table without one answers with a bare partition key.</summary>
    public Dictionary<string, TableDescription> Descriptions { get; } = new(StringComparer.Ordinal);
    public List<string> Described { get; } = [];
    public TaskCompletionSource DescribeGate { get; set; } = CompletedGate();
    public Exception? DescribeFailure { get; set; }

    public async Task<TableDescription> DescribeTableAsync(string table, CancellationToken ct)
    {
        lock (Described) Described.Add(table);
        await DescribeGate.Task.ConfigureAwait(false);
        if (DescribeFailure is { } failure) throw failure;
        return Descriptions.TryGetValue(table, out var description)
            ? description
            : new TableDescription(table, [new KeyAttribute("id", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST",
                null, null, 0, 0, null, null, "ACTIVE");
    }

    /// <summary>Canned pages by the text of the cursor's first key value; the empty text answers the first page.</summary>
    public Dictionary<string, DocumentPage> Pages { get; } = new(StringComparer.Ordinal);
    public List<DocumentPageRequest> Requests { get; } = [];
    public TaskCompletionSource ReadGate { get; set; } = CompletedGate();
    public Exception? ReadFailure { get; set; }

    /// <summary>Pages returned by <see cref="ExecutePartiQlAsync"/> in order; an empty queue answers an empty last page.</summary>
    public Queue<PartiQlPage> PartiQlPages { get; } = new();
    public List<PartiQlRequest> PartiQlRequests { get; } = [];
    public Exception? PartiQlFailure { get; set; }

    public Task<PartiQlPage> ExecutePartiQlAsync(PartiQlRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (PartiQlRequests) PartiQlRequests.Add(request);
        if (PartiQlFailure is { } failure) throw failure;
        return Task.FromResult(PartiQlPages.Count > 0 ? PartiQlPages.Dequeue() : new PartiQlPage([], null, null));
    }

    public async Task<DocumentPage> ReadPageAsync(DocumentPageRequest request, CancellationToken ct)
    {
        lock (Requests) Requests.Add(request);
        await ReadGate.Task.ConfigureAwait(false);
        if (ReadFailure is { } failure) throw failure;
        var key = CursorKey(request.Cursor);
        return Pages.TryGetValue(key, out var page) ? page : new DocumentPage([], null, 0, null);
    }

    /// <summary>The key a test files a page under: the text of the cursor's first value, empty for no cursor.</summary>
    public static string CursorKey(DocumentCursor? cursor) => cursor is null
        ? ""
        : DocumentValueFormat.ToJson(cursor.LastKey[0].Value, indented: false).Trim('"');

    public void Dispose() => Interlocked.Increment(ref _disposed);

    public static TaskCompletionSource CompletedGate()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gate.SetResult();
        return gate;
    }
}

/// <summary>Counts the clients it creates and records the secret it was given.</summary>
internal sealed class FakeDocumentDriver : IDocumentDriver
{
    private readonly object _lock = new();
    private readonly List<FakeDocumentClient> _clients = [];
    private int _created;

    /// <summary>Builds the n-th client (0-based); defaults to a client that answers at once.</summary>
    public Func<int, FakeDocumentClient> NewClient { get; set; } = _ => new FakeDocumentClient();
    public string? LastSecret { get; private set; }
    public int CreateCount => Volatile.Read(ref _created);

    public IReadOnlyList<FakeDocumentClient> Clients
    {
        get { lock (_lock) return [.. _clients]; }
    }

    public DbKind Kind => DbKind.DynamoDb;

    public IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret)
    {
        var index = Interlocked.Increment(ref _created) - 1;
        var client = NewClient(index);
        lock (_lock)
        {
            LastSecret = plainSecret;
            _clients.Add(client);
        }

        return client;
    }
}

public class DocumentSessionManagerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbx-docsessions-" + Guid.NewGuid().ToString("N"));
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public DocumentSessionManagerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class IdentityProtector : ISecretProtector
    {
        public string Protect(string plain) => plain;
        public string Unprotect(string protectedValue) => protectedValue;
    }

    private string CacheDir => Path.Combine(_dir, "cache");

    private SessionManager NewManager(FakeDocumentDriver docs, Func<DbKind, IDbDriver>? relational = null, Func<Action, Task>? teardown = null)
    {
        var protector = new IdentityProtector();
        return new SessionManager(
            new ConfigStore(Path.Combine(_dir, "config.json"), protector), new MetadataCache(CacheDir), protector,
            relational, documentDrivers: _ => docs)
        {
            RunTeardown = teardown ?? Task.Run,
        };
    }

    private static ConnectionConfig DynamoConfig(string region = "eu-west-3") =>
        new(Guid.NewGuid(), "dynamo", DbKind.DynamoDb, null, null, null, region, null, "s", false, false, false)
        {
            Aws = new AwsConfig(region),
        };

    private string CreateSqliteFile()
    {
        var file = Path.Combine(_dir, "test.db");
        using (var c = new SqliteConnection($"Data Source={file}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE users (id INTEGER PRIMARY KEY)";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        return file;
    }

    private static ConnectionConfig SqliteConfig(string path) =>
        new(Guid.NewGuid(), "local", DbKind.Sqlite, null, null, null, path, null, null, false, false, false);

    private static FakeDocumentClient Blocked() => new() { ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };

    private bool CacheHasFiles() => Directory.Exists(CacheDir) && Directory.GetFiles(CacheDir, "*", SearchOption.AllDirectories).Length > 0;

    [Fact]
    public async Task GetOrOpenDocument_ListsTables_AndRegisters()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        Assert.Equal(["customers", "orders"], session.Tables);
        Assert.Same(session, manager.FindDocument(cfg.Id));
        Assert.Null(manager.Find(cfg.Id));
        Assert.Empty(manager.Open);
        Assert.Equal("s", docs.LastSecret);
        Assert.Same(docs, session.Driver);
        Assert.Same(docs.Clients[0], session.Client);
    }

    [Fact]
    public async Task GetOrOpenDocument_WritesOnlyTheTableNames_NoRoutines()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        var files = Directory.GetFiles(CacheDir, "*", SearchOption.AllDirectories);
        Assert.Equal(cfg.Id.ToString("N") + ".json", Path.GetFileName(Assert.Single(files)));   // no .routines.json
        Assert.Equal(["customers", "orders"], new MetadataCache(CacheDir).Load(cfg).Select(t => t.Ref.Name));
    }

    [Fact]
    public async Task RefreshDocumentTables_RewritesTheCachedNames()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        docs.Clients[0].Tables = ["zeta", "Alpha"];

        await manager.RefreshDocumentTablesAsync(cfg.Id, CancellationToken.None);

        Assert.Equal(["Alpha", "zeta"], new MetadataCache(CacheDir).Load(cfg).Select(t => t.Ref.Name));
    }

    [Fact]
    public async Task RefreshDocumentTables_AfterClose_DoesNotRewriteTheCachedNames()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        var client = docs.Clients[0];
        client.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Tables = ["new"];

        var refresh = manager.RefreshDocumentTablesAsync(cfg.Id, CancellationToken.None);
        await WaitUntil(() => Volatile.Read(ref client.ListCalls) == 2);
        manager.Remove(cfg.Id);   // deleted connection: its cache goes with it
        client.ListGate.SetResult();
        await refresh.WaitAsync(Wait);

        Assert.False(CacheHasFiles());
    }

    [Fact]
    public async Task GetOrOpen_DocumentConnection_Throws_AndRegistersNothing()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetOrOpenAsync(cfg, CancellationToken.None));

        Assert.Contains("GetOrOpenDocumentAsync", ex.Message);
        Assert.Equal($"'{cfg.Name}' is a {cfg.Kind.Display()} connection: open it with GetOrOpenDocumentAsync.", ex.Message);
        Assert.Equal(0, docs.CreateCount);
        Assert.Null(manager.FindAny(cfg.Id));
    }

    [Fact]
    public async Task GetOrOpenDocument_RelationalConnection_Throws()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = SqliteConfig(CreateSqliteFile());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None));

        Assert.Contains("GetOrOpenAsync", ex.Message);
        Assert.Null(manager.FindAny(cfg.Id));
        Assert.Empty(manager.Open);
    }

    [Fact]
    public async Task GetOrOpenDocument_SecondCall_ReturnsTheSameSession()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var first = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        var second = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        Assert.Same(first, second);
        Assert.Equal(1, docs.CreateCount);
    }

    [Fact]
    public async Task GetOrOpenDocument_ConcurrentCalls_ShareOneAttempt()
    {
        var client = Blocked();
        var docs = new FakeDocumentDriver { NewClient = _ => client };
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var calls = Enumerable.Range(0, 5).Select(_ => manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None)).ToList();
        await client.ListEntered.Task.WaitAsync(Wait);
        client.ListGate.SetResult();
        var sessions = await Task.WhenAll(calls).WaitAsync(Wait);

        Assert.All(sessions, s => Assert.Same(sessions[0], s));
        Assert.Equal(1, docs.CreateCount);
    }

    [Fact]
    public async Task GetOrOpenDocument_RegionChanged_ReplacesTheSession()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        var first = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        var second = await manager.GetOrOpenDocumentAsync(
            cfg with { Database = "us-east-1", Aws = new AwsConfig("us-east-1") }, CancellationToken.None);

        Assert.NotSame(first, second);
        Assert.Same(second, manager.FindDocument(cfg.Id));
        Assert.True(docs.Clients[0].Disposed);
        Assert.False(docs.Clients[1].Disposed);
        Assert.Throws<ObjectDisposedException>(() => first.Client);
    }

    [Fact]
    public async Task Close_DuringDocumentOpen_NeverRegisters_AndDisposesTheClient()
    {
        var client = Blocked();
        var docs = new FakeDocumentDriver { NewClient = _ => client };
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var open = manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        await client.ListEntered.Task.WaitAsync(Wait);
        manager.Close(cfg.Id);
        client.ListGate.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
        Assert.Null(manager.FindDocument(cfg.Id));
        await WaitUntil(() => client.Disposed);
        Assert.Equal(1, client.DisposeCount);
    }

    [Fact]
    public async Task GetOrOpenDocument_ConfigEditedDuringOpen_OldAttemptIsDiscarded()
    {
        var oldClient = Blocked();
        var docs = new FakeDocumentDriver { NewClient = i => i == 0 ? oldClient : new FakeDocumentClient() };
        var manager = NewManager(docs);
        var old = DynamoConfig();
        var edited = old with { Database = "us-east-1", Aws = new AwsConfig("us-east-1") };

        var first = manager.GetOrOpenDocumentAsync(old, CancellationToken.None);
        await oldClient.ListEntered.Task.WaitAsync(Wait);
        var second = await manager.GetOrOpenDocumentAsync(edited, CancellationToken.None);   // does not join the old attempt
        oldClient.ListGate.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal("us-east-1", second.Config.Aws!.Region);
        Assert.Same(second, manager.FindDocument(old.Id));
        await WaitUntil(() => oldClient.Disposed);
        Assert.False(docs.Clients[1].Disposed);
    }

    [Fact]
    public async Task GetOrOpenDocument_JoiningAConnectInFlight_ProducesASessionWithTheNewestFlag()
    {
        var client = Blocked();
        var docs = new FakeDocumentDriver { NewClient = _ => client };
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var first = manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        await client.ListEntered.Task.WaitAsync(Wait);
        var second = manager.GetOrOpenDocumentAsync(cfg with { ReadOnly = true }, CancellationToken.None);
        client.ListGate.SetResult();

        var session = await first.WaitAsync(Wait);
        Assert.Same(session, await second.WaitAsync(Wait));
        Assert.True(session.Config.ReadOnly);
    }

    [Fact]
    public async Task ListTablesFails_PropagatesAndNextCallRetries()
    {
        var failing = new FakeDocumentClient { ListFailure = new InvalidOperationException("boom: no route") };
        var docs = new FakeDocumentDriver { NewClient = i => i == 0 ? failing : new FakeDocumentClient() };
        var manager = NewManager(docs);
        var cfg = DynamoConfig();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None));

        Assert.Equal("boom: no route", ex.Message);
        Assert.Null(manager.FindDocument(cfg.Id));
        Assert.True(failing.Disposed);
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        Assert.NotNull(session);
        Assert.Equal(2, docs.CreateCount);
    }

    [Fact]
    public async Task CancelledWhileListing_DisposesTheClient()
    {
        var client = Blocked();
        var docs = new FakeDocumentDriver { NewClient = _ => client };
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        using var cts = new CancellationTokenSource();

        var open = manager.GetOrOpenDocumentAsync(cfg, cts.Token);
        await client.ListEntered.Task.WaitAsync(Wait);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
        client.ListGate.SetResult();

        await WaitUntil(() => client.Disposed);
        Assert.Null(manager.FindDocument(cfg.Id));
    }

    [Fact]
    public async Task Close_DisposesTheDocumentClient()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        manager.Close(cfg.Id);

        Assert.True(docs.Clients[0].Disposed);
        Assert.Null(manager.FindDocument(cfg.Id));
        Assert.Throws<ObjectDisposedException>(() => session.Client);
        session.Dispose();
        Assert.Equal(1, docs.Clients[0].DisposeCount);
    }

    [Fact]
    public async Task CloseInBackground_DisposesIt()
    {
        Action? teardown = null;
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs, teardown: action => { teardown = action; return Task.CompletedTask; });
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        await manager.CloseInBackground(cfg.Id);

        // Closed at once, even though the teardown has not run yet.
        Assert.Null(manager.FindDocument(cfg.Id));
        Assert.Throws<ObjectDisposedException>(() => session.Client);
        Assert.False(docs.Clients[0].Disposed);
        Assert.NotNull(teardown);
        teardown();
        Assert.True(docs.Clients[0].Disposed);
    }

    [Fact]
    public async Task RefreshDocumentTables_ReplacesTheList()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        docs.Clients[0].Tables = ["zeta", "Alpha", "beta"];

        await manager.RefreshDocumentTablesAsync(cfg.Id, CancellationToken.None);

        Assert.Equal(["Alpha", "beta", "zeta"], session.Tables);
        Assert.Equal(2, docs.Clients[0].ListCalls);
    }

    [Fact]
    public async Task RefreshDocumentTables_NotOpen_IsANoOp()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);

        await manager.RefreshDocumentTablesAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(0, docs.CreateCount);
    }

    [Fact]
    public async Task RefreshDocumentTables_AfterClose_DoesNotResurrect()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);
        var client = docs.Clients[0];
        client.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Tables = ["new"];

        var refresh = manager.RefreshDocumentTablesAsync(cfg.Id, CancellationToken.None);
        await WaitUntil(() => Volatile.Read(ref client.ListCalls) == 2);
        manager.Close(cfg.Id);
        client.ListGate.SetResult();
        await refresh.WaitAsync(Wait);

        Assert.Null(manager.FindAny(cfg.Id));
        Assert.Equal(["customers", "orders"], session.Tables);
    }

    [Fact]
    public async Task FindAny_ReturnsBothFamilies()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var dynamo = DynamoConfig();
        var sqlite = SqliteConfig(CreateSqliteFile());

        var document = await manager.GetOrOpenDocumentAsync(dynamo, CancellationToken.None);
        var relational = await manager.GetOrOpenAsync(sqlite, CancellationToken.None);

        Assert.Same(document, manager.FindAny(dynamo.Id));
        Assert.Same(relational, manager.FindAny(sqlite.Id));
        Assert.Null(manager.FindDocument(sqlite.Id));
        Assert.Same(relational, Assert.Single(manager.Open));
        manager.Close(sqlite.Id);
    }

    [Fact]
    public async Task UpdateConfig_ReadOnly_ReachesTheDocumentSession()
    {
        var docs = new FakeDocumentDriver();
        var manager = NewManager(docs);
        var cfg = DynamoConfig();
        var session = await manager.GetOrOpenDocumentAsync(cfg, CancellationToken.None);

        manager.FindAny(cfg.Id)!.UpdateConfig(cfg with { ReadOnly = true });

        Assert.True(session.Config.ReadOnly);
        Assert.Throws<ArgumentException>(() => session.UpdateConfig(cfg with { Id = Guid.NewGuid() }));

        // The same through a cosmetic change at open time.
        var again = await manager.GetOrOpenDocumentAsync(cfg with { Name = "renamed" }, CancellationToken.None);
        Assert.Same(session, again);
        Assert.Equal("renamed", session.Config.Name);
    }

    [Fact]
    public async Task TestAsync_DocumentKind_UsesTheDocumentDriver_NotDriverFactory()
    {
        var docs = new FakeDocumentDriver();
        var relationalCalls = 0;
        var manager = NewManager(docs, relational: _ =>
        {
            Interlocked.Increment(ref relationalCalls);
            throw new InvalidOperationException("relational driver used");
        });
        var cfg = DynamoConfig();

        await manager.TestAsync(cfg, "plain", CancellationToken.None);

        Assert.Equal(0, relationalCalls);
        var client = Assert.Single(docs.Clients);
        Assert.True(client.TestCalled);
        Assert.True(client.Disposed);
        Assert.Equal("plain", docs.LastSecret);
        Assert.Null(manager.FindAny(cfg.Id));

        // The static test goes through DocumentDriverFactory to the real DynamoDB driver: a Local emulator on a closed port
        // fails at the endpoint stage, without touching the developer's AWS files.
        var local = cfg with { Database = "", Aws = new AwsConfig("", AwsAuthKind.Local, null, "http://127.0.0.1:1") };
        var ex = await Assert.ThrowsAsync<ConnectionStageException>(() => SessionManager.TestConnectionAsync(local, null, CancellationToken.None));
        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
    }

    [Fact]
    public void DocumentDriverFactory_GivesTheDynamoDbDriver_AndRefusesOtherKinds()
    {
        var driver = DocumentDriverFactory.For(DbKind.DynamoDb);

        Assert.IsType<DynamoDbDriver>(driver);
        Assert.Equal(DbKind.DynamoDb, driver.Kind);
        Assert.Same(driver, DocumentDriverFactory.For(DbKind.DynamoDb));
        var ex = Assert.Throws<NotSupportedException>(() => DocumentDriverFactory.For(DbKind.Sqlite));
        Assert.Equal("No document driver available for Sqlite.", ex.Message);
    }

    [Fact]
    public void DocumentSession_SortsTablesIgnoringCase_AndKeepsACopy()
    {
        var source = new List<string> { "b", "A", "c" };
        var session = new DocumentSession(DynamoConfig(), new FakeDocumentDriver(), new FakeDocumentClient(), source);
        source.Add("zz");

        Assert.Equal(["A", "b", "c"], session.Tables);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(10);
        }
    }
}
