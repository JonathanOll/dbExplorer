using System.Text;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

// The user's functions (in expressions) and procedures (after EXEC / CALL), from the routines already loaded for the session.
public static partial class SqlCompletion
{
    /// <summary>The word that runs a procedure: EXEC / EXECUTE on SQL Server, CALL on PostgreSQL and MySQL. SQLite has none.</summary>
    private static bool IsProcedureCall(SqlToken t, Func<SqlToken, string> word, DbKind kind)
    {
        if (t.Kind != SqlTokenKind.Word) return false;
        var w = word(t);
        return kind switch
        {
            DbKind.SqlServer => w.Equals("EXEC", StringComparison.OrdinalIgnoreCase) || w.Equals("EXECUTE", StringComparison.OrdinalIgnoreCase),
            DbKind.Postgres or DbKind.MySql => w.Equals("CALL", StringComparison.OrdinalIgnoreCase),
            DbKind.Sqlite => false,
            _ => throw DbKinds.NotRelational(kind),
        };
    }

    /// <param name="inSchema">Only the functions of this schema, written bare (the user typed <c>schema.</c>); null for all.</param>
    private static void AddFunctions(List<Cand> cands, IReadOnlyList<RoutineInfo> routines, DbKind kind, bool force, int group, string? inSchema)
    {
        foreach (var overloads in Overloads(routines, RoutineKind.Function, inSchema))
        {
            var r = overloads[0];
            // SQL Server only finds a scalar function by its two-part name; a table-valued one is fine either way.
            var name = inSchema is not null ? Fmt(r.Ref.Name, kind, force)
                : kind == DbKind.SqlServer && r.Ref.Schema is { } schema ? Fmt(schema, kind, force) + "." + Fmt(r.Ref.Name, kind, force)
                : RoutineName(r, kind, force);
            cands.Add(new Cand(name + "(", r.Ref.Name, CompletionKind.Function, Shorten(r.ReturnType ?? "function", 28), r.Ref.Name,
                group, 0, Doc: () => RoutineDoc(overloads)));
        }
    }

    private static void AddProcedures(List<Cand> cands, IReadOnlyList<RoutineInfo> routines, DbKind kind, bool force, string? inSchema)
    {
        foreach (var overloads in Overloads(routines, RoutineKind.Procedure, inSchema))
        {
            var r = overloads[0];
            var name = inSchema is not null ? Fmt(r.Ref.Name, kind, force) : RoutineName(r, kind, force);
            // T-SQL passes a procedure's arguments without parentheses: EXEC dbo.purge @days = 30.
            var text = kind == DbKind.SqlServer ? name : name + "(";
            cands.Add(new Cand(text, r.Ref.Name, CompletionKind.Function, "procedure", r.Ref.Name, 0, 0, Doc: () => RoutineDoc(overloads)));
        }
    }

    /// <summary>One entry per name (PostgreSQL overloads share it), in the order the routines were loaded.</summary>
    private static List<List<RoutineInfo>> Overloads(IReadOnlyList<RoutineInfo> routines, RoutineKind kind, string? inSchema)
    {
        var groups = new Dictionary<(string?, string), List<RoutineInfo>>();
        var ordered = new List<List<RoutineInfo>>();
        foreach (var r in routines)
        {
            if (r.Kind != kind) continue;
            if (inSchema is not null && !string.Equals(r.Ref.Schema, inSchema, StringComparison.OrdinalIgnoreCase)) continue;
            var key = (r.Ref.Schema?.ToLowerInvariant(), r.Ref.Name.ToLowerInvariant());
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = [];
                ordered.Add(list);
            }
            list.Add(r);
        }
        return ordered;
    }

    // Bare in the default schema, qualified elsewhere (as a table in a FROM).
    private static string RoutineName(RoutineInfo r, DbKind kind, bool force)
    {
        var schema = r.Ref.Schema;
        var plain = schema is null || string.Equals(schema, DefaultSchema(kind), StringComparison.OrdinalIgnoreCase);
        return plain ? Fmt(r.Ref.Name, kind, force) : Fmt(schema!, kind, force) + "." + Fmt(r.Ref.Name, kind, force);
    }

    /// <summary>The signature of a routine as the detail pane and the signature card show it: <c>name(args) → result</c>.</summary>
    internal static string RoutineSignature(RoutineInfo r) =>
        $"{r.Ref}({r.Signature})" + (r.ReturnType is { Length: > 0 } result ? " → " + result : "");

    private static string RoutineDoc(List<RoutineInfo> overloads)
    {
        var first = overloads[0];
        var sb = new StringBuilder();
        sb.Append(RoutineSignature(first)).Append('\n');
        sb.Append(first.Kind == RoutineKind.Procedure ? "procedure" : "function");
        if (overloads.Count > 1) sb.Append($" · {overloads.Count} overloads");
        foreach (var other in overloads.Skip(1).Take(5)) sb.Append('\n').Append(RoutineSignature(other));
        if (overloads.Count > 6) sb.Append($"\n+{overloads.Count - 6} more");
        return sb.ToString();
    }
}
