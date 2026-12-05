using Amazon.DynamoDBv2;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;

namespace DbExplorer.Core.Tests;

public class DynamoDbRequestsTests
{
    private static DocumentPageRequest Query(
        SortCondition? sort = null, IReadOnlyList<AttributeFilter>? filters = null, string? index = null,
        DocumentCursor? cursor = null, int limit = 100) =>
        new("t", index, new KeyCondition("status", new DocString("open"), sort), filters ?? [], cursor, limit);

    private static DocumentPageRequest Scan(IReadOnlyList<AttributeFilter>? filters = null) =>
        new("t", null, null, filters ?? [], null, 100);

    [Fact]
    public void ExecuteStatement_SetsTheFiveFields()
    {
        var built = DynamoDbRequests.BuildExecuteStatement(new PartiQlRequest("SELECT * FROM \"t\"", "tok", 25));

        Assert.Equal("SELECT * FROM \"t\"", built.Statement);
        Assert.Equal("tok", built.NextToken);
        Assert.Equal(25, built.Limit);
        Assert.Equal(ReturnConsumedCapacity.TOTAL, built.ReturnConsumedCapacity);
        Assert.Null(built.ConsistentRead);
        Assert.True(built.Parameters is null or { Count: 0 });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ExecuteStatement_OmitsAnEmptyToken(string? token)
    {
        var built = DynamoDbRequests.BuildExecuteStatement(new PartiQlRequest("SELECT * FROM t", token, 100));

        Assert.Null(built.NextToken);
    }

    [Fact]
    public void Requests_UsePlaceholdersForEveryName()
    {
        var request = Query(
            new SortCondition("user.name", SortOp.Eq, new DocString("bob"), null),
            [
                new AttributeFilter("first name", FilterOp.Eq, new DocString("Bob")),
                new AttributeFilter("year", FilterOp.Ge, new DocNumber("2020")),
                new AttributeFilter("first name", FilterOp.Ne, new DocString("Al")),
            ]);

        var built = DynamoDbRequests.BuildQuery(request);

        foreach (var name in new[] { "status", "user.name", "first name", "year" })
        {
            Assert.DoesNotContain(name, built.KeyConditionExpression);
            Assert.DoesNotContain(name, built.FilterExpression);
        }

        Assert.Equal(4, built.ExpressionAttributeNames.Count);
        Assert.Equal(["status", "user.name", "first name", "year"],
            built.ExpressionAttributeNames.OrderBy(p => p.Key).Select(p => p.Value));
        Assert.Equal("#n0 = :v0 AND #n1 = :v1", built.KeyConditionExpression);
        // The second use of "first name" shares its placeholder.
        Assert.Equal("#n2 = :v2 AND #n3 >= :v3 AND #n2 <> :v4", built.FilterExpression);
        Assert.Equal(5, built.ExpressionAttributeValues.Count);
        Assert.Equal("open", built.ExpressionAttributeValues[":v0"].S);
        Assert.Equal("2020", built.ExpressionAttributeValues[":v3"].N);
    }

    [Theory]
    [InlineData(SortOp.Eq, "#n0 = :v0 AND #n1 = :v1")]
    [InlineData(SortOp.Lt, "#n0 = :v0 AND #n1 < :v1")]
    [InlineData(SortOp.Le, "#n0 = :v0 AND #n1 <= :v1")]
    [InlineData(SortOp.Gt, "#n0 = :v0 AND #n1 > :v1")]
    [InlineData(SortOp.Ge, "#n0 = :v0 AND #n1 >= :v1")]
    [InlineData(SortOp.BeginsWith, "#n0 = :v0 AND begins_with(#n1, :v1)")]
    public void Query_BuildsKeyCondition(SortOp op, string expected)
    {
        var built = DynamoDbRequests.BuildQuery(Query(new SortCondition("sk", op, new DocString("a"), null)));

        Assert.Equal(expected, built.KeyConditionExpression);
        Assert.Equal(2, built.ExpressionAttributeValues.Count);
    }

    [Fact]
    public void Query_Between_UsesTwoValues()
    {
        var built = DynamoDbRequests.BuildQuery(
            Query(new SortCondition("sk", SortOp.Between, new DocNumber("1"), new DocNumber("9"))));

        Assert.Equal("#n0 = :v0 AND #n1 BETWEEN :v1 AND :v2", built.KeyConditionExpression);
        Assert.Equal("1", built.ExpressionAttributeValues[":v1"].N);
        Assert.Equal("9", built.ExpressionAttributeValues[":v2"].N);
    }

    [Fact]
    public void Query_PartitionOnly_HasNoSortClause()
    {
        var built = DynamoDbRequests.BuildQuery(Query());

        Assert.Equal("#n0 = :v0", built.KeyConditionExpression);
        Assert.Equal("t", built.TableName);
    }

    [Fact]
    public void Scan_HasNoKeyCondition_AndSendsNoDictionaries()
    {
        var built = DynamoDbRequests.BuildScan(Scan());

        Assert.Equal("t", built.TableName);
        Assert.Null(built.FilterExpression);
        Assert.Null(built.ExpressionAttributeNames);
        Assert.Null(built.ExpressionAttributeValues);
    }

    [Fact]
    public void Filters_AreJoinedWithAnd()
    {
        var built = DynamoDbRequests.BuildScan(Scan(
        [
            new AttributeFilter("a", FilterOp.Eq, new DocString("1")),
            new AttributeFilter("b", FilterOp.Ne, new DocString("2")),
            new AttributeFilter("c", FilterOp.Lt, new DocNumber("3")),
            new AttributeFilter("d", FilterOp.Le, new DocNumber("4")),
            new AttributeFilter("e", FilterOp.Gt, new DocNumber("5")),
            new AttributeFilter("f", FilterOp.Ge, new DocNumber("6")),
            new AttributeFilter("g", FilterOp.Contains, new DocString("x")),
            new AttributeFilter("h", FilterOp.BeginsWith, new DocString("y")),
            new AttributeFilter("i", FilterOp.Exists, null),
            new AttributeFilter("j", FilterOp.NotExists, null),
        ]));

        Assert.Equal(
            "#n0 = :v0 AND #n1 <> :v1 AND #n2 < :v2 AND #n3 <= :v3 AND #n4 > :v4 AND #n5 >= :v5 AND contains(#n6, :v6)"
            + " AND begins_with(#n7, :v7) AND attribute_exists(#n8) AND attribute_not_exists(#n9)",
            built.FilterExpression);
        Assert.Equal(10, built.ExpressionAttributeNames.Count);
        Assert.Equal(8, built.ExpressionAttributeValues.Count);
    }

    [Fact]
    public void ExistsOnlyFilter_SendsNoValues()
    {
        var built = DynamoDbRequests.BuildScan(Scan([new AttributeFilter("a", FilterOp.Exists, null)]));

        Assert.Equal("attribute_exists(#n0)", built.FilterExpression);
        Assert.Null(built.ExpressionAttributeValues);
    }

    [Fact]
    public void NoFilter_SendsNoFilterExpression()
    {
        var built = DynamoDbRequests.BuildQuery(Query());

        Assert.Null(built.FilterExpression);
    }

    [Fact]
    public void Index_AndCursor_AndLimit_AreSet()
    {
        var cursor = new DocumentCursor([new("pk", new DocString("a"))]);

        var query = DynamoDbRequests.BuildQuery(Query(index: "gsi1", cursor: cursor, limit: 25));
        var scan = DynamoDbRequests.BuildScan(Scan() with { Index = "gsi1", Cursor = cursor, Limit = 7 });

        Assert.Equal("gsi1", query.IndexName);
        Assert.Equal(25, query.Limit);
        Assert.Equal("a", query.ExclusiveStartKey["pk"].S);
        Assert.Equal("gsi1", scan.IndexName);
        Assert.Equal(7, scan.Limit);
        Assert.Equal("a", scan.ExclusiveStartKey["pk"].S);
    }

    [Fact]
    public void NoIndex_NoCursor_LeavesThemUnset()
    {
        var query = DynamoDbRequests.BuildQuery(Query());

        Assert.Null(query.IndexName);
        Assert.Null(query.ExclusiveStartKey);
        Assert.Null(query.ConsistentRead);
    }

    [Fact]
    public void ConsumedCapacity_IsRequested()
    {
        Assert.Equal(ReturnConsumedCapacity.TOTAL, DynamoDbRequests.BuildQuery(Query()).ReturnConsumedCapacity);
        Assert.Equal(ReturnConsumedCapacity.TOTAL, DynamoDbRequests.BuildScan(Scan()).ReturnConsumedCapacity);
    }
}
