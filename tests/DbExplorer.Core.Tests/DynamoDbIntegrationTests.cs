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
            await _raw!.PutItemAsync(new Amazon.DynamoDBv2.Model.PutItemRequest { TableName = table, Item = item });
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

    private static PartiQlRequest Sql(string text, string? token = null, int limit = 100) => new(text, token, limit);

    [SkippableFact]
    public async Task PartiQl_SelectByKey_AndScan()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1), Item("a", 2), Item("b", 1));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var byKey = await client.ExecutePartiQlAsync(Sql($"SELECT * FROM \"{table}\" WHERE pk = 'a' AND sk = 1"), CancellationToken.None);
        var all = await client.ExecutePartiQlAsync(Sql($"SELECT * FROM \"{table}\""), CancellationToken.None);

        Assert.Single(byKey.Items);
        Assert.Equal(3, all.Items.Count);
        Assert.Null(all.NextToken);
    }

    [SkippableFact]
    public async Task PartiQl_Limit_PagesWithAToken_UntilNoToken()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1), Item("a", 2), Item("a", 3));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        // Not asserted: that a page holds exactly Limit items (it may be short or empty with a token).
        var seen = 0;
        string? token = null;
        var calls = 0;
        do
        {
            var page = await client.ExecutePartiQlAsync(Sql($"SELECT * FROM \"{table}\"", token, limit: 1), CancellationToken.None);
            Assert.True(page.Items.Count <= 1);
            seen += page.Items.Count;
            token = page.NextToken;
        } while (token is not null && ++calls < 20);

        Assert.Null(token);
        Assert.Equal(3, seen);
    }

    [SkippableFact]
    public async Task PartiQl_SyntaxError_StartsWithPartiQl()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.ExecutePartiQlAsync(Sql("SELEKT * FORM t"), CancellationToken.None));

        Assert.Equal(ConnectionStage.AwsRequest, ex.Stage);
        Assert.StartsWith("PartiQL: ", ex.Message);
    }

    [SkippableFact]
    public async Task PartiQl_OrderByWithoutWhere_IsRefusedByTheServer()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.ExecutePartiQlAsync(Sql($"SELECT * FROM \"{table}\" ORDER BY sk"), CancellationToken.None));

        Assert.StartsWith("PartiQL: ", ex.Message);
    }

    [SkippableFact]
    public async Task PartiQl_ReservedWordAsAttribute_WorksOnlyQuoted()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1, ("status", S("open"))));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var quoted = await client.ExecutePartiQlAsync(
            Sql($"SELECT * FROM \"{table}\" WHERE pk = 'a' AND \"status\" = 'open'"), CancellationToken.None);
        Assert.Single(quoted.Items);

        await Assert.ThrowsAsync<ConnectionStageException>(() => client.ExecutePartiQlAsync(
            Sql($"SELECT * FROM \"{table}\" WHERE pk = 'a' AND status = 'open'"), CancellationToken.None));
    }

    [SkippableFact]
    public async Task PartiQl_MissingTable_NamesTheTable()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.ExecutePartiQlAsync(Sql("SELECT * FROM \"dbx_missing_table\""), CancellationToken.None));

        Assert.Contains("dbx_missing_table", ex.Message);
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

    private static DocumentItem Doc(string pk, int sk, params (string Name, DocumentValue Value)[] more) =>
        new([new("pk", new DocString(pk)), new("sk", new DocNumber(sk.ToString())),
            .. more.Select(m => new KeyValuePair<string, DocumentValue>(m.Name, m.Value))]);

    private static DocumentKey KeyOf(string pk, int sk) =>
        new([new("pk", new DocString(pk)), new("sk", new DocNumber(sk.ToString()))]);

    private static Documents.UpdateItemRequest Update(
        string table, string pk, int sk, AttributeChange[] changes, params AttributeCheck[] expected) =>
        new(table, KeyOf(pk, sk), changes, expected);

    [SkippableFact]
    public async Task Put_Create_ThenCreateAgain_IsConditionFailed()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var first = await client.PutItemAsync(new Documents.PutItemRequest(table, Doc("a", 1), "pk"), CancellationToken.None);
        var second = await client.PutItemAsync(new Documents.PutItemRequest(table, Doc("a", 1), "pk"), CancellationToken.None);

        Assert.Equal(WriteOutcome.Done, first.Outcome);
        Assert.Equal(WriteOutcome.ConditionFailed, second.Outcome);
    }

    [SkippableFact]
    public async Task Update_ChangesOneAttribute_AndReturnsTheNewItem()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1, ("x", S("old")), ("y", S("keep"))));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var result = await client.UpdateItemAsync(
            Update(table, "a", 1, [new AttributeChange("x", new DocString("new"))], new AttributeCheck("x", new DocString("old"))),
            CancellationToken.None);

        Assert.Equal(WriteOutcome.Done, result.Outcome);
        Assert.Equal(new DocString("new"), Get(result.Item!, "x"));
        Assert.Equal(new DocString("keep"), Get(result.Item!, "y"));
    }

    [SkippableFact]
    public async Task Update_WithAStaleExpectedValue_IsConditionFailed_AndLeavesTheItem()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1, ("x", S("current"))));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var result = await client.UpdateItemAsync(
            Update(table, "a", 1, [new AttributeChange("x", new DocString("new"))], new AttributeCheck("x", new DocString("stale"))),
            CancellationToken.None);

        Assert.Equal(WriteOutcome.ConditionFailed, result.Outcome);
        // The returned stored item depends on the server; only the stored data is asserted.
        var raw = await _raw!.GetItemAsync(table, new Dictionary<string, AttributeValue> { ["pk"] = S("a"), ["sk"] = new() { N = "1" } });
        Assert.Equal("current", raw.Item["x"].S);
    }

    [SkippableFact]
    public async Task Update_AfterDelete_IsConditionFailed()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var result = await client.UpdateItemAsync(
            Update(table, "gone", 1, [new AttributeChange("x", new DocString("1"))]), CancellationToken.None);

        Assert.Equal(WriteOutcome.ConditionFailed, result.Outcome);
        Assert.Null(result.Item);
    }

    [SkippableFact]
    public async Task Delete_ThenDeleteAgain_IsConditionFailed()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        await PutAsync(table, Item("a", 1));
        using var client = new DynamoDbClient(Config(Endpoint!), null);

        var first = await client.DeleteItemAsync(new Documents.DeleteItemRequest(table, KeyOf("a", 1)), CancellationToken.None);
        var second = await client.DeleteItemAsync(new Documents.DeleteItemRequest(table, KeyOf("a", 1)), CancellationToken.None);

        Assert.Equal(WriteOutcome.Done, first.Outcome);
        Assert.Equal(WriteOutcome.ConditionFailed, second.Outcome);
    }

    [SkippableFact]
    public async Task Put_KeepsBigNumbersBinariesAndSets_AndReservedWordNames()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);
        var big = "1234567890123456789012345678901234567.8";
        var item = Doc("a", 1, ("big", new DocNumber(big)), ("bin", new DocBinary([1, 2, 3])),
            ("tags", new DocStringSet(["x", "y"])), ("status", new DocString("open")), ("first name", new DocString("Bob")));

        await client.PutItemAsync(new Documents.PutItemRequest(table, item, "pk"), CancellationToken.None);
        var page = await client.ReadPageAsync(Scan(table), CancellationToken.None);

        var read = Assert.Single(page.Items);
        Assert.Equal(big, ((DocNumber)Get(read, "big")).Text);
        Assert.Equal(new byte[] { 1, 2, 3 }, ((DocBinary)Get(read, "bin")).Bytes);
        Assert.Equal(2, ((DocStringSet)Get(read, "tags")).Items.Count);
        Assert.Equal(new DocString("open"), Get(read, "status"));
        Assert.Equal(new DocString("Bob"), Get(read, "first name"));
    }

    [SkippableFact]
    public async Task Put_AnItemOver400Kb_IsAValidationFailure()
    {
        Skip.If(string.IsNullOrEmpty(Endpoint), "DBX_DYNAMODB is not set");
        var table = await CreateRichTableAsync();
        using var client = new DynamoDbClient(Config(Endpoint!), null);
        var item = Doc("a", 1, ("blob", new DocString(new string('x', 410_000))));

        var ex = await Assert.ThrowsAsync<ConnectionStageException>(
            () => client.PutItemAsync(new Documents.PutItemRequest(table, item, null), CancellationToken.None));

        Assert.Equal(ConnectionStage.AwsRequest, ex.Stage);
    }
}
