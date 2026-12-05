namespace DbExplorer.App.ViewModels;

/// <summary>
/// A tab whose grid rows are documents (a DynamoDB table): the grid's cell menu copies the whole item as JSON, and says why
/// SQL copy and editing are off. The grid finds it among the data contexts above it, as it finds <see cref="IGridExportHost"/>.
/// </summary>
public interface IDocumentGridHost
{
    /// <summary>Why "Copy as SQL INSERT / UPDATE" is off for these rows.</summary>
    string CopyAsSqlDisabledReason { get; }

    /// <summary>Why editing the item on this grid row is off; null when it can run.</summary>
    string? EditDisabledReasonFor(int row);

    /// <summary>Why deleting these grid rows is off; null when it can run.</summary>
    string? DeleteDisabledReasonFor(IReadOnlyList<int> rows);

    /// <summary>Why creating an item is off; null when it can run.</summary>
    string? NewDisabledReason { get; }

    /// <summary>Opens the item editor on a blank item.</summary>
    Task NewItemAsync();

    /// <summary>Opens the item editor on this row (wired by the shell).</summary>
    Task EditRowAsync(int row);

    /// <summary>Deletes the single row after its confirmation.</summary>
    Task DeleteRowsAsync(IReadOnlyList<int> rows);

    /// <summary>The full items of the given grid rows as JSON: one object for one row, an array for several.</summary>
    string ItemsJson(IReadOnlyList<int> rows);
}
