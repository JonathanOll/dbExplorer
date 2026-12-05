namespace DbExplorer.Core.Documents;

public enum KeyRole { Partition, Sort }

/// <summary>A key attribute; <paramref name="Type"/> is <c>S</c>, <c>N</c> or <c>B</c>.</summary>
public sealed record KeyAttribute(string Name, string Type, KeyRole Role);

public enum IndexKind { Global, Local }

/// <summary><paramref name="Projection"/> is <c>ALL</c>, <c>KEYS_ONLY</c> or <c>INCLUDE: a, b</c>.</summary>
public sealed record IndexDescription(
    string Name, IndexKind Kind, IReadOnlyList<KeyAttribute> Keys, string Projection, long? ItemCount, long? SizeBytes);

/// <summary>
/// What a describe call knows about a table. <paramref name="BillingMode"/> is <c>PAY_PER_REQUEST</c> or
/// <c>PROVISIONED</c>. Counts and sizes are the engine's estimate, never a count by scanning.
/// </summary>
public sealed record TableDescription(
    string Name,
    IReadOnlyList<KeyAttribute> Keys,
    IReadOnlyList<IndexDescription> Indexes,
    string BillingMode,
    long? ReadCapacityUnits,
    long? WriteCapacityUnits,
    long? ItemCount,
    long? SizeBytes,
    string? TtlAttribute,
    string? StreamView,
    string Status,
    TtlStatus Ttl = TtlStatus.Unknown,
    bool TtlDenied = false,
    bool StreamEnabled = false,
    string? StreamArn = null,
    string? StreamLabel = null);

/// <summary>Where the next page starts: the engine's last evaluated key. Never saved.</summary>
public sealed record DocumentCursor(IReadOnlyList<KeyValuePair<string, DocumentValue>> LastKey);

/// <summary>How a document tab reads a table: every item (Scan) or by key (Query).</summary>
public enum DocumentMode { Scan, Query }

public enum SortOp { Eq, Lt, Le, Gt, Ge, Between, BeginsWith }

/// <summary><paramref name="Value2"/> is the upper bound of <see cref="SortOp.Between"/>, null for every other operator.</summary>
public sealed record SortCondition(string Name, SortOp Op, DocumentValue Value, DocumentValue? Value2);

public sealed record KeyCondition(string PartitionName, DocumentValue PartitionValue, SortCondition? Sort);

public enum FilterOp { Eq, Ne, Lt, Le, Gt, Ge, Contains, BeginsWith, Exists, NotExists }

/// <summary>A filter applied after the read: it narrows the page, not the bill. <paramref name="Value"/> is null for Exists / NotExists.</summary>
public sealed record AttributeFilter(string Name, FilterOp Op, DocumentValue? Value);

/// <summary>One page request; a null <paramref name="Key"/> means Scan.</summary>
public sealed record DocumentPageRequest(
    string Table,
    string? Index,
    KeyCondition? Key,
    IReadOnlyList<AttributeFilter> Filters,
    DocumentCursor? Cursor,
    int Limit);

/// <summary>
/// A page can hold fewer items than asked, even none, and still have a <paramref name="Next"/>: the filter runs after the read.
/// </summary>
public sealed record DocumentPage(
    IReadOnlyList<DocumentItem> Items, DocumentCursor? Next, int ScannedCount, double? ConsumedCapacity);
