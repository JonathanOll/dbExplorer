namespace DbExplorer.Core.Scripting.PartiQl;

public enum PartiQlRefusal { None, NotSelect, MultipleStatements, Unterminated, Empty }

/// <param name="Refusal">Short English reason, null when allowed. The runner words the final message.</param>
public sealed record PartiQlVerdict(bool Allowed, string? Refusal, PartiQlRefusal Reason);

/// <summary>
/// Read-only check of one PartiQL statement: a single SELECT (or EXISTS(SELECT ...)) with no write verb anywhere outside
/// strings, quoted names and comments. Lexical only: a safety net against accidents, not a security boundary
/// (the IAM policy is the boundary).
/// </summary>
public static class PartiQlGuard
{
    private static readonly string[] WriteVerbs =
        ["INSERT", "UPDATE", "DELETE", "REPLACE", "UPSERT", "REMOVE", "SET", "VALUE", "VALUES"];

    public static PartiQlVerdict Check(string statementText)
    {
        statementText ??= "";
        if (statementText.Contains('\0')) return Refuse(PartiQlRefusal.NotSelect, "The text contains a NUL character.");

        var lex = PartiQlLexer.Lex(statementText);
        var tokens = lex.Tokens;
        if (lex.OpenComment || tokens.Any(t => t.Unterminated))
            return Refuse(PartiQlRefusal.Unterminated, "A string, quoted name or comment is not closed.");
        if (tokens.Count == 0 || tokens.All(t => t.Kind == PartiQlTokenKind.Semicolon))
            return Refuse(PartiQlRefusal.Empty, "The statement is empty.");

        // One trailing semicolon is fine; anything significant after a semicolon is a second statement.
        var semi = tokens.FindIndex(t => t.Kind == PartiQlTokenKind.Semicolon);
        if (semi >= 0 && tokens.Skip(semi + 1).Any(t => t.Kind != PartiQlTokenKind.Semicolon))
            return Refuse(PartiQlRefusal.MultipleStatements, "Only one statement can run at a time.");

        foreach (var t in tokens)
        {
            if (t.Kind != PartiQlTokenKind.Word) continue;
            var word = statementText.Substring(t.Start, t.End - t.Start);
            foreach (var verb in WriteVerbs)
                if (string.Equals(word, verb, StringComparison.OrdinalIgnoreCase))
                    return Refuse(PartiQlRefusal.NotSelect,
                        $"'{verb}' is a write keyword. Only SELECT runs here; quote an attribute that has this name, e.g. \"{word}\".");
        }

        var select = IsWord(statementText, tokens, 0, "SELECT");
        var exists = IsWord(statementText, tokens, 0, "EXISTS") && tokens.Count > 2
            && tokens[1].Kind == PartiQlTokenKind.Other && statementText[tokens[1].Start] == '('
            && IsWord(statementText, tokens, 2, "SELECT");
        if (!select && !exists) return Refuse(PartiQlRefusal.NotSelect, "Only SELECT statements can run.");

        return new PartiQlVerdict(true, null, PartiQlRefusal.None);
    }

    /// <summary>
    /// The kind of a statement from its first significant token only (comments skipped, case-insensitive). <c>EXISTS(SELECT</c> is a
    /// select; <c>REPLACE</c>, <c>UPSERT</c>, an unterminated text and anything else is <see cref="PartiQlStatementKind.Unsupported"/>.
    /// A safety use treats everything that is not <c>Select</c> as a write.
    /// </summary>
    public static PartiQlStatementKind Classify(string statementText)
    {
        var text = statementText ?? "";
        var lex = PartiQlLexer.Lex(text);
        var tokens = lex.Tokens;
        if (lex.OpenComment || tokens.Any(t => t.Unterminated) || tokens.Count == 0) return PartiQlStatementKind.Unsupported;
        if (IsWord(text, tokens, 0, "SELECT")) return PartiQlStatementKind.Select;
        if (IsWord(text, tokens, 0, "EXISTS") && tokens.Count > 2 && tokens[1].Kind == PartiQlTokenKind.Other
            && text[tokens[1].Start] == '(' && IsWord(text, tokens, 2, "SELECT"))
            return PartiQlStatementKind.Select;
        if (IsWord(text, tokens, 0, "INSERT")) return PartiQlStatementKind.Insert;
        if (IsWord(text, tokens, 0, "UPDATE")) return PartiQlStatementKind.Update;
        if (IsWord(text, tokens, 0, "DELETE")) return PartiQlStatementKind.Delete;
        return PartiQlStatementKind.Unsupported;
    }

    private static bool IsWord(string text, List<PartiQlToken> tokens, int index, string word) =>
        index < tokens.Count && tokens[index].Kind == PartiQlTokenKind.Word
        && string.Equals(text.Substring(tokens[index].Start, tokens[index].End - tokens[index].Start), word, StringComparison.OrdinalIgnoreCase);

    private static PartiQlVerdict Refuse(PartiQlRefusal reason, string text) => new(false, text, reason);
}
