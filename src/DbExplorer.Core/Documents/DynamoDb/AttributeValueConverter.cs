using Amazon.DynamoDBv2.Model;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>
/// The only place that crosses between the SDK's <c>AttributeValue</c> and the SDK-free <see cref="DocumentValue"/>.
/// SDK v4 leaves every collection null until it is assigned, so presence is tested with <c>!= null</c>, never with a count.
/// </summary>
internal static class AttributeValueConverter
{
    public static DocumentValue ToValue(AttributeValue v)
    {
        if (v.S is not null) return new DocString(v.S);
        if (v.N is not null) return new DocNumber(v.N);
        if (v.B is not null) return new DocBinary(v.B.ToArray());
        if (v.IsBOOLSet) return new DocBool(v.BOOL == true);
        if (v.NULL == true) return new DocNull();
        if (v.SS is not null) return new DocStringSet([.. v.SS]);
        if (v.NS is not null) return new DocNumberSet([.. v.NS]);
        if (v.BS is not null) return new DocBinarySet([.. v.BS.Select(b => b.ToArray())]);
        if (v.L is not null) return new DocList([.. v.L.Select(ToValue)]);
        // A value with nothing set (an SDK quirk, never sent by the service) reads as an empty map rather than failing.
        return new DocMap(v.M is null ? [] : [.. v.M.Select(e => new KeyValuePair<string, DocumentValue>(e.Key, ToValue(e.Value)))]);
    }

    public static DocumentItem ToItem(Dictionary<string, AttributeValue> item) =>
        new([.. item.Select(e => new KeyValuePair<string, DocumentValue>(e.Key, ToValue(e.Value)))]);

    public static AttributeValue FromValue(DocumentValue v) => v switch
    {
        DocString s => new AttributeValue { S = s.Text },
        DocNumber n => new AttributeValue { N = n.Text },
        DocBinary b => new AttributeValue { B = new MemoryStream(b.Bytes) },
        DocBool b => new AttributeValue { BOOL = b.Value },
        DocNull => new AttributeValue { NULL = true },
        DocStringSet s => new AttributeValue { SS = [.. s.Items] },
        DocNumberSet s => new AttributeValue { NS = [.. s.Items] },
        DocBinarySet s => new AttributeValue { BS = [.. s.Items.Select(b => new MemoryStream(b))] },
        DocList l => new AttributeValue { L = [.. l.Items.Select(FromValue)] },
        DocMap m => new AttributeValue { M = FromEntries(m.Entries) },
        _ => throw new ArgumentOutOfRangeException(nameof(v), v.GetType().Name, "Unknown document value."),
    };

    public static Dictionary<string, AttributeValue> FromCursor(DocumentCursor c) => FromEntries(c.LastKey);

    /// <summary>Null or empty gives null: a page without a last evaluated key is the last one.</summary>
    public static DocumentCursor? ToCursor(Dictionary<string, AttributeValue>? key) =>
        key is null || key.Count == 0
            ? null
            : new DocumentCursor([.. key.Select(e => new KeyValuePair<string, DocumentValue>(e.Key, ToValue(e.Value)))]);

    // Assigned entry by entry, not with Add: a hand-built map with a repeated name must not throw.
    private static Dictionary<string, AttributeValue> FromEntries(IEnumerable<KeyValuePair<string, DocumentValue>> entries)
    {
        var map = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        foreach (var (name, value) in entries) map[name] = FromValue(value);
        return map;
    }
}
