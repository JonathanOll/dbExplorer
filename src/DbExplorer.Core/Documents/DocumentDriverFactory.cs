using DbExplorer.Core.Model;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The document driver of each document kind. It must instantiate nothing that loads an engine SDK: a driver only builds its
/// client, on first use.
/// </summary>
public static class DocumentDriverFactory
{
    // Holds no SDK type: building it loads nothing of the AWS SDK.
    private static readonly DynamoDbDriver DynamoDb = new();

    public static IDocumentDriver For(DbKind kind) => kind switch
    {
        DbKind.DynamoDb => DynamoDb,
        _ => throw new NotSupportedException($"No document driver available for {kind}."),
    };
}
