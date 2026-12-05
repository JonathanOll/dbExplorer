using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>
/// Builds the read requests. Attribute names are free text and many are reserved words (<c>status</c>, <c>name</c>,
/// <c>year</c>), so every name goes through <c>ExpressionAttributeNames</c> and every value through
/// <c>ExpressionAttributeValues</c>: nothing the user typed is ever part of an expression string.
/// </summary>
internal static class DynamoDbRequests
{
    public static ScanRequest BuildScan(DocumentPageRequest r)
    {
        var p = new Placeholders();
        var filter = FilterExpression(r.Filters, p);
        return new ScanRequest
        {
            TableName = r.Table,
            IndexName = r.Index,
            Limit = r.Limit,
            ExclusiveStartKey = r.Cursor is null ? null : AttributeValueConverter.FromCursor(r.Cursor),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
            FilterExpression = filter,
            ExpressionAttributeNames = p.Names,
            ExpressionAttributeValues = p.Values,
        };
    }

    /// <summary>No <c>Parameters</c> and no <c>ConsistentRead</c>: the statement text is sent as typed.</summary>
    public static ExecuteStatementRequest BuildExecuteStatement(PartiQlRequest r) => new()
    {
        Statement = r.Statement,
        NextToken = string.IsNullOrEmpty(r.NextToken) ? null : r.NextToken,
        Limit = r.Limit,
        ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
    };

    public static QueryRequest BuildQuery(DocumentPageRequest r)
    {
        var key = r.Key ?? throw new ArgumentException("A Query needs a key condition.", nameof(r));
        var p = new Placeholders();
        // Key condition first: its placeholders are the lowest numbers, which keeps the expressions readable in a trace.
        var condition = KeyConditionExpression(key, p);
        var filter = FilterExpression(r.Filters, p);
        return new QueryRequest
        {
            TableName = r.Table,
            IndexName = r.Index,
            Limit = r.Limit,
            ExclusiveStartKey = r.Cursor is null ? null : AttributeValueConverter.FromCursor(r.Cursor),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
            KeyConditionExpression = condition,
            FilterExpression = filter,
            ExpressionAttributeNames = p.Names,
            ExpressionAttributeValues = p.Values,
        };
    }

    private static string KeyConditionExpression(KeyCondition key, Placeholders p)
    {
        var text = $"{p.Name(key.PartitionName)} = {p.Value(key.PartitionValue)}";
        if (key.Sort is not { } sort) return text;

        var name = p.Name(sort.Name);
        var first = p.Value(sort.Value);
        return text + " AND " + sort.Op switch
        {
            SortOp.Eq => $"{name} = {first}",
            SortOp.Lt => $"{name} < {first}",
            SortOp.Le => $"{name} <= {first}",
            SortOp.Gt => $"{name} > {first}",
            SortOp.Ge => $"{name} >= {first}",
            SortOp.BeginsWith => $"begins_with({name}, {first})",
            SortOp.Between => $"{name} BETWEEN {first} AND {p.Value(sort.Value2
                ?? throw new ArgumentException("BETWEEN needs an upper bound."))}",
            _ => throw new ArgumentOutOfRangeException(nameof(key), sort.Op, "Unknown sort operator."),
        };
    }

    /// <summary>Null when there is no filter: an empty expression is a validation error on the service.</summary>
    private static string? FilterExpression(IReadOnlyList<AttributeFilter> filters, Placeholders p)
    {
        if (filters.Count == 0) return null;
        return string.Join(" AND ", filters.Select(f => Condition(f, p)));
    }

    private static string Condition(AttributeFilter f, Placeholders p)
    {
        var name = p.Name(f.Name);
        if (f.Op == FilterOp.Exists) return $"attribute_exists({name})";
        if (f.Op == FilterOp.NotExists) return $"attribute_not_exists({name})";

        var value = p.Value(f.Value ?? throw new ArgumentException($"The filter on \"{f.Name}\" needs a value."));
        return f.Op switch
        {
            FilterOp.Eq => $"{name} = {value}",
            FilterOp.Ne => $"{name} <> {value}",
            FilterOp.Lt => $"{name} < {value}",
            FilterOp.Le => $"{name} <= {value}",
            FilterOp.Gt => $"{name} > {value}",
            FilterOp.Ge => $"{name} >= {value}",
            FilterOp.Contains => $"contains({name}, {value})",
            FilterOp.BeginsWith => $"begins_with({name}, {value})",
            _ => throw new ArgumentOutOfRangeException(nameof(f), f.Op, "Unknown filter operator."),
        };
    }

    /// <summary>Hands out <c>#n{i}</c> (one per distinct name) and <c>:v{i}</c> (one per value) in first-use order.</summary>
    private sealed class Placeholders
    {
        private readonly Dictionary<string, string> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AttributeValue> _values = new(StringComparer.Ordinal);

        /// <summary>Null while empty: the service rejects an empty dictionary.</summary>
        public Dictionary<string, string>? Names =>
            _byName.Count == 0 ? null : _byName.ToDictionary(e => e.Value, e => e.Key, StringComparer.Ordinal);

        public Dictionary<string, AttributeValue>? Values => _values.Count == 0 ? null : _values;

        public string Name(string name)
        {
            if (_byName.TryGetValue(name, out var existing)) return existing;
            var placeholder = "#n" + _byName.Count;
            _byName[name] = placeholder;
            return placeholder;
        }

        public string Value(DocumentValue value)
        {
            var placeholder = ":v" + _values.Count;
            _values[placeholder] = AttributeValueConverter.FromValue(value);
            return placeholder;
        }
    }
}
