using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

/// <summary>
/// Opt-in: env <c>DBX_DYNAMODB=http://127.0.0.1:8000</c> (<c>docker run -p 8000:8000 amazon/dynamodb-local</c>). Creates
/// uniquely named tables and deletes them.
/// </summary>
public sealed class DynamoDbIntegrationTests : IAsyncLifetime
{
    private static readonly string? Endpoint = Environment.GetEnvironmentVariable("DBX_DYNAMODB");
    private readonly string _prefix = "dbx_" + Guid.NewGuid().ToString("N")[..8] + "_";
    private AmazonDynamoDBClient? _raw;
    private readonly List<string> _extraTables = [];

    private string[] Tables => [_prefix + "a", _prefix + "b", _prefix + "c"];

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Endpoint)) return;   // runs before Skip.If: nothing to set up without a server
        _raw = new AmazonDynamoDBClient(
            new BasicAWSCredentials("local", "local"),
            new AmazonDynamoDBConfig { ServiceURL = Endpoint, AuthenticationRegion = AwsRegions.LocalSigningRegion });
        foreach (var table in Tables)
        {
            await _raw.CreateTableAsync(new CreateTableRequest
            {
                TableName = table,
                KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
                AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
                BillingMode = BillingMode.PAY_PER_REQUEST,
            });
        }
    }

    public async Task DisposeAsync()
    {
        if (_raw is null) return;
        foreach (var table in Tables.Concat(_extraTables))
        {
            try { await _raw.DeleteTableAsync(table); }
            catch (ResourceNotFoundException) { /* already gone */ }
        }

        _raw.Dispose();
    }

    private static ConnectionConfig Config(string endpoint) =>
        new(Guid.NewGuid(), "local", DbKind.DynamoDb, null, null, null, "", null, null, false, false, true)
        {
            Aws = new AwsConfig("", AwsAuthKind.Local, null, endpoint),
        };

    [SkippableFact]
    public async Task ListTables_SeesTheNewTables_AcrossPages()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config(Endpoint!), null, pageSize: 1);

        var names = await client.ListTablesAsync(CancellationToken.None);

        foreach (var table in Tables)
            Assert.Contains(table, names);
    }

    [SkippableFact]
    public async Task Test_Succeeds()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        await client.TestAsync(CancellationToken.None);
    }

    [SkippableFact]
    public async Task WrongPort_FailsAtTheEndpointStage()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config("http://127.0.0.1:1"), null);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(() => client.TestAsync(CancellationToken.None));

        Assert.Equal(ConnectionStage.AwsEndpoint, ex.Stage);
    }

    /// <summary>A table with a number sort key, a global index on <c>gk</c> and a local index on <c>lk</c>.</summary>
    private async Task<string> CreateRichTableAsync()
    {
        var name = "dbx_" + Guid.NewGuid().ToString("N")[..8] + "_t";
        _extraTables.Add(name);
        await _raw!.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("sk", ScalarAttributeType.N),
                new AttributeDefinition("gk", ScalarAttributeType.S),
                new AttributeDefinition("lk", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = "gsi1",
                    KeySchema = [new KeySchemaElement("gk", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "lsi1",
                    KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("lk", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        });
        return name;
    }

    private async Task PutAsync(string table, params Dictionary<string, AttributeValue>[] items)
    {
        foreach (var item in items)
            await _raw!.PutItemAsync(new PutItemRequest { TableName = table, Item = item });
    }

    private static Dictionary<string, AttributeValue> Item(string pk, int sk, params (string Name, AttributeValue Value)[] more)
    {
        var item = new Dictionary<string, AttributeValue> { ["pk"] = new() { S = pk }, ["sk"] = new() { N = sk.ToString() } };
        foreach (var (name, value) in more) item[name] = value;
        return item;
    }

    private static AttributeValue S(string text) => new() { S = text };

    private static DocumentPageRequest Scan(string table, int limit = 100, DocumentCursor? cursor = null,
        params AttributeFilter[] filters) => new(table, null, null, filters, cursor, limit);

    private static DocumentValue Get(DocumentItem item, string name) =>
        item.TryGet(name, out var value) ? value : throw new InvalidOperationException("no attribute " + name);

    [SkippableFact]
    public async Task Describe_ReturnsKeysAndIndexes()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var d = await client.DescribeTableAsync(table, CancellationToken.None);

        Assert.Equal(table, d.Name);
        Assert.Equal([new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)], d.Keys);
        Assert.Equal("PAY_PER_REQUEST", d.BillingMode);
        var gsi = Assert.Single(d.Indexes, i => i.Name == "gsi1");
        Assert.Equal(IndexKind.Global, gsi.Kind);
        Assert.Equal([new KeyAttribute("gk", "S", KeyRole.Partition)], gsi.Keys);
        var lsi = Assert.Single(d.Indexes, i => i.Name == "lsi1");
        Assert.Equal(IndexKind.Local, lsi.Kind);
        Assert.Equal([new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("lk", "S", KeyRole.Sort)], lsi.Keys);
        Assert.Equal("KEYS_ONLY", lsi.Projection);
    }

    [SkippableFact]
    public async Task Describe_MissingTable_IsClassified()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.DescribeTableAsync(_prefix + "missing", CancellationToken.None));

        Assert.Equal(ConnectionStage.AwsRequest, ex.Stage);
    }

    [SkippableFact]
    public async Task Scan_FollowsTheCursorToTheEnd()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Enumerable.Range(1, 5).Select(i => Item("a", i)).ToArray());
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var sizes = new List<int>();
        DocumentCursor? cursor = null;
        do
        {
            var page = await client.ReadPageAsync(Scan(table, limit: 2, cursor: cursor), CancellationToken.None);
            sizes.Add(page.Items.Count);
            cursor = page.Next;
        } while (cursor is not null);

        Assert.Equal([2, 2, 1], sizes);
    }

    [SkippableFact]
    public async Task Query_KeyCondition_BeginsWith_AndIndex()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table,
            Item("a", 1, ("gk", S("g1")), ("lk", S("apple"))),
            Item("a", 2, ("gk", S("g1")), ("lk", S("apricot"))),
            Item("a", 3, ("gk", S("g2")), ("lk", S("banana"))),
            Item("b", 1, ("gk", S("g1")), ("lk", S("apple"))));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var byRange = await client.ReadPageAsync(new DocumentPageRequest(table, null,
            new KeyCondition("pk", new DocString("a"), new SortCondition("sk", SortOp.Ge, new DocNumber("2"), null)),
            [], null, 100), CancellationToken.None);
        var byBegins = await client.ReadPageAsync(new DocumentPageRequest(table, "lsi1",
            new KeyCondition("pk", new DocString("a"), new SortCondition("lk", SortOp.BeginsWith, new DocString("ap"), null)),
            [], null, 100), CancellationToken.None);
        var byGlobal = await client.ReadPageAsync(new DocumentPageRequest(table, "gsi1",
            new KeyCondition("gk", new DocString("g1"), null), [], null, 100), CancellationToken.None);

        Assert.Equal(["2", "3"], byRange.Items.Select(i => ((DocNumber)Get(i, "sk")).Text));
        Assert.Equal(2, byBegins.Items.Count);
        Assert.All(byBegins.Items, i => Assert.StartsWith("ap", ((DocString)Get(i, "lk")).Text));
        Assert.Equal(3, byGlobal.Items.Count);
    }

    [SkippableFact]
    public async Task Scan_AndQuery_WithReservedAndDottedNames()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table,
            Item("a", 1, ("status", S("open")), ("first name", S("Bob")), ("a.b", S("x"))),
            Item("a", 2, ("status", S("closed")), ("first name", S("Al")), ("a.b", S("y"))));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        foreach (var filter in new[]
                 {
                     new AttributeFilter("status", FilterOp.Eq, new DocString("open")),
                     new AttributeFilter("first name", FilterOp.BeginsWith, new DocString("Bo")),
                     new AttributeFilter("a.b", FilterOp.Eq, new DocString("x")),
                 })
        {
            var scanned = await client.ReadPageAsync(Scan(table, filters: filter), CancellationToken.None);
            var queried = await client.ReadPageAsync(new DocumentPageRequest(table, null,
                new KeyCondition("pk", new DocString("a"), null), [filter], null, 100), CancellationToken.None);

            Assert.Equal("1", ((DocNumber)Get(Assert.Single(scanned.Items), "sk")).Text);
            Assert.Equal("1", ((DocNumber)Get(Assert.Single(queried.Items), "sk")).Text);
        }
    }

    [SkippableFact]
    public async Task Filter_CanReturnAnEmptyPage_WithACursor()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1), Item("a", 2), Item("a", 3));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var page = await client.ReadPageAsync(
            Scan(table, limit: 1, filters: new AttributeFilter("pk", FilterOp.Eq, new DocString("nothing"))), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.NotNull(page.Next);
        Assert.Equal(1, page.ScannedCount);
    }

    [SkippableFact]
    public async Task ConsumedCapacity_IsReported()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var page = await client.ReadPageAsync(Scan(table), CancellationToken.None);

        Assert.True(page.ConsumedCapacity > 0);
    }

    [SkippableFact]
    public async Task Numbers_RoundTripAsText()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1, ("big", new AttributeValue { N = "12345678901234567890123456789012345678" }),
            ("huge", new AttributeValue { N = "1E+125" })));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var page = await client.ReadPageAsync(Scan(table), CancellationToken.None);

        var item = Assert.Single(page.Items);
        Assert.Equal("12345678901234567890123456789012345678", ((DocNumber)Get(item, "big")).Text);
        // The service may normalise the exponent form (Local writes out 126 digits): the text is whatever it sends, untouched.
        var raw = await _raw!.GetItemAsync(table, new Dictionary<string, AttributeValue> { ["pk"] = S("a"), ["sk"] = new() { N = "1" } });
        Assert.Equal(raw.Item["huge"].N, ((DocNumber)Get(item, "huge")).Text);
    }
}
