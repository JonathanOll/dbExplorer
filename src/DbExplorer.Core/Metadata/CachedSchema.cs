using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Metadata;

/// <summary>
/// The names of a connection's tables, views and columns as cached by the last connect, in the shape the completion and name
/// resolution read. The tables are placeholders: no column type (empty text), not nullable, no keys, foreign keys, indexes or
/// comments. Never give them to anything that needs the real schema (table editor, Claude, MCP).
/// </summary>
public sealed class CachedSchema : ICompletionSchema
{
    private readonly IReadOnlyDictionary<string, int>? _usage;

    private CachedSchema(IReadOnlyList<TableInfo> tables, IReadOnlyDictionary<string, int>? usage)
    {
        Tables = tables;
        _usage = usage;
    }

    public IReadOnlyList<TableInfo> Tables { get; }

    public bool IsFromCache => true;

    public int UsageOf(TableRef table) => _usage?.GetValueOrDefault(table.Name) ?? 0;

    /// <param name="usage">Recent use count per table name (case-insensitive keys), as for <see cref="TableListSchema"/>.</param>
    public static CachedSchema From(IReadOnlyList<CachedTable> cached, IReadOnlyDictionary<string, int>? usage = null) =>
        new(cached.Select(t => new TableInfo(
            t.Ref, t.IsView,
            t.Columns.Select((name, i) => new ColumnInfo(name, "", typeof(object), false, false, i)).ToList(),
            [], [])).ToList(), usage);
}
