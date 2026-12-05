using System.Text.Json;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Export;

namespace DbExplorer.Core.Tests;

public class DocumentExportTests
{
    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attrs) =>
        new(attrs.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private static string Json(IEnumerable<DocumentItem> items)
    {
        var text = new StringWriter();
        var writer = Exporter.TextRowWriter(new ExportSpec(ExportKind.DocumentJson), text);
        writer.Begin(DocumentExport.Columns(["item"]));
        foreach (var i in items) writer.Write([i]);
        writer.End();
        return text.ToString();
    }

    [Fact]
    public void Json_KeepsNumbersExact()
    {
        var json = Json([Item(
            ("big", new DocNumber("12345678901234567890123456789012345678")),
            ("exp", new DocNumber("1E+125")),
            ("neg", new DocNumber("-0.5")))]);
        Assert.Contains("12345678901234567890123456789012345678", json);
        Assert.Contains("1E+125", json);
        Assert.Contains("-0.5", json);
    }

    [Fact]
    public void Json_EmptyList_IsEmptyArray() => Assert.Equal("[]\n", Json([]));

    [Fact]
    public void Json_LayoutAndNesting()
    {
        var nested = new DocMap([new("a", new DocList([new DocMap([new("b", new DocNull())])]))]);
        var json = Json([Item(("m", nested)), Item(("x", new DocString("y")))]);
        Assert.StartsWith("[\n  {\n    \"m\"", json);
        Assert.EndsWith("  }\n]\n", json);
        Assert.Contains("},\n  {", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, doc.RootElement[0].GetProperty("m").GetProperty("a")[0].GetProperty("b").ValueKind);
    }

    [Fact]
    public void Json_SetsBinaryQuotesUnicodeAndSpecialNames()
    {
        var json = Json([Item(
            ("ss", new DocStringSet(["a", "b"])),
            ("empty", new DocList([])),
            ("bin", new DocBinary([1, 2, 3])),
            ("na\"me é", new DocString("line1\r\nline2")),
            ("__proto__", new DocBool(true)))]);
        using var doc = JsonDocument.Parse(json);
        var item = doc.RootElement[0];
        Assert.Equal(2, item.GetProperty("ss").GetArrayLength());
        Assert.Equal(0, item.GetProperty("empty").GetArrayLength());
        Assert.Equal("line1\r\nline2", item.GetProperty("na\"me é").GetString());
        Assert.True(item.GetProperty("__proto__").GetBoolean());
        Assert.Contains("\\r\\n", json);
    }

    [Fact]
    public void Json_NonItemRow_Throws()
    {
        var writer = new DocumentJsonRowWriter(new StringWriter());
        writer.Begin([]);
        Assert.Throws<ExportException>(() => writer.Write(["text"]));
        Assert.Throws<ExportException>(() => writer.Write([]));
    }

    [Fact]
    public void Json_FiveThousandItems_StreamsOneItemAtATime()
    {
        var text = new StringWriter();
        var writer = new DocumentJsonRowWriter(text);
        writer.Begin([]);
        for (var i = 0; i < 5000; i++) writer.Write([Item(("id", new DocNumber(i.ToString())))]);
        writer.End();
        using var doc = JsonDocument.Parse(text.ToString());
        Assert.Equal(5000, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public void CsvRow_EveryType_AndMissingVersusNull()
    {
        var item = Item(
            ("s", new DocString("txt")), ("n", new DocNumber("1E+125")), ("t", new DocBool(true)), ("f", new DocBool(false)),
            ("b", new DocBinary([1, 2, 3])), ("z", new DocNull()),
            ("l", new DocList([new DocString("x")])), ("m", new DocMap([new("k", new DocNumber("1"))])),
            ("ss", new DocStringSet(["a"])));
        string[] names = ["s", "n", "t", "f", "b", "z", "l", "m", "ss", "missing"];
        var row = DocumentExport.CsvRow(item, names);
        Assert.Equal(["txt", "1E+125", "true", "false", "AQID", "NULL", "[\"x\"]", "{\"k\":1}", "[\"a\"]", null], row);
    }

    [Fact]
    public void Columns_FollowNamesAndStayCaseSensitive()
    {
        var columns = DocumentExport.Columns(["Id", "id"]);
        Assert.Equal(["Id", "id"], columns.Select(c => c.Name));
        Assert.All(columns, c => Assert.Equal("document", c.TypeName));
        var row = DocumentExport.CsvRow(Item(("id", new DocString("lower"))), ["Id", "id"]);
        Assert.Equal([null, "lower"], row);
    }

    [Fact]
    public void Csv_QuotesCrLfAndKeepsMissingApartFromNull()
    {
        var names = new[] { "a", "b", "c" };
        var item = Item(("a", new DocString("x\r\ny")), ("b", new DocNull()));
        var text = Exporter.ToText(new ExportSpec(ExportKind.Csv), DocumentExport.Columns(names), [DocumentExport.CsvRow(item, names)]);
        Assert.Equal("a,b,c\r\n\"x\r\ny\",NULL,", text);
    }

    [Fact]
    public void Kind_HasJsonExtension() => Assert.Equal("json", Exporter.Extension(ExportKind.DocumentJson));
}
