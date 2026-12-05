using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Sdk = Amazon.DynamoDBv2.Model;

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

    public static Sdk.PutItemRequest BuildPut(PutItemRequest r)
    {
        var p = new Placeholders();
        var condition = r.MustNotExistKey is { } key ? $"attribute_not_exists({p.Name(key)})" : null;
        return new Sdk.PutItemRequest
        {
            TableName = r.Table,
            Item = AttributeValueConverter.FromValue(new DocMap(r.Item.Attributes)).M,
            ConditionExpression = condition,
            ExpressionAttributeNames = p.Names,
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        };
    }

    /// <summary>
    /// One <c>SET</c> / <c>REMOVE</c> expression guarded by <c>attribute_exists(partition key)</c> and the expected
    /// values. A value placeholder exists only when used: the service rejects unused names and values.
    /// </summary>
    public static Sdk.UpdateItemRequest BuildUpdate(UpdateItemRequest r)
    {
        if (r.Changes.Count == 0) throw new ArgumentException("An update needs at least one change.", nameof(r));
        var keyNames = r.Key.Attributes.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var change in r.Changes)
            if (keyNames.Contains(change.Name))
                throw new ArgumentException($"The key attribute \"{change.Name}\" cannot be changed.", nameof(r));

        var p = new Placeholders();
        var partition = p.Name(r.Key.Attributes[0].Key);
        var sets = new List<string>();
        var removes = new List<string>();
        foreach (var change in r.Changes)
        {
            var name = p.Name(change.Name);
            if (change.NewValue is null) removes.Add(name);
            else sets.Add($"{name} = {p.Value(change.NewValue)}");
        }

        var clauses = new List<string>();
        if (sets.Count > 0) clauses.Add("SET " + string.Join(", ", sets));
        if (removes.Count > 0) clauses.Add("REMOVE " + string.Join(", ", removes));

        var conditions = new List<string> { $"attribute_exists({partition})" };
        foreach (var check in r.Expected)
        {
            var name = p.Name(check.Name);
            conditions.Add(check.Expected is null ? $"attribute_not_exists({name})" : $"{name} = {p.Value(check.Expected)}");
        }

        return new Sdk.UpdateItemRequest
        {
            TableName = r.Table,
            Key = KeyOf(r.Key),
            UpdateExpression = string.Join(" ", clauses),
            ConditionExpression = string.Join(" AND ", conditions),
            ExpressionAttributeNames = p.Names,
            ExpressionAttributeValues = p.Values,
            ReturnValues = ReturnValue.ALL_NEW,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        };
    }

    public static Sdk.DeleteItemRequest BuildDelete(DeleteItemRequest r)
    {
        var p = new Placeholders();
        return new Sdk.DeleteItemRequest
        {
            TableName = r.Table,
            Key = KeyOf(r.Key),
            ConditionExpression = $"attribute_exists({p.Name(r.Key.Attributes[0].Key)})",
            ExpressionAttributeNames = p.Names,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        };
    }

    private static Dictionary<string, AttributeValue> KeyOf(DocumentKey key) =>
        AttributeValueConverter.FromValue(new DocMap(key.Attributes)).M;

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
