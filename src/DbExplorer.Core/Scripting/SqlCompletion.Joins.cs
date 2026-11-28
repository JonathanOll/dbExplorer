using System.Text;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

// Joins from the foreign keys: after JOIN, the related tables first and whole "t AS x ON ..." items; after ON, the conditions.
public static partial class SqlCompletion
{
    private const int MaxJoinItems = 40;

    /// <summary>A foreign key of <paramref name="Child"/> that points at <paramref name="Parent"/>.</summary>
    private sealed record Relation(TableInfo Child, ForeignKeyInfo Key, TableInfo Parent);

    private static bool Refers(TableRef target, TableInfo t) =>
        string.Equals(target.Name, t.Ref.Name, StringComparison.OrdinalIgnoreCase)
        && (target.Schema is null || t.Ref.Schema is null || string.Equals(target.Schema, t.Ref.Schema, StringComparison.OrdinalIgnoreCase));

    /// <summary>The foreign keys between two tables, either way (a self reference once).</summary>
    private static IEnumerable<Relation> Relations(TableInfo a, TableInfo b)
    {
        foreach (var fk in a.ForeignKeys)
            if (Refers(fk.RefTable, b)) yield return new Relation(a, fk, b);
        if (ReferenceEquals(a, b)) yield break;
        foreach (var fk in b.ForeignKeys)
            if (Refers(fk.RefTable, a)) yield return new Relation(b, fk, a);
    }

    /// <summary><c>x.customer_id = o.id</c>: the side <paramref name="first"/> written first.</summary>
    private static string Condition(Relation r, TableInfo first, string firstName, string otherName, DbKind kind)
    {
        var firstIsChild = ReferenceEquals(r.Child, first);
        var firstColumns = firstIsChild ? r.Key.Columns : r.Key.RefColumns;
        var otherColumns = firstIsChild ? r.Key.RefColumns : r.Key.Columns;
        var sb = new StringBuilder();
        for (var i = 0; i < Math.Min(firstColumns.Count, otherColumns.Count); i++)
        {
            if (i > 0) sb.Append(" AND ");
            sb.Append(firstName).Append('.').Append(Fmt(firstColumns[i], kind, false))
              .Append(" = ").Append(otherName).Append('.').Append(Fmt(otherColumns[i], kind, false));
        }
        return sb.ToString();
    }

    private static string RelationDoc(Relation r) =>
        $"{r.Key.Name}: {r.Child.Ref}({string.Join(", ", r.Key.Columns)}) → {r.Parent.Ref}({string.Join(", ", r.Key.RefColumns)})";

    /// <summary>After JOIN: a whole join per foreign key between a schema table and a table already in the statement.</summary>
    private static void JoinItems(List<Cand> cands, Sources src, List<Use> earlier, List<Use> all, bool force, HashSet<TableInfo> related)
    {
        var kind = src.Kind;
        var present = Resolve(src, earlier);
        if (present.Count == 0) return;
        var taken = new HashSet<string>(all.Select(u => u.Alias ?? u.Name), StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var t in src.Tables)
        {
            if (t.IsView) continue;
            foreach (var (info, name, _) in present)
            {
                foreach (var r in Relations(t, info))
                {
                    related.Add(t);
                    if (added >= MaxJoinItems) continue;
                    var alias = AliasFor(t.Ref.Name, taken);
                    var condition = Condition(r, t, alias, Fmt(name, kind, false), kind);
                    var text = $"{ObjectText(t, kind, force)} AS {alias} ON {condition}";
                    var relation = r;
                    cands.Add(new Cand(text, text, CompletionKind.Join, "foreign key", t.Ref.Name, 0, added, JoinBoost,
                        () => $"JOIN {text}\n{RelationDoc(relation)}"));
                    added++;
                }
            }
        }
    }

    /// <summary>After <c>JOIN t ON</c>: the conditions of the foreign keys between t and the tables joined before it.</summary>
    private static void OnConditions(List<Cand> cands, Sources src, List<Use> uses, int onPos)
    {
        var kind = src.Kind;
        var joined = uses.LastOrDefault(u => u.Pos < onPos);
        if (joined is null || src.Find(joined.Schema, joined.Name) is not { } table) return;
        var joinedName = Fmt(joined.Alias ?? joined.Name, kind, false);
        var tie = 0;
        foreach (var (info, name, _) in Resolve(src, uses.Where(u => u.Pos < joined.Pos).ToList()))
            foreach (var r in Relations(table, info))
            {
                var condition = Condition(r, table, joinedName, Fmt(name, kind, false), kind);
                var relation = r;
                cands.Add(new Cand(condition, condition, CompletionKind.Join, "foreign key", condition, -1, tie++,
                    Doc: () => $"ON {condition}\n{RelationDoc(relation)}"));
            }
    }

    /// <summary>A short alias from the initials of the name's words (order_items: oi), made unique in the statement.</summary>
    internal static string AliasFor(string name, HashSet<string> taken)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!char.IsLetter(c)) continue;
            var p = i > 0 ? name[i - 1] : ' ';
            if (i == 0 || !char.IsLetterOrDigit(p) || (char.IsUpper(c) && char.IsLower(p))) sb.Append(char.ToLowerInvariant(c));
        }
        var stem = sb.Length == 0 ? "t" : sb.ToString();
        var alias = stem;
        for (var n = 2; taken.Contains(alias) || SqlCompletionVocabulary.Reserved.Contains(alias); n++) alias = stem + n;
        taken.Add(alias);
        return alias;
    }
}
