using System.Text;
using System.Text.RegularExpressions;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>Where a snippet makes sense: at the start of a statement, inside an expression, or after a table of a FROM.</summary>
public enum SnippetPlace { Statement, Expression, AfterTable }

/// <param name="Trigger">What is typed to find it ("sel").</param>
/// <param name="Title">A short description for the list.</param>
/// <param name="Template">The text with tab stops: <c>${1:table}</c> is the first field, the same number again repeats it, <c>${0}</c> is where the caret ends.</param>
public sealed record SqlSnippet(string Trigger, string Title, string Template, SnippetPlace Place);

/// <summary>A piece of a parsed snippet template.</summary>
public abstract record SnippetPart
{
    public sealed record Text(string Value) : SnippetPart;

    /// <summary>A tab stop; a later field with the same index mirrors the first one.</summary>
    public sealed record Field(int Index, string Placeholder) : SnippetPart;

    public sealed record Caret : SnippetPart;
}

/// <summary>The code snippets of the completion list, per engine where the syntax differs (TOP or LIMIT).</summary>
public static class SqlSnippets
{
    private static readonly Regex FieldPattern = new(@"\$\{(\d+)(?::([^}]*))?\}", RegexOptions.Compiled);

    private static readonly SqlSnippet[] Common =
    [
        new("sel", "SELECT … FROM", "SELECT ${1:*}\nFROM ${2:table}${0}", SnippetPlace.Statement),
        new("selw", "SELECT … FROM … WHERE", "SELECT ${1:*}\nFROM ${2:table}\nWHERE ${3:condition}${0}", SnippetPlace.Statement),
        new("ins", "INSERT INTO … VALUES", "INSERT INTO ${1:table} (${2:columns})\nVALUES (${3:values})${0}", SnippetPlace.Statement),
        new("upd", "UPDATE … SET … WHERE", "UPDATE ${1:table}\nSET ${2:column} = ${3:value}\nWHERE ${4:condition}${0}", SnippetPlace.Statement),
        new("del", "DELETE FROM … WHERE", "DELETE FROM ${1:table}\nWHERE ${2:condition}${0}", SnippetPlace.Statement),
        new("cte", "WITH … AS (SELECT …)", "WITH ${1:name} AS (\n    SELECT ${2:*}\n    FROM ${3:table}\n)\nSELECT *\nFROM ${1:name}${0}", SnippetPlace.Statement),
        new("join", "JOIN … ON …", "JOIN ${1:table} ON ${2:condition}${0}", SnippetPlace.AfterTable),
        new("case", "CASE WHEN … THEN … ELSE … END", "CASE WHEN ${1:condition} THEN ${2:value} ELSE ${3:other} END${0}", SnippetPlace.Expression),
        new("exists", "EXISTS (SELECT 1 FROM … WHERE …)", "EXISTS (SELECT 1 FROM ${1:table} WHERE ${2:condition})${0}", SnippetPlace.Expression),
    ];

    private static readonly SqlSnippet Top =
        new("top", "SELECT TOP (n) … FROM", "SELECT TOP (${1:100}) ${2:*}\nFROM ${3:table}${0}", SnippetPlace.Statement);

    private static readonly SqlSnippet Limit =
        new("limit", "SELECT … FROM … LIMIT n", "SELECT ${1:*}\nFROM ${2:table}\nLIMIT ${3:100}${0}", SnippetPlace.Statement);

    private static readonly SqlSnippet[] SqlServerSet = [.. Common, Top];
    private static readonly SqlSnippet[] LimitSet = [.. Common, Limit];

    public static IReadOnlyList<SqlSnippet> For(DbKind kind) => kind == DbKind.SqlServer ? SqlServerSet : LimitSet;

    /// <summary>The template as text, fields and the final caret, in order.</summary>
    public static IReadOnlyList<SnippetPart> Parse(string template)
    {
        var parts = new List<SnippetPart>();
        var at = 0;
        foreach (Match m in FieldPattern.Matches(template))
        {
            if (m.Index > at) parts.Add(new SnippetPart.Text(template[at..m.Index]));
            var index = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            parts.Add(index == 0 ? new SnippetPart.Caret() : new SnippetPart.Field(index, m.Groups[2].Value));
            at = m.Index + m.Length;
        }
        if (at < template.Length) parts.Add(new SnippetPart.Text(template[at..]));
        return parts;
    }

    /// <summary>What the snippet inserts when every field keeps its placeholder.</summary>
    public static string Preview(string template)
    {
        var sb = new StringBuilder();
        foreach (var part in Parse(template))
            if (part is SnippetPart.Text t) sb.Append(t.Value);
            else if (part is SnippetPart.Field f) sb.Append(f.Placeholder);
        return sb.ToString();
    }
}
