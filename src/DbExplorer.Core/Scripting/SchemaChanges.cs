using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>Tells the statements after which the loaded schema is out of date (the completion reloads it).</summary>
public static class SchemaChanges
{
    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase) { "CREATE", "ALTER", "DROP", "RENAME" };

    /// <summary>True for CREATE, ALTER, DROP, RENAME, SQL Server's sp_rename and SELECT ... INTO (which creates a table there).</summary>
    public static bool Changes(string sql, DbKind kind)
    {
        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(kind));
        string Word(int i) => sql[tokens[i].Start..tokens[i].End];
        var first = tokens.FindIndex(t => t.Kind == SqlTokenKind.Word);
        if (first < 0) return false;
        var verb = Word(first);
        if (Verbs.Contains(verb)) return true;
        if (kind != DbKind.SqlServer) return false;
        if (verb.Equals("EXEC", StringComparison.OrdinalIgnoreCase) || verb.Equals("EXECUTE", StringComparison.OrdinalIgnoreCase))
            return first + 1 < tokens.Count && tokens[first + 1].Kind == SqlTokenKind.Word
                   && Word(first + 1).EndsWith("sp_rename", StringComparison.OrdinalIgnoreCase);
        if (verb.Equals("SP_RENAME", StringComparison.OrdinalIgnoreCase)) return true;
        return verb.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
               && tokens.Any(t => t.Kind == SqlTokenKind.Word && sql[t.Start..t.End].Equals("INTO", StringComparison.OrdinalIgnoreCase));
    }
}
