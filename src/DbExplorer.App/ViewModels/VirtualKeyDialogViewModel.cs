using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Querying;

namespace DbExplorer.App.ViewModels;

/// <summary>One selectable column of the virtual key dialog.</summary>
public sealed partial class VirtualKeyColumn(string name, string dataType, bool isKeyable, bool isSelected, bool inUniqueIndex = false)
    : ObservableObject
{
    private bool _isSelected = isSelected;

    /// <summary>Called when the tick changes, so the dialog recounts.</summary>
    internal Action? Changed { get; set; }

    public string Name { get; } = name;
    public string DataType { get; } = dataType;

    /// <summary>False for types the engine cannot compare with "=" (e.g. SQL Server text/ntext/image/xml).</summary>
    public bool IsKeyable { get; } = isKeyable;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            Changed?.Invoke();
        }
    }

    /// <summary>The column is part of a unique index: a hint that it identifies rows safely.</summary>
    public bool InUniqueIndex { get; } = inUniqueIndex;

    public string Label => IsKeyable ? $"{Name}  ({DataType})" : $"{Name}  ({DataType}) - cannot be used in a key";

    /// <summary>Why the check box of an unusable column is off; null for a usable one.</summary>
    public string? DisabledTip => IsKeyable ? null : "This engine cannot compare this type with \"=\": it cannot identify a row.";
}

/// <summary>
/// State of the "Define key" dialog: which columns identify a row of a table that has no primary key. Pure logic,
/// the window only binds to it. <see cref="Result"/> is what gets persisted as the virtual key.
/// </summary>
public sealed partial class VirtualKeyDialogViewModel : ObservableObject
{
    public const string Warning =
        "A key that is not unique can match several rows. Saves are rolled back when an edited or deleted row " +
        "matches more than one row, so choose columns that are unique per row.";

    private bool _useAllColumns;

    public VirtualKeyDialogViewModel(TableInfo table, DbKind kind, IReadOnlyList<string>? current)
    {
        Table = table.Ref;
        var selected = current is null ? [] : current.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unique = table.Indexes.Where(i => i.Unique).SelectMany(i => i.Columns).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _useAllColumns = current is not null && selected.Contains("*");
        Columns = table.Columns.OrderBy(c => c.Ordinal)
            .Select(c =>
            {
                var keyable = IsKeyable(c, kind);
                return new VirtualKeyColumn(c.Name, c.DataType, keyable, keyable && !_useAllColumns && selected.Contains(c.Name), unique.Contains(c.Name));
            })
            .ToList();
        foreach (var column in Columns) column.Changed = Refresh;
    }

    public TableRef Table { get; }

    /// <summary>The line under the title.</summary>
    public string Heading => $"Columns that identify a row of {Table}";

    public IReadOnlyList<VirtualKeyColumn> Columns { get; }

    /// <summary>"All columns": every column that can be compared; unusable ones are left out.</summary>
    public bool UseAllColumns
    {
        get => _useAllColumns;
        set
        {
            if (!SetProperty(ref _useAllColumns, value)) return;
            OnPropertyChanged(nameof(ColumnsEnabled));
            OnPropertyChanged(nameof(ColumnsTip));
            Refresh();
        }
    }

    /// <summary>The column list is used only when "all columns" is off.</summary>
    public bool ColumnsEnabled => !UseAllColumns;

    /// <summary>Why the column list is off: "all columns" is chosen; null while it is on.</summary>
    public string? ColumnsTip => UseAllColumns ? "Clear “Use all columns” to choose the columns one by one." : null;

    /// <summary>Some column is part of a unique index (those columns are marked in the dialog).</summary>
    public bool HasUniqueIndexColumns => Columns.Any(c => c.InUniqueIndex);

    public bool HasExcludedColumns => Columns.Any(c => !c.IsKeyable);

    public string? ExcludedNote => HasExcludedColumns
        ? "Columns that cannot be compared with \"=\" on this engine (" +
          string.Join(", ", Columns.Where(c => !c.IsKeyable).Select(c => c.Name)) + ") are never part of a key."
        : null;

    /// <summary>Why <see cref="Result"/> cannot be built (nothing chosen), or null.</summary>
    public string? Error
    {
        get
        {
            var keyable = Columns.Where(c => c.IsKeyable).ToList();
            if (UseAllColumns) return keyable.Count == 0 ? "No column of this table can be used in a key." : null;
            return keyable.Any(c => c.IsSelected) ? null : "Select at least one column.";
        }
    }

    /// <summary>"Use this key" is on: a key can be built.</summary>
    public bool CanUse => Error is null;

    /// <summary>The tooltip of "Use this key": what it does, or why it is off.</summary>
    public string UseTip => Error ?? "Use these columns as the key of the table (Enter)";

    /// <summary>The footer line: what is chosen, or what is missing.</summary>
    public string CounterText
    {
        get
        {
            if (Error is { } error) return error;
            if (UseAllColumns) return "All columns";
            var count = Result?.Length ?? 0;
            return count == 1 ? "1 column selected" : $"{count} columns selected";
        }
    }

    /// <summary>
    /// <c>["*"]</c> when "all columns" is chosen and every column can be compared; with "all columns" and some
    /// unusable columns, the explicit list of the usable ones (the "*" shortcut would include them); otherwise the
    /// selected columns. Null while <see cref="Error"/> is set.
    /// </summary>
    public string[]? Result
    {
        get
        {
            if (Error is not null) return null;
            if (UseAllColumns)
                return HasExcludedColumns ? Columns.Where(c => c.IsKeyable).Select(c => c.Name).ToArray() : ["*"];
            return Columns.Where(c => c.IsKeyable && c.IsSelected).Select(c => c.Name).ToArray();
        }
    }

    /// <summary>Types the engine has no usable equality for (see <see cref="KeyResolver.IsKeyable"/>).</summary>
    public static bool IsKeyable(ColumnInfo column, DbKind kind) => KeyResolver.IsKeyable(column, kind);

    private void Refresh()
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(CanUse));
        OnPropertyChanged(nameof(UseTip));
        OnPropertyChanged(nameof(CounterText));
        OnPropertyChanged(nameof(Result));
    }
}
