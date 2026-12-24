using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>Which rows of a verified result are shown.</summary>
public enum CheckFilter { All, Failures, Ok }

/// <summary>A row of a verified result: its values, with the cells the rules looked at marked.</summary>
public sealed class CheckRow(CheckedRow row) : IMarkedRow
{
    public bool Passed { get; } = row.Passed;

    public object?[] Values => row.Values;

    public CellMark MarkOf(int column) =>
        !row.Cells.TryGetValue(column, out var cell) ? CellMark.None : cell.Passed ? CellMark.Passed : CellMark.Failed;

    public string? TipOf(int column) => row.Cells.TryGetValue(column, out var cell) ? cell.Why : null;
}

public sealed partial class ResultSetViewModel
{
    private sealed class Shown : ObservableCollection<CheckRow>
    {
        public void Show(IEnumerable<CheckRow> rows)
        {
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    private List<CheckRow>? _checked;
    private Shown? _shown;

    /// <summary>What the grid of an action step shows: the rows, or the verified ones that pass the filter.</summary>
    public IEnumerable GridRows => (IEnumerable?)_shown ?? Rows;

    internal void Mark(CheckReport report)
    {
        if (!report.HasRowRules) return;
        _checked = report.Rows.Select(r => new CheckRow(r)).ToList();
        _shown = new Shown();
        _shown.Show(_checked);
        OnPropertyChanged(nameof(GridRows));
    }

    // In place, so the grid keeps its sort and column widths.
    internal void Filter(CheckFilter filter) =>
        _shown?.Show(_checked!.Where(r => filter == CheckFilter.All || r.Passed == (filter == CheckFilter.Ok)));
}
