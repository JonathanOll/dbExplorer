using DbExplorer.Core.Model;

namespace DbExplorer.Core.Documents;

/// <summary>The document counterpart of <c>IDbDriver</c>: one per document engine, it only makes clients.</summary>
public interface IDocumentDriver
{
    DbKind Kind { get; }

    /// <summary>
    /// Builds a client for <paramref name="config"/>. No network and no credential resolution happen here: both wait for the
    /// client's first call, so building one is cheap and never fails on an unreachable endpoint.
    /// </summary>
    IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret);
}
