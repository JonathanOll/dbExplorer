namespace DbExplorer.Core.Model;

/// <summary>Reference to a table or view. <see cref="Schema"/> is null for engines without schemas (SQLite).</summary>
public record TableRef(string? Schema, string Name)
{
    public override string ToString() => Schema is null ? Name : $"{Schema}.{Name}";
}

/// <param name="Comment">The column's comment (PostgreSQL COMMENT ON, SQL Server MS_Description, MySQL COMMENT); null when none.</param>
public record ColumnInfo(string Name, string DataType, Type ClrType, bool Nullable, bool IsPrimaryKey, int Ordinal, string? Comment = null);

public record ForeignKeyInfo(
    string Name,
    IReadOnlyList<string> Columns,
    TableRef RefTable,
    IReadOnlyList<string> RefColumns);

public record IndexInfo(string Name, bool Unique, IReadOnlyList<string> Columns);

/// <param name="Comment">The table's or view's comment; null when none (and always on SQLite, which has no comments).</param>
public record TableInfo(
    TableRef Ref,
    bool IsView,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ForeignKeyInfo> ForeignKeys,
    IReadOnlyList<IndexInfo> Indexes,
    string? Comment = null);
