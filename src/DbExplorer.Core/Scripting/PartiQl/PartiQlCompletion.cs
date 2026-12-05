namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>What PartiQL completion may offer: only what is already cached, never fetched while typing.</summary>
public interface IPartiQlSchema
{
    IReadOnlyList<string> Tables { get; }

    /// <summary>Index names of the table, or null when its description is not cached.</summary>
    IReadOnlyList<string>? IndexesOf(string table);

    /// <summary>Key attribute names of the table (or of one of its indexes), or null when not cached.</summary>
    IReadOnlyList<string>? KeyAttributesOf(string table, string? index);
}

/// <summary>
/// PartiQL autocomplete as a pure function of the text, the caret and the cached schema (no network, no describe).
/// Only the statement under the caret is looked at. Nothing is offered inside a string or a comment. Names are always
/// inserted quoted; a quote the user already typed is replaced, not doubled.
/// </summary>
public static class PartiQlCompletion
{
    private static readonly HashSet<string> ExpressionWords = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "WHERE", "AND", "OR", "BY", "NOT" };

    public static IReadOnlyList<CompletionItem> Complete(string text, int caret, IPartiQlSchema? schema, int max = 200)
    {
        try { return CompleteCore(text, caret, schema, max); }
        catch (Exception) { return []; }
    }

    private static IReadOnlyList<CompletionItem> CompleteCore(string text, int caret, IPartiQlSchema? schema, int max)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var statement = PartiQlSplitter.Split(text).LastOrDefault(s => s.Start <= caret);
        if (statement is not null && caret > statement.End && !TrailingGapIsPartOf(text, statement.End, caret)) statement = null;
        var start = statement?.Start ?? caret;
        var statementText = statement?.Text ?? "";

        var prefixText = text[start..caret];
        var lex = PartiQlLexer.Lex(prefixText);
        if (lex.OpenComment) return [];
        var tokens = lex.Tokens;

        var lastEnd = tokens.Count > 0 ? tokens[^1].End : 0;
        if (InLineComment(prefixText, lastEnd)) return [];

        // The token being typed, if any: an open quoted name or a word touching the caret.
        var replaceStart = caret;
        var typed = "";
        var quoted = false;
        if (tokens.Count > 0)
        {
            var last = tokens[^1];
            if (last.Kind == PartiQlTokenKind.String && last.Unterminated) return [];
            if (last.Kind == PartiQlTokenKind.QuotedName && last.Unterminated)
            {
                quoted = true;
                replaceStart = start + last.Start;
                typed = prefixText[(last.Start + 1)..last.End].Replace("\"\"", "\"");
                tokens.RemoveAt(tokens.Count - 1);
            }
            else if (last.Kind == PartiQlTokenKind.Word && last.End == prefixText.Length)
            {
                replaceStart = start + last.Start;
                typed = prefixText[last.Start..last.End];
                tokens.RemoveAt(tokens.Count - 1);
            }
        }

        var replaceLength = caret - replaceStart;
        // An auto-closed quote right after the caret belongs to the name being replaced.
        if (quoted && caret < text.Length && text[caret] == '"') replaceLength++;

        var names = new List<(string Name, CompletionKind Kind, string? Detail)>();
        var wantsWords = true;
        PartiQlToken? prev = tokens.Count > 0 ? tokens[^1] : null;

        if (prev is { Kind: PartiQlTokenKind.Word } p && IsFrom(p, prefixText))
        {
            wantsWords = false;
            if (schema is not null)
                foreach (var t in schema.Tables) names.Add((t, CompletionKind.Table, null));
        }
        else if (prev is { Kind: PartiQlTokenKind.Other } dot && prefixText[dot.Start] == '.'
                 && tokens.Count >= 3 && IsFrom(tokens[^3], prefixText) && NameOf(tokens[^2], prefixText) is { } table)
        {
            wantsWords = false;
            if (schema?.IndexesOf(table) is { } indexes)
                foreach (var i in indexes) names.Add((i, CompletionKind.Table, "index"));
        }
        else if (prev is { } q && (q.Kind == PartiQlTokenKind.Word
                     ? ExpressionWords.Contains(prefixText[q.Start..q.End])
                     : q.Kind == PartiQlTokenKind.Other && prefixText[q.Start] is ',' or '(' or '='))
        {
            // Key attributes only when the table is cached; the FROM may come after the caret.
            if (schema is not null && PartiQlScanDetector.SourceOf(statementText) is { } source
                && schema.KeyAttributesOf(source.Table, source.Index) is { } keys)
                foreach (var k in keys) names.Add((k, CompletionKind.Column, "key"));
        }

        var result = new List<CompletionItem>();
        bool Matches(string s) => s.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

        foreach (var (name, kind, detail) in names)
        {
            if (!Matches(name)) continue;
            result.Add(new CompletionItem(Quote(name), name, kind, detail, replaceStart, replaceLength, name));
            if (result.Count >= max) return result;
        }

        if (wantsWords && !quoted)
        {
            foreach (var f in PartiQlVocabulary.Functions)
            {
                if (!Matches(f)) continue;
                result.Add(new CompletionItem(f, f, CompletionKind.Function, null, replaceStart, replaceLength));
                if (result.Count >= max) return result;
            }
            foreach (var k in PartiQlVocabulary.Keywords)
            {
                if (!Matches(k)) continue;
                result.Add(new CompletionItem(k, k, CompletionKind.Keyword, null, replaceStart, replaceLength));
                if (result.Count >= max) return result;
            }
        }
        return result;
    }


    /// <summary>The gap after a statement belongs to it unless it holds a <c>;</c> or a blank line (comments in it are tolerated) (a new statement starts there).</summary>
    private static bool TrailingGapIsPartOf(string text, int from, int to)
    {
        var newlines = 0;
        for (var i = from; i < to; i++)
        {
            var c = text[i];
            if (c == '\n') newlines++;
            else if (c == ';') return false;
        }
        return newlines < 2;
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static bool IsFrom(PartiQlToken t, string text) =>
        t.Kind == PartiQlTokenKind.Word && text[t.Start..t.End].Equals("FROM", StringComparison.OrdinalIgnoreCase);

    /// <summary>The unquoted name of a word or closed quoted-name token.</summary>
    private static string? NameOf(PartiQlToken t, string text)
    {
        if (t.Kind == PartiQlTokenKind.Word) return text[t.Start..t.End];
        if (t.Kind == PartiQlTokenKind.QuotedName && !t.Unterminated) return text[(t.Start + 1)..(t.End - 1)].Replace("\"\"", "\"");
        return null;
    }

    /// <summary>True when the text after the last token ends inside a <c>--</c> comment.</summary>
    private static bool InLineComment(string text, int gapStart)
    {
        var i = gapStart;
        while (i < text.Length)
        {
            if (text[i] == '-' && i + 1 < text.Length && text[i + 1] == '-')
            {
                while (i < text.Length && text[i] != '\n' && text[i] != '\r') i++;
                if (i >= text.Length) return true;
            }
            else i++;
        }
        return false;
    }
}
