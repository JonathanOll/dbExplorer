using DbExplorer.Core.Documents.DynamoDb;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The DynamoDB document driver. No AWS SDK type appears in it, so that loading it (the factory holds one) never loads the
/// SDK: only <see cref="CreateClient"/>, on a connect or a test, reaches the SDK code.
/// </summary>
public sealed class DynamoDbDriver : IDocumentDriver
{
    public DbKind Kind => DbKind.DynamoDb;

    public IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret) => new DynamoDbClient(config, plainSecret);
}
