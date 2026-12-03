using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;

namespace DbExplorer.Core.Tests;

public class DynamoDbTableMapperTests
{
    private static Amazon.DynamoDBv2.Model.TableDescription Sdk() => new()
    {
        TableName = "orders",
        TableStatus = TableStatus.ACTIVE,
        KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
        AttributeDefinitions =
        [
            new AttributeDefinition("pk", ScalarAttributeType.S),
            new AttributeDefinition("sk", ScalarAttributeType.N),
            new AttributeDefinition("gk", ScalarAttributeType.B),
            new AttributeDefinition("lk", ScalarAttributeType.S),
        ],
        GlobalSecondaryIndexes =
        [
            new GlobalSecondaryIndexDescription
            {
                IndexName = "gsi1",
                KeySchema = [new KeySchemaElement("gk", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["a", "b"] },
                ItemCount = 7,
                IndexSizeBytes = 700,
            },
        ],
        LocalSecondaryIndexes =
        [
            new LocalSecondaryIndexDescription
            {
                IndexName = "lsi1",
                KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("lk", KeyType.RANGE)],
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
            },
        ],
        ProvisionedThroughput = new ProvisionedThroughputDescription { ReadCapacityUnits = 5, WriteCapacityUnits = 2 },
        ItemCount = 42,
        TableSizeBytes = 4096,
        StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
    };

    [Fact]
    public void ToDescription_MapsKeysIndexesAndSettings()
    {
        var d = DynamoDbTableMapper.ToDescription(Sdk(), "expires");

        Assert.Equal("orders", d.Name);
        Assert.Equal("ACTIVE", d.Status);
        Assert.Equal([new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)], d.Keys);
        Assert.Equal("PROVISIONED", d.BillingMode);
        Assert.Equal(5, d.ReadCapacityUnits);
        Assert.Equal(2, d.WriteCapacityUnits);
        Assert.Equal(42, d.ItemCount);
        Assert.Equal(4096, d.SizeBytes);
        Assert.Equal("expires", d.TtlAttribute);
        Assert.Equal("NEW_AND_OLD_IMAGES", d.StreamView);

        var gsi = Assert.Single(d.Indexes, i => i.Kind == IndexKind.Global);
        Assert.Equal("gsi1", gsi.Name);
        Assert.Equal([new KeyAttribute("gk", "B", KeyRole.Partition)], gsi.Keys);
        Assert.Equal("INCLUDE: a, b", gsi.Projection);
        Assert.Equal(7, gsi.ItemCount);
        Assert.Equal(700, gsi.SizeBytes);
        var lsi = Assert.Single(d.Indexes, i => i.Kind == IndexKind.Local);
        Assert.Equal("ALL", lsi.Projection);
        Assert.Equal([new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("lk", "S", KeyRole.Sort)], lsi.Keys);
    }

    [Fact]
    public void ToDescription_OnDemand_HasNoCapacity_AndNoStream()
    {
        var sdk = Sdk();
        sdk.BillingModeSummary = new BillingModeSummary { BillingMode = BillingMode.PAY_PER_REQUEST };
        sdk.ProvisionedThroughput = new ProvisionedThroughputDescription { ReadCapacityUnits = 0, WriteCapacityUnits = 0 };
        sdk.StreamSpecification = null;

        var d = DynamoDbTableMapper.ToDescription(sdk, null);

        Assert.Equal("PAY_PER_REQUEST", d.BillingMode);
        Assert.Null(d.ReadCapacityUnits);
        Assert.Null(d.WriteCapacityUnits);
        Assert.Null(d.StreamView);
        Assert.Null(d.TtlAttribute);
    }

    [Fact]
    public void ToDescription_NullCollections_GiveEmptyLists()
    {
        var d = DynamoDbTableMapper.ToDescription(new Amazon.DynamoDBv2.Model.TableDescription { TableName = "t" }, null);

        Assert.Empty(d.Keys);
        Assert.Empty(d.Indexes);
        Assert.Equal("PROVISIONED", d.BillingMode);
    }

    [Theory]
    [InlineData("ENABLED", "ttl", "ttl")]
    [InlineData("ENABLING", "ttl", "ttl")]
    [InlineData("DISABLED", "ttl", null)]
    [InlineData("DISABLING", "ttl", null)]
    public void TtlAttribute_OnlyWhenOn(string status, string attribute, string? expected)
    {
        var ttl = new TimeToLiveDescription { TimeToLiveStatus = TimeToLiveStatus.FindValue(status), AttributeName = attribute };

        Assert.Equal(expected, DynamoDbTableMapper.TtlAttribute(ttl));
    }

    [Fact]
    public void TtlAttribute_Null_IsNull() => Assert.Null(DynamoDbTableMapper.TtlAttribute(null));
}
