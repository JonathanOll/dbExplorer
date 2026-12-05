using System.Diagnostics;
using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentTypedJsonTests
{
    private static DocumentItem Item(params (string Name, DocumentValue Value)[] a) =>
        new(a.Select(e => new KeyValuePair<string, DocumentValue>(e.Name, e.Value)).ToList());

    private static DocMap Map(params (string Name, DocumentValue Value)[] a) =>
        new(a.Select(e => new KeyValuePair<string, DocumentValue>(e.Name, e.Value)).ToList());

    private static DocumentItem ParseOk(string text)
    {
        var r = DocumentTypedJson.Parse(text);
        Assert.True(r.Errors.Count == 0, string.Join("; ", r.Errors.Select(e => e.Message)));
        return r.Item!;
    }

    private static TypedJsonError One(string text)
    {
        var r = DocumentTypedJson.Parse(text);
        Assert.Null(r.Item);
        return Assert.Single(r.Errors);
    }

    private static void AssertRoundTrip(DocumentItem item)
    {
        var text = DocumentTypedJson.Write(item);
        var back = ParseOk(text);
        Assert.Equal(text, DocumentTypedJson.Write(back));
        Assert.Equal(item.Attributes.Count, back.Attributes.Count);
        for (var i = 0; i < item.Attributes.Count; i++)
        {
            Assert.Equal(item.Attributes[i].Key, back.Attributes[i].Key);
            Assert.True(DocumentValueFormat.ToJson(item.Attributes[i].Value, false) ==
                        DocumentValueFormat.ToJson(back.Attributes[i].Value, false));
            Assert.Equal(DocumentValueFormat.TypeLabel(item.Attributes[i].Value), DocumentValueFormat.TypeLabel(back.Attributes[i].Value));
        }
    }

    [Fact]
    public void Write_UsesTypedWrappersAndNumberStrings()
    {
        var text = DocumentTypedJson.Write(Item(("a", new DocString("x")), ("n", new DocNumber("12")), ("b", new DocBinary([1, 2, 3])),
            ("z", new DocNull()), ("t", new DocBool(true))));
        Assert.DoesNotContain('\r', text);
        Assert.Contains("\"S\": \"x\"", text);
        Assert.Contains("\"N\": \"12\"", text);
        Assert.Contains("\"B\": \"AQID\"", text);
        Assert.Contains("\"NULL\": true", text);
        Assert.Contains("\"BOOL\": true", text);
        Assert.StartsWith("{\n  \"a\"", text);
    }

    [Fact]
    public void RoundTrip_EveryType()
    {
        AssertRoundTrip(Item(
            ("s", new DocString("héllo ☃ \"q\"\n\ttab")),
            ("empty", new DocString("")),
            ("n38", new DocNumber("12345678901234567890123456789012345678")),
            ("big", new DocNumber("1E+125")),
            ("small", new DocNumber("1E-130")),
            ("neg", new DocNumber("-0.5")),
            ("b0", new DocBinary([])),
            ("b3", new DocBinary([0, 255, 7])),
            ("t", new DocBool(true)), ("f", new DocBool(false)),
            ("nul", new DocNull()),
            ("l", new DocList([new DocString("a"), new DocNumber("1"), new DocList([]), Map()])),
            ("m", Map(("x", new DocNull()), ("y", Map(("z", new DocList([new DocBool(false)])))))),
            ("ss", new DocStringSet(["b", "a", ""])),
            ("ns", new DocNumberSet(["1", "2.50", "1E+125"])),
            ("bs", new DocBinarySet([[], [1], [1, 2]])),
            ("a.b \"c\"", new DocString("odd name"))));
    }

    [Fact]
    public void RoundTrip_EmptyCollections_AndNullVersusMissing()
    {
        var item = Item(("l", new DocList([])), ("m", Map()), ("nul", new DocNull()));
        var back = ParseOk(DocumentTypedJson.Write(item));
        Assert.IsType<DocList>(back.Attributes[0].Value);
        Assert.IsType<DocMap>(back.Attributes[1].Value);
        Assert.IsType<DocNull>(back.Attributes[2].Value);
        Assert.False(back.TryGet("missing", out _));
        Assert.Equal(3, back.Attributes.Count);
    }

    [Fact]
    public void Parse_NumbersKeepTheirTextExactly()
    {
        var item = ParseOk("""{"a":{"N":"1.0"},"b":{"N":"12345678901234567890123456789012345678"},"c":{"N":"1E+125"},"d":{"NS":["2.50","1"]}}""");
        Assert.Equal("1.0", ((DocNumber)item.Attributes[0].Value).Text);
        Assert.Equal("12345678901234567890123456789012345678", ((DocNumber)item.Attributes[1].Value).Text);
        Assert.Equal("1E+125", ((DocNumber)item.Attributes[2].Value).Text);
        Assert.Equal(new[] { "2.50", "1" }, ((DocNumberSet)item.Attributes[3].Value).Items);
    }

    [Fact]
    public void Parse_EmptyObject_IsAnEmptyItem()
    {
        var item = ParseOk("{}");
        Assert.Empty(item.Attributes);
    }

    [Fact]
    public void Parse_KeepsAttributeOrder()
    {
        var item = ParseOk("""{"z":{"S":"1"},"a":{"S":"2"},"m":{"S":"3"}}""");
        Assert.Equal(new[] { "z", "a", "m" }, item.Attributes.Select(a => a.Key));
    }

    public static TheoryData<string, string> ErrorRows => new()
    {
        { "", "The text is empty." },
        { "   \n", "The text is empty." },
        { "[]", "The item must be a JSON object." },
        { "\"x\"", "The item must be a JSON object." },
        { "{", "" },
        { """{"a":{"S":"x"},}""", "" },
        { """{"a":{"S":"x"}} x""", "" },
        { "{ /* c */ }", "" },
        { """{"a":{"X":"x"}}""", "Unknown type \"X\"" },
        { """{"a":{"S":"x","N":"1"}}""", "A value takes exactly one type tag." },
        { """{"a":{}}""", "A value takes exactly one type tag." },
        { """{"a":"x"}""", "Each value must be an object" },
        { """{"a":{"S":1}}""", "S must be a string." },
        { """{"a":{"N":1}}""", "N must be a string" },
        { """{"a":{"N":"abc"}}""", "not a valid number" },
        { """{"a":{"N":"1e126"}}""", "not a valid number" },
        { """{"a":{"N":"1e-131"}}""", "not a valid number" },
        { """{"a":{"N":"123456789012345678901234567890123456789"}}""", "not a valid number" },
        { """{"a":{"N":""}}""", "not a valid number" },
        { """{"a":{"N":"1\n"}}""", "not a valid number" },
        { """{"a":{"B":"!!"}}""", "not valid base64" },
        { """{"a":{"B":"QUJD "}}""", "not valid base64" },
        { """{"a":{"BOOL":"true"}}""", "BOOL must be true or false." },
        { """{"a":{"NULL":false}}""", "NULL must be true." },
        { """{"a":{"L":{}}}""", "L must be an array." },
        { """{"a":{"M":[]}}""", "M must be an object." },
        { """{"a":{"SS":[]}}""", "A set cannot be empty." },
        { """{"a":{"NS":[]}}""", "A set cannot be empty." },
        { """{"a":{"BS":[]}}""", "A set cannot be empty." },
        { """{"a":{"SS":["x","x"]}}""", "Duplicate member in a set" },
        { """{"a":{"NS":["1","1"]}}""", "Duplicate member in a set" },
        { """{"a":{"BS":["AQ==","AQ=="]}}""", "Duplicate member in a set" },
        { """{"a":{"SS":[1]}}""", "SS members must be strings." },
        { """{"a":{"NS":["x"]}}""", "not a valid number" },
        { """{"a":{"BS":["***"]}}""", "not valid base64" },
        { """{"a":{"S":"x"},"a":{"S":"y"}}""", "Duplicate attribute name \"a\"." },
        { """{"a":{"M":{"b":{"S":"x"},"b":{"S":"y"}}}}""", "Duplicate attribute name \"b\"." },
        { """{"":{"S":"x"}}""", "An attribute name cannot be empty." },
        { """{"a":{"M":{"":{"S":"x"}}}}""", "An attribute name cannot be empty." },
    };

    [Theory]
    [MemberData(nameof(ErrorRows))]
    public void Parse_Error(string text, string expected)
    {
        var e = One(text);
        Assert.Contains(expected, e.Message);
        Assert.True(e.Line >= 1 && e.Column >= 1);
    }

    [Fact]
    public void Error_LineColumnAndPath()
    {
        var r = DocumentTypedJson.Parse("{\n  \"tags\": { \"SS\": [\"a\", \"b\", \"a\"] }\n}");
        var e = Assert.Single(r.Errors);
        Assert.Equal("tags.SS[2]", e.Path);
        Assert.Equal(2, e.Line);
        Assert.Equal(30, e.Column);
    }

    [Fact]
    public void Error_InvalidJson_HasPosition()
    {
        var r = DocumentTypedJson.Parse("{\n  \"a\": oops\n}");
        var e = Assert.Single(r.Errors);
        Assert.Equal(2, e.Line);
        Assert.Equal(8, e.Column);
        Assert.DoesNotContain("LineNumber", e.Message);
    }

    [Fact]
    public void Error_TypeErrorInsideNestedValue_HasPath()
    {
        var r = DocumentTypedJson.Parse("""{"m":{"M":{"l":{"L":[{"S":"ok"},{"N":"x"}]}}}}""");
        var e = Assert.Single(r.Errors);
        Assert.Equal("m.M.l.L[1]", e.Path);
    }

    [Fact]
    public void Parse_CollectsSeveralErrors_UpToTwenty()
    {
        var r = DocumentTypedJson.Parse("""{"a":{"N":"x"},"b":{"X":1},"c":{"SS":[]}}""");
        Assert.Equal(3, r.Errors.Count);
        Assert.Null(r.Item);

        var many = "{" + string.Join(",", Enumerable.Range(0, 50).Select(i => $"\"k{i}\":{{\"N\":\"x\"}}")) + "}";
        Assert.Equal(20, DocumentTypedJson.Parse(many).Errors.Count);
    }

    [Fact]
    public void Parse_NestingLimit_32Levels()
    {
        string Nest(int levels)
        {
            var inner = "{\"S\":\"leaf\"}";
            for (var i = 1; i < levels; i++) inner = "{\"M\":{\"k\":" + inner + "}}";
            return "{\"a\":" + inner + "}";
        }
        Assert.Empty(DocumentTypedJson.Parse(Nest(32)).Errors);
        var e = Assert.Single(DocumentTypedJson.Parse(Nest(33)).Errors);
        Assert.Equal("Items nest at most 32 levels.", e.Message);
        // far deeper than the reader allows: still an error, never an exception or a stack overflow
        var deep = DocumentTypedJson.Parse(Nest(5000));
        Assert.Contains(deep.Errors, x => x.Message == "Items nest at most 32 levels.");
    }

    [Fact]
    public void Parse_EmptyStringValue_IsAccepted()
    {
        var item = ParseOk("""{"a":{"S":""}}""");
        Assert.Equal("", ((DocString)item.Attributes[0].Value).Text);
    }

    [Fact]
    public void Parse_LargeItem_IsFast()
    {
        var item = Item(("big", new DocString(new string('x', 400_000))), ("n", new DocNumber("1")));
        var text = DocumentTypedJson.Write(item);
        DocumentTypedJson.Parse(text);   // warm up
        var sw = Stopwatch.StartNew();
        var r = DocumentTypedJson.Parse(text);
        sw.Stop();
        Assert.Empty(r.Errors);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Source_UsesNoFloatingPointNumbers()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "DbExplorer.sln")) && !File.Exists(Path.Combine(dir, "DbExplorer.slnx")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        foreach (var file in new[] { "DocumentTypedJson.cs", "DocumentNumbers.cs" })
        {
            var text = File.ReadAllText(Path.Combine(dir!, "src", "DbExplorer.Core", "Documents", file));
            Assert.DoesNotMatch(@"\b(decimal|double|float)\b", text);
            Assert.DoesNotContain("GetDouble", text);
            Assert.DoesNotContain("GetDecimal", text);
        }
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("-0", true)]
    [InlineData("1", true)]
    [InlineData("-0.5", true)]
    [InlineData("1.0", true)]
    [InlineData("00012", true)]
    [InlineData("1E+125", true)]
    [InlineData("9.9999999999999999999999999999999999999E+125", true)]
    [InlineData("1e-130", true)]
    [InlineData("0.1e-129", true)]
    [InlineData("0E+9999", true)]
    [InlineData("12345678901234567890123456789012345678", true)]
    [InlineData("1234567890123456789012345678901234567.8", true)]
    [InlineData("123456789012345678901234567890123456789", false)]
    [InlineData("1E+126", false)]
    [InlineData("12E+125", false)]
    [InlineData("1E-131", false)]
    [InlineData("1E99999999999", false)]
    [InlineData("", false)]
    [InlineData("+1", false)]
    [InlineData(".5", false)]
    [InlineData("5.", false)]
    [InlineData("1e", false)]
    [InlineData("NaN", false)]
    [InlineData("Infinity", false)]
    [InlineData("1,5", false)]
    [InlineData(" 1", false)]
    [InlineData("1\n", false)]
    [InlineData("١٢٣", false)]
    [InlineData("0x10", false)]
    public void IsValid(string text, bool expected) => Assert.Equal(expected, DocumentNumbers.IsValid(text));

    [Fact]
    public void IsValid_Null_IsFalse() => Assert.False(DocumentNumbers.IsValid(null));
}
