using System.Text;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

// The detail pane of the list: built only for the items that are shown (at most MaxItems), never for the whole schema.
public static partial class SqlCompletion
{
    private static string ColumnDoc(TableInfo table, ColumnInfo c)
    {
        var sb = new StringBuilder();
        sb.Append(table.Ref).Append('.').Append(c.Name).Append('\n');
        // No type text means the type is unknown (names read from the cache): nullability is unknown too.
        if (c.DataType.Length > 0) sb.Append(c.DataType).Append(" · ").Append(c.Nullable ? "nullable" : "not null");
        if (c.Comment is { Length: > 0 } comment) sb.Append('\n').Append(comment);
        if (c.IsPrimaryKey) sb.Append("\nprimary key");
        foreach (var fk in table.ForeignKeys)
        {
            var at = IndexOf(fk.Columns, c.Name);
            if (at >= 0 && at < fk.RefColumns.Count) sb.Append("\nreferences ").Append(fk.RefTable).Append('.').Append(fk.RefColumns[at]);
        }
        return sb.ToString().TrimEnd('\n');
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (var i = 0; i < names.Count; i++)
            if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static string TableDoc(TableInfo t, Sources src, string? what = null)
    {
        var sb = new StringBuilder();
        sb.Append(t.Ref).Append('\n');
        sb.Append(what ?? (t.IsView ? "view" : "table")).Append(" · ").Append(t.Columns.Count == 1 ? "1 column" : $"{t.Columns.Count} columns");
        if (t.Comment is { Length: > 0 } comment) sb.Append('\n').Append(comment);
        if (t.Columns.Count > 0)
        {
            sb.Append('\n').Append(string.Join(", ", t.Columns.Take(8).Select(c => c.Name)));
            if (t.Columns.Count > 8) sb.Append(", …");
        }
        var pk = t.Columns.Where(c => c.IsPrimaryKey).Select(c => c.Name).ToList();
        if (pk.Count > 0) sb.Append("\nprimary key (").Append(string.Join(", ", pk)).Append(')');
        foreach (var fk in t.ForeignKeys.Take(4))
            sb.Append('\n').Append(string.Join(", ", fk.Columns)).Append(" → ").Append(fk.RefTable);
        if (t.ForeignKeys.Count > 4) sb.Append($"\n+{t.ForeignKeys.Count - 4} more foreign keys");
        return sb.ToString();
    }

    private static string SchemaDoc(string schema, IReadOnlyList<TableInfo> tables)
    {
        var count = tables.Count(t => string.Equals(t.Ref.Schema, schema, StringComparison.OrdinalIgnoreCase));
        return $"{schema}\nschema · {(count == 1 ? "1 table or view" : $"{count} tables and views")}";
    }

    private static string AliasDoc(string alias, TableInfo t) =>
        $"{alias}\nalias of {t.Ref} · {(t.Columns.Count == 1 ? "1 column" : $"{t.Columns.Count} columns")}";
}
