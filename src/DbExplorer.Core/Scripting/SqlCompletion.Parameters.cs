using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>After a parameter's sigil (<c>@</c>, <c>:</c>), the list offers the parameters already written in the script.</summary>
public static partial class SqlCompletion
{
    /// <summary>
    /// The character before the word at <paramref name="ws"/> starts a parameter of <paramref name="kind"/>: <c>@</c> on SQL
    /// Server and SQLite (on MySQL it is a user variable), <c>:</c> on PostgreSQL, MySQL and SQLite, but not the second colon
    /// of a <c>::</c> cast nor one glued to a name (a slice <c>a[1:n]</c>, a label).
    /// </summary>
    private static bool IsParameterSigil(string before, int ws, DbKind kind)
    {
        if (ws <= 0) return false;
        var c = before[ws - 1];
        var previous = ws >= 2 ? before[ws - 2] : '\0';
        return c switch
        {
            '@' => kind is DbKind.SqlServer or DbKind.Sqlite && previous != '@',
            ':' => kind is DbKind.Postgres or DbKind.MySql or DbKind.Sqlite && previous != ':' && !IsIdentChar(previous) && previous != ']',
            _ => false,
        };
    }

    /// <param name="sigilAt">Offset in the script of the sigil being completed: the replaced range starts there.</param>
    private static IReadOnlyList<CompletionItem> ParameterItems(string text, int sigilAt, int caret, string prefix, DbKind kind, int max)
    {
        var sigil = text[sigilAt];
        var cands = new List<Cand>();
        foreach (var p in ScriptParameters.Find(text, kind, includeDeclared: true))
        {
            if (p.Name[0] != sigil) continue;
            // The word being typed is found too: it is offered only when it is also written somewhere else.
            if (p.Occurrences.All(o => o.Start == sigilAt)) continue;
            var detail = p.Occurrences.Count == 1 ? "parameter" : $"parameter · {p.Occurrences.Count} uses";
            cands.Add(new Cand(p.Name, p.Name, CompletionKind.Parameter, detail, p.Name[1..], 0, cands.Count));
        }
        return Rank(cands, prefix, sigilAt, caret - sigilAt, max, objectsFirst: false);
    }
}
