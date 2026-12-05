using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

public sealed partial class DocumentTabViewModel : IGridExportHost
{
    public const string OnlyLoadedText = "Only the loaded items can be exported.";

    /// <summary>Copy and export of the grid; set by the shell.</summary>
    public ExportServices? ExportServices { get; set; }

    /// <summary>Built from <see cref="Items"/>, never from the cell text: nested values and types survive.</summary>
    public ExportContext CreateExportContext(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows, GridSlice? selection)
    {
        var names = columns.Select(c => c.Name).ToList();
        var items = Items;
        var index = _applied?.Request.Index;
        return new ExportContext
        {
            Columns = DocumentExport.Columns(names),
            Rows = items.Select(i => DocumentExport.CsvRow(i, names)).ToList(),
            JsonItems = items,
            IsDocument = true,
            Selection = selection,
            Kind = DbKind.DynamoDb,
            Table = null,
            KeyColumns = (Description?.Keys ?? []).Select(k => k.Name).ToList(),
            BaseName = string.IsNullOrWhiteSpace(index) ? Table : $"{Table}-{index}",
            OpenAllRows = null,
            AllRowsUnavailable = OnlyLoadedText,
        };
    }
}
