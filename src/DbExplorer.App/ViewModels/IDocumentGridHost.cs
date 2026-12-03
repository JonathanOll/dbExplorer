namespace DbExplorer.App.ViewModels;

/// <summary>
/// A tab whose grid rows are documents (a DynamoDB table): the grid's cell menu copies the whole item as JSON, and says why
/// SQL copy and editing are off. The grid finds it among the data contexts above it, as it finds <see cref="IGridExportHost"/>.
/// </summary>
public interface IDocumentGridHost
{
    /// <summary>Why "Copy as SQL INSERT / UPDATE" is off for these rows.</summary>
    string CopyAsSqlDisabledReason { get; }

    /// <summary>Why editing a cell is off for these rows.</summary>
    string EditDisabledReason { get; }

    /// <summary>The full items of the given grid rows as JSON: one object for one row, an array for several.</summary>
    string ItemsJson(IReadOnlyList<int> rows);
}
