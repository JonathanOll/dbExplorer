using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// Description of a table for the Structure sub-tab: columns, foreign keys and indexes. The sections can be narrowed with a
/// text filter; the source lists never change, only what <see cref="Columns"/>, <see cref="ForeignKeys"/> and
/// <see cref="Indexes"/> expose.
/// </summary>
public sealed partial class StructureViewModel : ObservableObject
{
    private readonly IReadOnlyList<StructureColumn> _allColumns;
    private readonly IReadOnlyList<StructureForeignKey> _allForeignKeys;
    private readonly IReadOnlyList<StructureIndex> _allIndexes;
    private string[] _words = [];

    /// <summary>
    /// A fresh instance each time: it holds the filter text, which must not be shared between the tabs that have no schema info yet.
    /// </summary>
    public static StructureViewModel Empty => new(null, _ => Task.CompletedTask);

    /// <param name="openTable">Opens a table in a new tab (used by the foreign-key links).</param>
    /// <param name="focusColumn">Shows a column in the Data sub-tab (double-click a column row); without it nothing happens.</param>
    public StructureViewModel(TableInfo? table, Func<TableRef, Task> openTable, Action<string>? focusColumn = null)
    {
        if (table is null)
        {
            _allColumns = [];
            _allForeignKeys = [];
            _allIndexes = [];
        }
        else
        {
            _allColumns = table.Columns.OrderBy(c => c.Ordinal).Select(c =>
            {
                var fk = table.ForeignKeys.FirstOrDefault(f => f.Columns.Contains(c.Name, StringComparer.OrdinalIgnoreCase));
                return new StructureColumn(c, fk, openTable, focusColumn);
            }).ToList();
            _allForeignKeys = table.ForeignKeys.Select(f => new StructureForeignKey(f, openTable)).ToList();
            _allIndexes = table.Indexes.Select(i => new StructureIndex(i.Name, i.Unique, string.Join(", ", i.Columns))).ToList();
        }
        Columns = _allColumns;
        ForeignKeys = _allForeignKeys;
        Indexes = _allIndexes;
    }

    /// <summary>What the user typed in the filter box; words are separated by spaces and must all match the same row.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearFilterCommand))]
    private string _filterText = "";

    /// <summary>The columns on screen: all of them, or the ones that match the filter.</summary>
    public IReadOnlyList<StructureColumn> Columns { get; private set; }

    public IReadOnlyList<StructureForeignKey> ForeignKeys { get; private set; }

    public IReadOnlyList<StructureIndex> Indexes { get; private set; }

    public bool HasFilter => _words.Length > 0;

    public bool HasColumns => Columns.Count > 0;

    public bool HasForeignKeys => ForeignKeys.Count > 0;

    public bool HasIndexes => Indexes.Count > 0;

    // While filtering, a section with no match disappears (title, grid and its "none" line); without a filter all three stay,
    // empty ones included, as they always were.
    public bool ShowColumns => !HasFilter || HasColumns;

    public bool ShowForeignKeys => !HasFilter || HasForeignKeys;

    public bool ShowIndexes => !HasFilter || HasIndexes;

    /// <summary>The filter matches nothing at all: the page shows one empty state instead of the sections.</summary>
    public bool NoMatch => HasFilter && !HasColumns && !HasForeignKeys && !HasIndexes;

    // Section titles carry their count: "COLUMNS (12)", or "COLUMNS (3 of 12)" while filtering.
    public string ColumnsTitle => Title("COLUMNS", Columns.Count, _allColumns.Count);

    public string ForeignKeysTitle => Title("FOREIGN KEYS", ForeignKeys.Count, _allForeignKeys.Count);

    public string IndexesTitle => Title("INDEXES", Indexes.Count, _allIndexes.Count);

    [RelayCommand(CanExecute = nameof(HasFilter))]
    private void ClearFilter() => FilterText = "";

