using DbExplorer.Core.Model;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The document driver of each document kind. It must instantiate nothing that loads an engine SDK: a driver only builds its
/// client, on first use.
/// </summary>
public static class DocumentDriverFactory
{
    public static IDocumentDriver For(DbKind kind) => kind switch
    {
        _ => throw new NotSupportedException($"No document driver available for {kind}."),
    };
}
