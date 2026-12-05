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

    /// <summary>
    /// Every page of a read as a stream: one page request at a time, each page written then dropped, so memory holds one page
    /// whatever the table size. A CSV-like format keeps the <paramref name="names"/> it was given (a later attribute is not
    /// a column); JSON writes the items themselves. <paramref name="onPage"/> sees each page (consumed capacity, progress).
    /// </summary>
    public static RowSource AllPages(
        IDocumentClient client, DocumentPageRequest first, IReadOnlyList<string> names, bool items, Action<DocumentPage>? onPage = null) =>
        async (sink, ct) =>
        {
            sink.Begin(items ? [new ExportColumn("item", "document", typeof(string))] : Columns(names));
            var request = first with { Cursor = null };
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var page = await client.ReadPageAsync(request, ct).ConfigureAwait(false);
                onPage?.Invoke(page);
                foreach (var item in page.Items)
                {
                    ct.ThrowIfCancellationRequested();
                    sink.Write(items ? [item] : CsvRow(item, names));
                }
                if (page.Next is not { } next) return;
                request = request with { Cursor = next };
            }
        };
}
