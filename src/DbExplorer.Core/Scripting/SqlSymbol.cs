using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>What a name of the script stands for (<see cref="SqlNameResolver"/>).</summary>
public enum SqlSymbolKind { Table, View, Column, Alias, Cte, Function, Routine }

/// <summary>
/// A resolved name of the script: what the hover card shows and where go to definition leads.
/// </summary>
/// <param name="Start">Offset in the script of the name itself (with its quotes): the Ctrl+hover underline.</param>
/// <param name="Length">Length of the name in the script.</param>
/// <param name="Name">The name as the database knows it (unquoted).</param>
/// <param name="Table">The table or view (or the CTE / derived table as a table of its own) the name is, belongs to or aliases.</param>
/// <param name="Column">The column, for <see cref="SqlSymbolKind.Column"/>.</param>
/// <param name="Routine">The user procedure or function, for <see cref="SqlSymbolKind.Routine"/>.</param>
/// <param name="Declaration">Offset in the script where an alias, a CTE or a column of a CTE / derived table is declared; null for schema objects (and for columns that come from a star).</param>
/// <param name="IsVirtual">The table is a CTE or a derived table of the statement, not a schema object.</param>
public sealed record SqlSymbol(
    SqlSymbolKind Kind, int Start, int Length, string Name,
    TableInfo? Table = null, ColumnInfo? Column = null, RoutineInfo? Routine = null,
    int? Declaration = null, bool IsVirtual = false)
{
    /// <summary>A built-in function's signature line (<c>COALESCE(value, value, …)</c>); null when it is not documented.</summary>
    public string? Signature { get; init; }

    /// <summary>A built-in function's one-line description; null when it is not documented.</summary>
    public string? Doc { get; init; }
}
