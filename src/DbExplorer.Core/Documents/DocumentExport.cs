using DbExplorer.Core.Export;

namespace DbExplorer.Core.Documents;

/// <summary>Rows of document items for the delimited and Markdown exporters (the JSON one takes the items themselves).</summary>
public static class DocumentExport
{
    public static IReadOnlyList<ExportColumn> Columns(IReadOnlyList<string> names) =>
        names.Select(n => new ExportColumn(n, "document", typeof(string))).ToList();

    /// <summary>One string per column; null for an attribute the item does not have, so a stored NULL stays apart from it.</summary>
    public static object?[] CsvRow(DocumentItem item, IReadOnlyList<string> names)
    {
        var row = new object?[names.Count];
        for (var i = 0; i < names.Count; i++)
            row[i] = item.TryGet(names[i], out var value) ? CellText(value) : null;
        return row;
    }

    public static string CellText(DocumentValue value) => value switch
    {
        DocString s => s.Text,
        DocNumber n => n.Text,
        DocBool b => b.Value ? "true" : "false",
        DocBinary b => Convert.ToBase64String(b.Bytes),
        DocNull => "NULL",
        _ => DocumentValueFormat.ToJson(value, indented: false),
    };
}
