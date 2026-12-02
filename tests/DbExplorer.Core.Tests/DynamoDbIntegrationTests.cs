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
        foreach (var table in Tables)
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
}