    partial void OnFilterTextChanged(string value)
    {
        _words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (_words.Length == 0)
        {
            Columns = _allColumns;
            ForeignKeys = _allForeignKeys;
            Indexes = _allIndexes;
        }
        else
        {
            Columns = _allColumns.Where(c => Matches(c.Name, c.DataType, c.Key, c.References, c.NullText)).ToList();
            ForeignKeys = _allForeignKeys.Where(f => Matches(f.Name, f.Columns, f.Target)).ToList();
            Indexes = _allIndexes.Where(i => Matches(i.Name, i.Columns, i.Unique ? "unique" : "")).ToList();
        }
        // The lists first: the view re-reads the visibility and the titles once it has the new rows.
        OnPropertyChanged(nameof(Columns));
        OnPropertyChanged(nameof(ForeignKeys));
        OnPropertyChanged(nameof(Indexes));
        foreach (var name in new[]
                 {
                     nameof(HasFilter), nameof(HasColumns), nameof(HasForeignKeys), nameof(HasIndexes), nameof(ShowColumns),
                     nameof(ShowForeignKeys), nameof(ShowIndexes), nameof(NoMatch), nameof(ColumnsTitle), nameof(ForeignKeysTitle),
                     nameof(IndexesTitle),
                 })
            OnPropertyChanged(name);
    }

    // Every word is a case-insensitive substring of at least one visible text of the row (the words hold no space, so a word
    // cannot straddle two texts).
    private bool Matches(params string[] texts) =>
        _words.All(w => texts.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)));

    private string Title(string label, int shown, int total) => HasFilter ? $"{label} ({shown} of {total})" : $"{label} ({total})";

    internal static string Describe(ForeignKeyInfo fk) => $"{fk.RefTable} ({string.Join(", ", fk.RefColumns)})";
}

public sealed class StructureColumn
{
    private readonly ForeignKeyInfo? _foreignKey;
    private readonly Func<TableRef, Task> _openTable;

    private readonly Action<string>? _focusColumn;

    internal StructureColumn(ColumnInfo column, ForeignKeyInfo? foreignKey, Func<TableRef, Task> openTable, Action<string>? focusColumn = null)
    {
        _focusColumn = focusColumn;
        Column = column;
        _foreignKey = foreignKey;
        _openTable = openTable;
        Key = (column.IsPrimaryKey, foreignKey is not null) switch
        {
            (true, true) => "PK, FK",
            (true, false) => "PK",
            (false, true) => "FK",
            _ => "",
        };
        References = foreignKey is null ? "" : StructureViewModel.Describe(foreignKey);
        OpenCommand = new AsyncRelayCommand(OpenReferenceAsync);
    }

    public ColumnInfo Column { get; }
    public int Ordinal => Column.Ordinal + 1;
    public string Name => Column.Name;
    public string DataType => Column.DataType;
    public bool Nullable => Column.Nullable;
    public string NullText => Column.Nullable ? "NULL" : "NOT NULL";
    public bool IsPrimaryKey => Column.IsPrimaryKey;

    /// <summary>The column cannot be NULL: shown emphasised, a nullable column is shown faint.</summary>
    public bool IsRequired => !Column.Nullable;

    /// <summary>Shows this column in the Data sub-tab (scrolls to it and lights it).</summary>
    public void Jump() => _focusColumn?.Invoke(Column.Name);

    /// <summary>"PK", "FK", "PK, FK" or empty.</summary>
    public string Key { get; }

    /// <summary>Referenced table and columns, e.g. "customers (id)"; empty when the column is not part of a foreign key.</summary>
    public string References { get; }

    public bool HasReference => _foreignKey is not null;

    public ICommand OpenCommand { get; }

    /// <summary>Opens the referenced table; does nothing for a column without a foreign key.</summary>
    public Task OpenReferenceAsync() => _foreignKey is null ? Task.CompletedTask : _openTable(_foreignKey.RefTable);
}

public sealed class StructureForeignKey
{
    private readonly ForeignKeyInfo _foreignKey;
    private readonly Func<TableRef, Task> _openTable;

    internal StructureForeignKey(ForeignKeyInfo foreignKey, Func<TableRef, Task> openTable)
    {
        _foreignKey = foreignKey;
        _openTable = openTable;
        Columns = string.Join(", ", foreignKey.Columns);
        Target = StructureViewModel.Describe(foreignKey);
        OpenCommand = new AsyncRelayCommand(OpenAsync);
    }

    public string Name => _foreignKey.Name;
    public string Columns { get; }
    public string Target { get; }
    public ICommand OpenCommand { get; }

    public Task OpenAsync() => _openTable(_foreignKey.RefTable);
}

public sealed record StructureIndex(string Name, bool Unique, string Columns);
