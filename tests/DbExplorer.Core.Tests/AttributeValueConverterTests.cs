using Amazon.DynamoDBv2.Model;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Documents.DynamoDb;

namespace DbExplorer.Core.Tests;

public class AttributeValueConverterTests
{
    private const string Digits38 = "12345678901234567890123456789012345678";
    private const string Decimals37 = "0.1234567890123456789012345678901234567";

    private static string Json(DocumentValue v) => DocumentValueFormat.ToJson(v, indented: false);

    [Fact]
    public void String_Converts()
    {
        var v = Assert.IsType<DocString>(AttributeValueConverter.ToValue(new AttributeValue { S = "héllo" }));

        Assert.Equal("héllo", v.Text);
    }

    [Theory]
    [InlineData(Digits38)]
    [InlineData("1E+125")]
    [InlineData(Decimals37)]
    [InlineData("-0.5")]
    public void Number_KeepsTheExactText(string text)
    {
        var v = Assert.IsType<DocNumber>(AttributeValueConverter.ToValue(new AttributeValue { N = text }));

        Assert.Equal(text, v.Text);
    }

    [Fact]
    public void Binary_Converts()
    {
        var v = Assert.IsType<DocBinary>(AttributeValueConverter.ToValue(new AttributeValue { B = new MemoryStream([1, 2, 3]) }));

        Assert.Equal(new byte[] { 1, 2, 3 }, v.Bytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bool_Converts_EvenWhenFalse(bool value)
    {
        var source = new AttributeValue { BOOL = value };
        Assert.True(source.IsBOOLSet);

        var v = Assert.IsType<DocBool>(AttributeValueConverter.ToValue(source));

        Assert.Equal(value, v.Value);
    }

    [Fact]
    public void Null_GivesDocNull() =>
        Assert.IsType<DocNull>(AttributeValueConverter.ToValue(new AttributeValue { NULL = true }));

    [Fact]
    public void Sets_Convert()
    {
        var ss = Assert.IsType<DocStringSet>(AttributeValueConverter.ToValue(new AttributeValue { SS = ["a", "b"] }));
        var ns = Assert.IsType<DocNumberSet>(AttributeValueConverter.ToValue(new AttributeValue { NS = [Digits38, "1E+125"] }));
        var bs = Assert.IsType<DocBinarySet>(AttributeValueConverter.ToValue(
            new AttributeValue { BS = [new MemoryStream([1]), new MemoryStream([2, 3])] }));

        Assert.Equal(["a", "b"], ss.Items);
        Assert.Equal([Digits38, "1E+125"], ns.Items);
        Assert.Equal(2, bs.Items.Count);
        Assert.Equal(new byte[] { 2, 3 }, bs.Items[1]);
    }

    [Fact]
    public void ListAndMap_Convert_ThreeDeep()
    {
        var deep = new AttributeValue { M = new Dictionary<string, AttributeValue> { ["deep"] = new() { SS = ["x"] } } };
        var source = new AttributeValue
        {
            M = new Dictionary<string, AttributeValue>
            {
                ["a"] = new() { L = [new AttributeValue { N = "1" }, deep] },
                ["b"] = new() { BOOL = false },
            },
        };

        var v = AttributeValueConverter.ToValue(source);

        Assert.Equal("{\"a\":[1,{\"deep\":[\"x\"]}],\"b\":false}", Json(v));
    }

    [Fact]
    public void Converts_NullCollections_AsEmpty()
    {
        var v = Assert.IsType<DocMap>(AttributeValueConverter.ToValue(new AttributeValue()));

        Assert.Empty(v.Entries);
    }

    [Fact]
    public void EmptyList_StaysAList()
    {
        var v = Assert.IsType<DocList>(AttributeValueConverter.ToValue(new AttributeValue { L = [] }));

        Assert.Empty(v.Items);
    }

    [Fact]
    public void Item_KeepsAttributeOrder()
    {
        var item = AttributeValueConverter.ToItem(new Dictionary<string, AttributeValue>
        {
            ["pk"] = new() { S = "a" },
            ["n"] = new() { N = "2" },
        });

        Assert.Equal(["pk", "n"], item.Attributes.Select(a => a.Key));
        Assert.Equal("{\"pk\":\"a\",\"n\":2}", DocumentValueFormat.ItemToJson(item, indented: false));
    }

    public static TheoryData<DocumentValue> EverySubtype() => new()
    {
        new DocString("s"),
        new DocNumber(Digits38),
        new DocNumber("1E+125"),
        new DocNumber(Decimals37),
        new DocBinary([9, 8]),
        new DocBool(true),
        new DocBool(false),
        new DocNull(),
        new DocStringSet(["a", "b"]),
        new DocNumberSet(["1", "2.5"]),
        new DocBinarySet([[1], [2, 3]]),
        new DocList([new DocString("x"), new DocNumber("3"), new DocNull()]),
        new DocMap([new("k", new DocList([new DocMap([new("n", new DocBool(false))])])), new("z", new DocString("y"))]),
    };

    [Theory]
    [MemberData(nameof(EverySubtype))]
    public void Roundtrip_FromValue_ToValue(DocumentValue value)
    {
        var back = AttributeValueConverter.ToValue(AttributeValueConverter.FromValue(value));

        // Records holding lists compare by reference: compare the subtype and the JSON.
        Assert.Equal(value.GetType(), back.GetType());
        Assert.Equal(Json(value), Json(back));
    }

    [Fact]
    public void Cursor_RoundTrips()
    {
        var cursor = new DocumentCursor([new("pk", new DocString("a")), new("sk", new DocNumber(Digits38))]);

        var key = AttributeValueConverter.FromCursor(cursor);
        var back = AttributeValueConverter.ToCursor(key);

        Assert.Equal("a", key["pk"].S);
        Assert.Equal(Digits38, key["sk"].N);
        Assert.NotNull(back);
        Assert.Equal(["pk", "sk"], back.LastKey.Select(k => k.Key));
        Assert.Equal(Digits38, ((DocNumber)back.LastKey[1].Value).Text);
    }

    [Fact]
    public void ToCursor_NullOrEmpty_IsNull()
    {
        Assert.Null(AttributeValueConverter.ToCursor(null));
        Assert.Null(AttributeValueConverter.ToCursor(new Dictionary<string, AttributeValue>()));
    }
}
