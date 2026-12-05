using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

public class DocumentWriterTests
{
    private readonly FakeDocumentClient _client = new();

    private static ConnectionConfig Config(bool readOnly) =>
        new(Guid.NewGuid(), "dynamo", DbKind.DynamoDb, null, null, null, "eu-west-3", null, "s", false, false, readOnly)
        {
            Aws = new AwsConfig("eu-west-3"),
        };

    private DocumentSession Session(bool readOnly) =>
        new(Config(readOnly), new FakeDocumentDriver(), _client, ["orders"]);

    private static readonly DocumentKey Key = new([new("id", new DocString("a"))]);
    private static readonly DocumentItem Item = new([new("id", new DocString("a"))]);

    private static IEnumerable<Func<DocumentWriter, Task>> Paths() =>
    [
        w => w.PutAsync(new PutItemRequest("orders", Item, "id"), default),
        w => w.UpdateAsync(new UpdateItemRequest("orders", Key, [], []), default),
        w => w.DeleteAsync(new DeleteItemRequest("orders", Key), default),
    ];

    [Fact]
    public async Task ReadOnlySession_NeverReachesTheClient_OnAnyPath()
    {
        using var session = Session(readOnly: true);
        var writer = new DocumentWriter(session);

        foreach (var path in Paths())
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => path(writer));
            Assert.Equal("This connection is read-only.", e.Message);
        }

        Assert.Empty(_client.WriteRequests);
    }

    [Fact]
    public async Task WritableSession_ReachesTheClient_OnAnyPath()
    {
        using var session = Session(readOnly: false);
        var writer = new DocumentWriter(session);

        foreach (var path in Paths())
            await Assert.ThrowsAsync<NotSupportedException>(() => path(writer));   // the fake records then throws

        Assert.Equal(3, _client.WriteRequests.Count);
    }

    [Fact]
    public async Task FlagFlippedMidLife_IsHonoured()
    {
        using var session = Session(readOnly: false);
        var writer = new DocumentWriter(session);
        session.UpdateConfig(session.Config with { ReadOnly = true });

        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.DeleteAsync(new DeleteItemRequest("orders", Key), default));

        Assert.Empty(_client.WriteRequests);
    }

    [Fact]
    public async Task ClosedSession_ThrowsObjectDisposed_Unchanged()
    {
        var session = Session(readOnly: false);
        var writer = new DocumentWriter(session);
        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => writer.PutAsync(new PutItemRequest("orders", Item, null), default));
    }

    [Fact]
    public void NoDirectWrites_OnlyDocumentWriterCallsTheWriteMethods()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "src"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith("DocumentWriter.cs") && !f.EndsWith("IDocumentClient.cs") && !f.Contains("DynamoDbClient"))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains(".PutItemAsync(") || text.Contains(".UpdateItemAsync(") || text.Contains(".DeleteItemAsync(");
            })
            .ToList();

        Assert.Empty(offenders);
    }
}
