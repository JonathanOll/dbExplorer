using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Tests;

public class DocumentAttributeSampleTests
{
    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attrs) =>
        new(attrs.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private static DocString S(string t) => new(t);
    private static DocNumber N(string t) => new(t);

    [Fact]
    public void Limit_IsOnePage() => Assert.InRange(DocumentAttributeSample.Limit, 1, 100);

    [Fact]
    public void Build_KeysFirst_ThenMostPresent_ThenFirstSeen()
    {
        var items = new[]
        {
            Item(("a", S("x")), ("pk", S("1")), ("b", S("y"))),
            Item(("pk", S("2")), ("b", S("y")), ("c", S("z"))),
            Item(("pk", S("3")), ("b", S("y"))),
        };
        var sample = DocumentAttributeSample.Build("t", items, more: true, keys: ["pk"]);

        Assert.Equal(3, sample.ItemCount);
        Assert.True(sample.More);
        Assert.Equal(["pk", "b", "a", "c"], sample.Attributes.Select(a => a.Name));   // a and c tie on 1: first seen wins
        Assert.True(sample.Attributes[0].IsKey);
        Assert.False(sample.Attributes[1].IsKey);
    }

    [Fact]
    public void Build_TypesInFirstSeenOrder_AndPercentRoundsDown()
    {
        var items = new[] { Item(("v", S("a"))), Item(("v", N("1"))), Item(("v", S("b"))), Item(("w", S("q"))) };
        var sample = DocumentAttributeSample.Build("t", items, more: false);

        var v = sample.Attributes.Single(a => a.Name == "v");
        Assert.Equal(["S", "N"], v.Types);
        Assert.Equal(3, v.Present);
        Assert.Equal(75, v.Percent);
        Assert.Equal(25, sample.Attributes.Single(a => a.Name == "w").Percent);
    }

    [Fact]
    public void Percent_IsNever100_UnlessEveryItemHasIt()
    {
        var items = Enumerable.Range(0, 3).Select(i => i < 2 ? Item(("a", S("x"))) : Item()).ToList();
        Assert.Equal(66, DocumentAttributeSample.Build("t", items, false).Attributes[0].Percent);
        var all = new[] { Item(("a", S("x"))), Item(("a", S("y"))) };
        Assert.Equal(100, DocumentAttributeSample.Build("t", all, false).Attributes[0].Percent);
    }

    [Fact]
    public void Build_EmptyTable_HasNoAttributes()
    {
        var sample = DocumentAttributeSample.Build("t", [], more: false);
        Assert.Equal(0, sample.ItemCount);
        Assert.Empty(sample.Attributes);
    }

    [Fact]
    public void Build_CapsAttributeNames()
    {
        var item = Item(Enumerable.Range(0, DocumentAttributeSample.MaxAttributes + 20).Select(i => ($"a{i}", (DocumentValue)S("x"))).ToArray());
        var sample = DocumentAttributeSample.Build("t", [item], false);
        Assert.Equal(DocumentAttributeSample.MaxAttributes, sample.Attributes.Count);
        Assert.True(sample.Truncated);
    }

    [Fact]
    public void Build_NamesAreCaseSensitive()
    {
        var sample = DocumentAttributeSample.Build("t", [Item(("a", S("x")), ("A", S("y")))], false);
        Assert.Equal(2, sample.Attributes.Count);
    }

    [Fact]
    public async Task Session_CachesTheSample_ForcedDescribeAndTableRefreshClearIt()
    {
        var client = new FakeDocumentClient();
        client.Descriptions["orders"] = new TableDescription("orders", [], [], "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");
        using var session = new DocumentSession(
            new(Guid.NewGuid(), "d", DbKind.DynamoDb, null, null, null, "eu-west-3", null, "s", false, false, false),
            new FakeDocumentDriver(), client, ["orders"]);
        var sample = DocumentAttributeSample.Build("orders", [], false);

        Assert.False(session.TryGetSample("orders", out _));
        session.SetSample("orders", sample);
        Assert.True(session.TryGetSample("orders", out var got));
        Assert.Same(sample, got);

        await session.DescribeAsync("orders", CancellationToken.None);
        Assert.True(session.TryGetSample("orders", out _));
        await session.DescribeAsync("orders", CancellationToken.None, forceRefresh: true);
        Assert.False(session.TryGetSample("orders", out _));

        session.SetSample("orders", sample);
        session.ReplaceTables(["orders"]);
        Assert.False(session.TryGetSample("orders", out _));
    }
}
