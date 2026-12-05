using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentValueComparerTests
{
    private static KeyValuePair<string, DocumentValue> E(string k, DocumentValue v) => new(k, v);
    private static DocMap Map(params KeyValuePair<string, DocumentValue>[] e) => new(e);

    [Fact]
    public void Scalars_EqualAndUnequal()
    {
        Assert.True(DocumentValueComparer.Equal(new DocString("a"), new DocString("a")));
        Assert.False(DocumentValueComparer.Equal(new DocString("a"), new DocString("b")));
        Assert.True(DocumentValueComparer.Equal(new DocBool(true), new DocBool(true)));
        Assert.False(DocumentValueComparer.Equal(new DocBool(true), new DocBool(false)));
        Assert.True(DocumentValueComparer.Equal(new DocNull(), new DocNull()));
        Assert.False(DocumentValueComparer.Equal(new DocString("1"), new DocNumber("1")));
    }

    [Fact]
    public void Numbers_CompareByTrimmedText()
    {
        Assert.True(DocumentValueComparer.Equal(new DocNumber("12"), new DocNumber(" 12 ")));
        Assert.False(DocumentValueComparer.Equal(new DocNumber("1"), new DocNumber("1.0")));
    }

    [Fact]
    public void Null_VersusDocNull_AndNullNull()
    {
        Assert.True(DocumentValueComparer.Equal(null, null));
        Assert.False(DocumentValueComparer.Equal(null, new DocNull()));
        Assert.False(DocumentValueComparer.Equal(new DocNull(), null));
    }

    [Fact]
    public void Binary_ByContent()
    {
        Assert.True(DocumentValueComparer.Equal(new DocBinary([1, 2]), new DocBinary([1, 2])));
        Assert.False(DocumentValueComparer.Equal(new DocBinary([1, 2]), new DocBinary([1, 3])));
        Assert.False(DocumentValueComparer.Equal(new DocBinary([1]), new DocBinary([1, 2])));
    }

    [Fact]
    public void Lists_AreOrdered()
    {
        DocumentValue[] ab = [new DocString("a"), new DocString("b")];
        DocumentValue[] ba = [new DocString("b"), new DocString("a")];
        Assert.True(DocumentValueComparer.Equal(new DocList(ab), new DocList([new DocString("a"), new DocString("b")])));
        Assert.False(DocumentValueComparer.Equal(new DocList(ab), new DocList(ba)));
        Assert.False(DocumentValueComparer.Equal(new DocList(ab), new DocList([ab[0]])));
    }

    [Fact]
    public void Maps_IgnoreEntryOrder_ButNotContentOrSize()
    {
        var m1 = Map(E("a", new DocNumber("1")), E("b", new DocString("x")));
        var m2 = Map(E("b", new DocString("x")), E("a", new DocNumber("1")));
        Assert.True(DocumentValueComparer.Equal(m1, m2));
        Assert.False(DocumentValueComparer.Equal(m1, Map(E("a", new DocNumber("1")))));
        Assert.False(DocumentValueComparer.Equal(m1, Map(E("a", new DocNumber("1")), E("c", new DocString("x")))));
        Assert.False(DocumentValueComparer.Equal(m1, Map(E("a", new DocNumber("2")), E("b", new DocString("x")))));
    }

    [Fact]
    public void Sets_IgnoreOrder()
    {
        Assert.True(DocumentValueComparer.Equal(new DocStringSet(["a", "b"]), new DocStringSet(["b", "a"])));
        Assert.False(DocumentValueComparer.Equal(new DocStringSet(["a", "b"]), new DocStringSet(["a", "c"])));
        Assert.False(DocumentValueComparer.Equal(new DocStringSet(["a"]), new DocStringSet(["a", "b"])));
        Assert.True(DocumentValueComparer.Equal(new DocNumberSet(["1", "2"]), new DocNumberSet(["2", "1"])));
        Assert.False(DocumentValueComparer.Equal(new DocNumberSet(["1"]), new DocNumberSet(["2"])));
        Assert.True(DocumentValueComparer.Equal(new DocBinarySet([[1], [2, 3]]), new DocBinarySet([[2, 3], [1]])));
        Assert.False(DocumentValueComparer.Equal(new DocBinarySet([[1]]), new DocBinarySet([[2]])));
    }

    [Fact]
    public void Nested_MapInListInMap()
    {
        static DocumentValue Build(string leaf) => Map(E("l", new DocList([Map(E("x", new DocBinary([1])), E("y", new DocString(leaf)))])));
        Assert.True(DocumentValueComparer.Equal(Build("v"), Build("v")));
        Assert.False(DocumentValueComparer.Equal(Build("v"), Build("w")));
    }

    [Fact]
    public void DeepValues_DoNotOverflow()
    {
        static DocumentValue Deep(int n, string leaf)
        {
            DocumentValue v = new DocString(leaf);
            for (var i = 0; i < n; i++) v = Map(E("c", v));
            return v;
        }
        Assert.True(DocumentValueComparer.Equal(Deep(30, "a"), Deep(30, "a")));
        Assert.False(DocumentValueComparer.Equal(Deep(30, "a"), Deep(30, "b")));
    }

    [Fact]
    public void DocumentKey_From_PartitionFirstThenSort_AndNamesMissing()
    {
        var desc = new TableDescription("t",
            [new KeyAttribute("sk", "N", KeyRole.Sort), new KeyAttribute("pk", "S", KeyRole.Partition)],
            [], "PAY_PER_REQUEST", null, null, 0, 0, null, null, "ACTIVE");
        var item = new DocumentItem([E("sk", new DocNumber("3")), E("x", new DocNull()), E("pk", new DocString("a"))]);
        var key = DocumentKey.From(desc, item);
        Assert.Equal(["pk", "sk"], key.Attributes.Select(a => a.Key));
        var ex = Assert.Throws<ArgumentException>(() => DocumentKey.From(desc, new DocumentItem([E("pk", new DocString("a"))])));
        Assert.Contains("sk", ex.Message);
    }
}
