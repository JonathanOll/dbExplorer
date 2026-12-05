namespace DbExplorer.Core.Documents;

/// <summary>One PartiQL statement call. <paramref name="NextToken"/> is the opaque token of the previous page, or null for the first.</summary>
public sealed record PartiQlRequest(string Statement, string? NextToken, int Limit);

/// <summary>
/// One page of a statement. A page may be empty or short and still carry a <paramref name="NextToken"/>: the end is an
/// absent token, never a short page.
/// </summary>
public sealed record PartiQlPage(IReadOnlyList<DocumentItem> Items, string? NextToken, double? ConsumedCapacity);
