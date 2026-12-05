using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>Maps a <c>DescribeTable</c> answer to the SDK-free <see cref="TableDescription"/>.</summary>
internal static class DynamoDbTableMapper
{
    // The full names: the SDK has a TableDescription of its own.
    public static TableDescription ToDescription(Amazon.DynamoDBv2.Model.TableDescription t, string? ttlAttribute,
        TtlStatus ttl = TtlStatus.Unknown, bool ttlDenied = false)
    {
        var types = (t.AttributeDefinitions ?? [])
            .GroupBy(a => a.AttributeName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().AttributeType?.Value ?? "S", StringComparer.Ordinal);

        var provisioned = t.ProvisionedThroughput;
        // Older tables carry no billing summary: an on-demand table then shows as 0 / 0 provisioned units.
        var onDemand = t.BillingModeSummary?.BillingMode is { } mode
            ? mode == BillingMode.PAY_PER_REQUEST
            : provisioned is { ReadCapacityUnits: 0, WriteCapacityUnits: 0 };

        var streamOn = t.StreamSpecification is { StreamEnabled: true };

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
            t.TableStatus?.Value ?? "",
            ttl,
            ttlDenied,
            // A leftover latest-stream ARN of a stream turned off must not read as active: both are dropped.
            streamOn,
            streamOn ? t.LatestStreamArn : null,
            streamOn ? t.LatestStreamLabel : null);
    }

    /// <summary>The attribute holding the expiry, only while time to live is on or being switched on.</summary>
    public static string? TtlAttribute(TimeToLiveDescription? ttl) =>
        ttl?.TimeToLiveStatus == TimeToLiveStatus.ENABLED || ttl?.TimeToLiveStatus == TimeToLiveStatus.ENABLING
            ? ttl.AttributeName
            : null;

    /// <summary>The status of a <c>DescribeTimeToLive</c> answer; <see cref="TtlStatus.Unknown"/> when it said nothing.</summary>
    public static TtlStatus TtlStatusOf(TimeToLiveDescription? ttl)
    {
        var status = ttl?.TimeToLiveStatus;
        if (status == TimeToLiveStatus.ENABLED) return TtlStatus.Enabled;
        if (status == TimeToLiveStatus.ENABLING) return TtlStatus.Enabling;
        if (status == TimeToLiveStatus.DISABLING) return TtlStatus.Disabling;
        if (status == TimeToLiveStatus.DISABLED) return TtlStatus.Disabled;
        return TtlStatus.Unknown;
    }

    /// <summary>
    /// Reads time to live without failing the describe: any service failure leaves it <see cref="TtlStatus.Unknown"/>, and
    /// <c>denied</c> tells a missing permission from a throttle or a network fault. Cancellation still propagates.
    /// </summary>
    public static async Task<(TtlStatus Status, string? Attribute, bool Denied)> ReadTtlAsync(
        Func<Task<TimeToLiveDescription?>> call)
    {
        try
        {
            var described = await call().ConfigureAwait(false);
            return (TtlStatusOf(described), TtlAttribute(described), false);
        }
        catch (Amazon.Runtime.AmazonServiceException e)
        {
            return (TtlStatus.Unknown, null, IsDenied(e));
        }
        catch (Amazon.Runtime.AmazonClientException)
        {
            return (TtlStatus.Unknown, null, false);
        }
    }

    private static bool IsDenied(Amazon.Runtime.AmazonServiceException e) =>
        e.StatusCode == System.Net.HttpStatusCode.Forbidden
        || e.ErrorCode is "AccessDeniedException" or "AccessDenied" or "UnauthorizedOperation";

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
