using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// What the name at a point of the script stands for: a table or view, a column (through its alias, its table, or the only
/// table of the statement that has it), an alias, a CTE, a built-in function or a routine of the schema. Pure: reads only the
/// text, the loaded schema and the routines already read; keywords, literals and comments give null.
/// Reads the statement under the point the way the completion does (<see cref="SqlCompletion"/>), with the same limits.
/// </summary>
public static class SqlNameResolver
{
    /// <param name="routines">The procedures and functions already read for the connection; null when they were not.</param>
    public static SqlSymbol? ResolveAt(
        string text, int offset, ICompletionSchema? schema, DbKind kind, IReadOnlyList<RoutineInfo>? routines = null) =>
        SqlCompletion.ResolveSymbol(text, offset, schema, kind, routines);
}
