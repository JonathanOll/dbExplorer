using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>Maps a <c>DescribeTable</c> answer to the SDK-free <see cref="TableDescription"/>.</summary>
internal static class DynamoDbTableMapper
{
    // The full names: the SDK has a TableDescription of its own.
    public static TableDescription ToDescription(Amazon.DynamoDBv2.Model.TableDescription t, string? ttlAttribute)
    {
        var types = (t.AttributeDefinitions ?? [])
            .GroupBy(a => a.AttributeName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().AttributeType?.Value ?? "S", StringComparer.Ordinal);

        var provisioned = t.ProvisionedThroughput;
        // Older tables carry no billing summary: an on-demand table then shows as 0 / 0 provisioned units.
        var onDemand = t.BillingModeSummary?.BillingMode is { } mode
            ? mode == BillingMode.PAY_PER_REQUEST
            : provisioned is { ReadCapacityUnits: 0, WriteCapacityUnits: 0 };

        List<IndexDescription> indexes = [];
        foreach (var g in t.GlobalSecondaryIndexes ?? [])
            indexes.Add(new IndexDescription(g.IndexName, IndexKind.Global, Keys(g.KeySchema, types), Projection(g.Projection),
                g.ItemCount, g.IndexSizeBytes));
        foreach (var l in t.LocalSecondaryIndexes ?? [])
            indexes.Add(new IndexDescription(l.IndexName, IndexKind.Local, Keys(l.KeySchema, types), Projection(l.Projection),
                l.ItemCount, l.IndexSizeBytes));

        return new TableDescription(
            t.TableName,
            Keys(t.KeySchema, types),
            indexes,
            onDemand ? "PAY_PER_REQUEST" : "PROVISIONED",
            onDemand ? null : provisioned?.ReadCapacityUnits,
            onDemand ? null : provisioned?.WriteCapacityUnits,
            t.ItemCount,
            t.TableSizeBytes,
            ttlAttribute,
            t.StreamSpecification is { StreamEnabled: true } stream ? stream.StreamViewType?.Value : null,
            t.TableStatus?.Value ?? "");
    }

    /// <summary>The attribute holding the expiry, only while time to live is on or being switched on.</summary>
    public static string? TtlAttribute(TimeToLiveDescription? ttl) =>
        ttl?.TimeToLiveStatus == TimeToLiveStatus.ENABLED || ttl?.TimeToLiveStatus == TimeToLiveStatus.ENABLING
            ? ttl.AttributeName
            : null;

    private static List<KeyAttribute> Keys(List<KeySchemaElement>? schema, Dictionary<string, string> types) =>
        [.. (schema ?? []).Select(k => new KeyAttribute(
            k.AttributeName,
            types.GetValueOrDefault(k.AttributeName, "S"),
            k.KeyType == KeyType.HASH ? KeyRole.Partition : KeyRole.Sort))];

    private static string Projection(Projection? p)
    {
        var type = p?.ProjectionType?.Value ?? "ALL";
        return type == "INCLUDE" && p!.NonKeyAttributes is { } extra ? $"INCLUDE: {string.Join(", ", extra)}" : type;
    }
}
