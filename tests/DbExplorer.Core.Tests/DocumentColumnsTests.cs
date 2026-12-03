using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentColumnsTests
{
    private static readonly KeyAttribute[] Keys =
    [
        new("pk", "S", KeyRole.Partition),
        new("sk", "N", KeyRole.Sort),
    ];

    private static DocumentItem Item(params string[] names) =>
        new(names.Select(n => new KeyValuePair<string, DocumentValue>(n, new DocString("x"))).ToList());

    [Fact]
    public void KeysFirst_ThenFirstSeen()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);

        columns.Add([Item("zeta", "sk", "pk", "alpha"), Item("beta", "alpha")]);

        Assert.Equal(["pk", "sk", "zeta", "alpha", "beta"], columns.Names);
    }

    [Fact]
    public void KeysFirst_PartitionBeforeSort_WhateverTheSchemaOrder()
    {
        var columns = new DocumentColumns();

        columns.Reset([Keys[1], Keys[0]]);

        Assert.Equal(["pk", "sk"], columns.Names);
    }

    [Fact]
    public void GrowsAcrossPages()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);
        columns.Add([Item("pk", "a")]);

        columns.Add([Item("pk", "b"), Item("c")]);

        Assert.Equal(["pk", "sk", "a", "b", "c"], columns.Names);
    }

    [Fact]
    public void Names_NeverDisappear_WhenALaterPageLacksThem()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);
        columns.Add([Item("pk", "a")]);

        columns.Add([Item("pk")]);

        Assert.Equal(["pk", "sk", "a"], columns.Names);
    }

    [Fact]
    public void ResetClears()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);
        columns.Add([Item("a")]);

        columns.Reset([new KeyAttribute("id", "S", KeyRole.Partition)]);

        Assert.Equal(["id"], columns.Names);
    }

    [Fact]
    public void ItemsWithoutKeyAttributes_StillListTheKeyColumns()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);

        columns.Add([Item("a")]);

        Assert.Equal(["pk", "sk", "a"], columns.Names);
    }

    [Fact]
    public void NamesAreCaseSensitive()
    {
        var columns = new DocumentColumns();
        columns.Reset(Keys);

        columns.Add([Item("a", "A", "PK")]);

        Assert.Equal(["pk", "sk", "a", "A", "PK"], columns.Names);
    }
}
