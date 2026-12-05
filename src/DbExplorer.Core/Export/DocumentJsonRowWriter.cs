using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Export;

/// <summary>An array of items as typed JSON. Documents have no schema: the column list is ignored, each row is one item.</summary>
public sealed class DocumentJsonRowWriter(TextWriter output) : RowWriter
{
    private bool _any;

    public override void Begin(IReadOnlyList<ExportColumn> columns) => output.Write('[');

    public override void Write(object?[] row)
    {
        if (row.Length == 0 || row[0] is not DocumentItem item)
            throw new ExportException("A document export needs the item itself in the first cell.");
        output.Write(_any ? ",\n  " : "\n  ");
        _any = true;
        output.Write(DocumentValueFormat.ItemToJson(item, indented: true).Replace("\n", "\n  "));   // line breaks inside strings are escaped
    }

    public override void End() => output.Write(_any ? "\n]\n" : "]\n");
}
