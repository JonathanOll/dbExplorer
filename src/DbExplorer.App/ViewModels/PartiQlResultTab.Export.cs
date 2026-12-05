using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

public sealed partial class PartiQlResultTab : IGridExportHost
{
    /// <summary>Copy and export of the grid; set by the tab that shows the result.</summary>
    public ExportServices? ExportServices { get; set; }

    /// <summary>Built from the items read so far; a statement is never run again for an export.</summary>
    public ExportContext CreateExportContext(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows, GridSlice? selection)
    {
        var names = columns.Select(c => c.Name).ToList();
        return new ExportContext
        {
            Columns = DocumentExport.Columns(names),
            Rows = _items.Select(i => DocumentExport.CsvRow(i, names)).ToList(),
            JsonItems = _items.ToList(),
            IsDocument = true,
            Selection = selection,
            Kind = DbKind.DynamoDb,
            KeyColumns = _keys.Select(k => k.Name).ToList(),
            BaseName = "PartiQL result",
            AllRowsUnavailable = DocumentTabViewModel.OnlyLoadedText,
        };
    }
}
