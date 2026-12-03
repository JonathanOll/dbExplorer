using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentValueFormatTests
{
    private static DocMap Map(params (string Name, DocumentValue Value)[] entries) =>
        new(entries.Select(e => new KeyValuePair<string, DocumentValue>(e.Name, e.Value)).ToList());

    public static TheoryData<DocumentValue, string> CellRows => new()
    {
        { new DocString("hello"), "hello" },
        { new DocString(""), "" },
        { new DocNumber("42"), "42" },
        { new DocNumber("12345678901234567890123456789012345678"), "12345678901234567890123456789012345678" },
        { new DocNumber("1E+125"), "1E+125" },
        { new DocNumber("0.1234567890123456789012345678901234567"), "0.1234567890123456789012345678901234567" },
        { new DocBool(true), "true" },
        { new DocBool(false), "false" },
        { new DocNull(), "NULL" },
        { new DocBinary(new byte[12]), "<binary 12 bytes>" },
        { new DocBinary(new byte[1]), "<binary 1 byte>" },
        { new DocBinary([]), "<binary 0 bytes>" },
        { new DocList(new DocumentValue[5].Select(_ => (DocumentValue)new DocNull()).ToList()), "[5]" },
        { new DocList([]), "[0]" },
        { Map(("a", new DocString("x")), ("b", new DocNull()), ("c", new DocBool(true))), "{3 fields}" },
        { Map(("a", new DocString("x"))), "{1 field}" },
        { Map(), "{0 fields}" },
        { new DocStringSet(["a", "b", "c"]), "{a, b, c}" },
        { new DocStringSet([]), "{}" },
        { new DocNumberSet(["1", "2.5"]), "{1, 2.5}" },
        { new DocBinarySet([new byte[3], new byte[5]]), "{<binary 3 bytes>, <binary 5 bytes>}" },
        { new DocBinarySet([new byte[1]]), "{<binary 1 byte>}" },
    };

    [Theory]
    [MemberData(nameof(CellRows))]
    public void CellText_FollowsTheRulePerType(DocumentValue value, string expected) =>
        Assert.Equal(expected, DocumentValueFormat.CellText(value, 0));

    [Fact]
    public void CellText_LongString_IsCutWithAnEllipsis()
    {
        var text = DocumentValueFormat.CellText(new DocString(new string('x', 200)), 20);
        Assert.Equal(20, text.Length);
        Assert.Equal(new string('x', 19) + "…", text);
    }

    [Fact]
    public void CellText_NoTruncationWhenMaxLengthIsZeroOrNegative()
    {
        var value = new DocString(new string('x', 200));
        Assert.Equal(200, DocumentValueFormat.CellText(value, 0).Length);
        Assert.Equal(200, DocumentValueFormat.CellText(value, -1).Length);
    }

    [Fact]
    public void CellText_TextExactlyAtTheLimit_IsKept() =>
        Assert.Equal("abcde", DocumentValueFormat.CellText(new DocString("abcde"), 5));

    [Fact]
    public void CellText_LongSet_IsTruncatedByMaxLength()
    {
        var set = new DocStringSet(["alpha", "bravo", "charlie", "delta"]);
        var text = DocumentValueFormat.CellText(set, 12);
        Assert.Equal("{alpha, bra…", text);
    }

    [Fact]
    public void CellText_NeverSplitsASurrogatePair()
    {
        // 😀 is two UTF-16 units: cutting between them would leave a lone surrogate in the grid.
        var text = DocumentValueFormat.CellText(new DocString("ab😀cd"), 4);
        Assert.Equal("ab…", text);
    }

    [Fact]
    public void CellText_DeeplyNestedMap_DoesNotRecurse()
    {
        DocumentValue inner = new DocString("leaf");
        for (var i = 0; i < 200; i++) inner = Map(("n", inner));
        Assert.Equal("{1 field}", DocumentValueFormat.CellText(inner, 0));
    }

    [Fact]
    public void ToJson_KeepsNumbersAsWritten()
    {
        var map = Map(
            ("n", new DocNumber("12345678901234567890123456789012345678")),
            ("e", new DocNumber("1E+125")),
            ("d", new DocNumber("0.1234567890123456789012345678901234567")));

        var json = DocumentValueFormat.ToJson(map, indented: false);

        Assert.Contains("\"n\":12345678901234567890123456789012345678", json);
        Assert.Contains("\"e\":1E+125", json);
        Assert.Contains("\"d\":0.1234567890123456789012345678901234567", json);
    }

    [Fact]
    public void ToJson_Types()
    {
        var map = Map(
            ("s", new DocString("a\"b")),
            ("n", new DocNumber("7")),
            ("b", new DocBinary([1, 2, 3])),
            ("t", new DocBool(true)),
            ("z", new DocNull()),
            ("l", new DocList([new DocNumber("1"), new DocString("x")])),
            ("m", Map(("k", new DocBool(false)))),
            ("ss", new DocStringSet(["a", "b"])),
            ("ns", new DocNumberSet(["1", "2"])),
            ("bs", new DocBinarySet([[1, 2, 3], [4]])));

        var json = DocumentValueFormat.ToJson(map, indented: false);

        Assert.Equal(
            "{\"s\":\"a\\\"b\",\"n\":7,\"b\":\"AQID\",\"t\":true,\"z\":null,\"l\":[1,\"x\"],\"m\":{\"k\":false},"
            + "\"ss\":[\"a\",\"b\"],\"ns\":[1,2],\"bs\":[\"AQID\",\"BA==\"]}",
            json);
    }

    [Fact]
    public void ToJson_Scalars_AtTheRoot()
    {
        Assert.Equal("\"x\"", DocumentValueFormat.ToJson(new DocString("x"), false));
        Assert.Equal("12", DocumentValueFormat.ToJson(new DocNumber("12"), false));
        Assert.Equal("null", DocumentValueFormat.ToJson(new DocNull(), false));
    }

    [Fact]
    public void ToJson_Indented_UsesLineFeedOnly()
    {
        var json = DocumentValueFormat.ToJson(Map(("a", new DocNumber("1")), ("b", new DocList([new DocNull()]))), indented: true);

        Assert.Contains("\n", json);
        Assert.DoesNotContain("\r", json);
    }

    [Fact]
    public void ToJson_DoesNotEscapeNonAsciiLetters() =>
        Assert.Equal("\"é<&>\"", DocumentValueFormat.ToJson(new DocString("é<&>"), false));

    [Fact]
    public void ItemToJson_PreservesAttributeOrder()
    {
        var item = new DocumentItem(
        [
            new("zeta", new DocNumber("1")),
            new("alpha", new DocString("x")),
            new("mid", new DocBool(true)),
        ]);

        Assert.Equal("{\"zeta\":1,\"alpha\":\"x\",\"mid\":true}", DocumentValueFormat.ItemToJson(item, indented: false));
    }

    [Fact]
    public void DocumentItem_TryGet_IsOrdinalAndCaseSensitive()
    {
        var item = new DocumentItem([new("Id", new DocNumber("1"))]);

        Assert.True(item.TryGet("Id", out var found));
        Assert.Equal(new DocNumber("1"), found);
        Assert.False(item.TryGet("id", out _));
        Assert.False(item.TryGet("missing", out _));
    }

    [Fact]
    public void TypeLabel_EveryType()
    {
        Assert.Equal("S", DocumentValueFormat.TypeLabel(new DocString("")));
        Assert.Equal("N", DocumentValueFormat.TypeLabel(new DocNumber("1")));
        Assert.Equal("B", DocumentValueFormat.TypeLabel(new DocBinary([])));
        Assert.Equal("BOOL", DocumentValueFormat.TypeLabel(new DocBool(true)));
        Assert.Equal("NULL", DocumentValueFormat.TypeLabel(new DocNull()));
        Assert.Equal("L", DocumentValueFormat.TypeLabel(new DocList([])));
        Assert.Equal("M", DocumentValueFormat.TypeLabel(Map()));
        Assert.Equal("SS", DocumentValueFormat.TypeLabel(new DocStringSet([])));
        Assert.Equal("NS", DocumentValueFormat.TypeLabel(new DocNumberSet([])));
        Assert.Equal("BS", DocumentValueFormat.TypeLabel(new DocBinarySet([])));
    }
}
