using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>A DROP, TRUNCATE, ALTER or DELETE keyword, at <paramref name="Offset"/> in the text that was scanned.</summary>
public sealed record DestructiveWord(string Verb, int Offset);

/// <summary>
/// The words a confirmation must name, wherever they are: it looks at lexer tokens, so comments, strings and quoted
/// identifiers do not count. Lexical: dynamic SQL is not followed. Naming one too many is the safe side.
/// </summary>
public static class DestructiveStatements
{
    private static readonly string[] Verbs = ["DELETE", "TRUNCATE", "ALTER", "DROP"];

    // After these the word is a referential action, a permission or a trigger event.
    private static readonly HashSet<string> NotAStatementAfter = new(StringComparer.OrdinalIgnoreCase)
        { "ON", "GRANT", "DENY", "REVOKE", "FOR", "OF", "AFTER", "INSTEAD", "BEFORE" };

    /// <summary>The destructive words of one statement, in order.</summary>
    public static IReadOnlyList<DestructiveWord> Find(string sql, DbKind kind) =>
        // Where the text can be read in several ways, the reading that finds the most wins.
        SqlLexOptions.Readings(kind).Select(reading => Find(sql, reading)).MaxBy(found => found.Count) ?? [];

    /// <summary>"2 DELETE, 1 DROP" over all the statements; null when there is none.</summary>
    public static string? Summary(IEnumerable<string> statements, DbKind kind)
    {
        var found = statements.SelectMany(s => Find(s, kind)).ToList();
        if (found.Count == 0) return null;
        return string.Join(", ", Verbs.Select(v => (Verb: v, Count: found.Count(f => f.Verb == v)))
            .Where(c => c.Count > 0).Select(c => $"{c.Count} {c.Verb}"));
    }

    private static List<DestructiveWord> Find(string sql, SqlLexOptions reading)
    {
        var found = new List<DestructiveWord>();
        var previous = "";
        foreach (var token in SqlLexer.Tokenize(sql, reading))
        {
            var text = sql.Substring(token.Start, token.End - token.Start);
            if (token.Kind == SqlTokenKind.Executable && text.Length > 3)
            {
                // MySQL runs what "/*! ... */" holds.
                found.AddRange(Find(text[3..].Replace("*/", "  "), reading).Select(f => f with { Offset = f.Offset + token.Start + 3 }));
            }
            else if (token.Kind == SqlTokenKind.Word && Verbs.FirstOrDefault(v => v.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } verb
                     && !NotAStatementAfter.Contains(previous) && !(verb == "DELETE" && previous == ","))
            {
                found.Add(new DestructiveWord(verb, token.Start));
            }
            previous = text;
        }
        return found;
    }
}
