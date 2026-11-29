using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// The signature card shown while typing the arguments of a call: <see cref="Head"/>, then the <see cref="Parameters"/> separated
/// by commas with the one at <see cref="Current"/> stressed, then <see cref="Tail"/> (the closing parenthesis and the result).
/// </summary>
/// <param name="Current">Index of the argument the caret is in; may be past the last parameter (a variadic call).</param>
/// <param name="Summary">A one-line description under the signature; null when there is none.</param>
public sealed record SignatureHint(string Head, IReadOnlyList<string> Parameters, string Tail, int Current, string? Summary);

/// <summary>
/// Which call the caret is in and which argument it is on, from the text alone: strings, comments and quoted names are skipped,
/// nested calls and parentheses count. The signature comes from the built-in notes (<see cref="SqlFunctionDocs"/>) or from the
/// user's routines already loaded; a call to an unknown function shows nothing.
/// </summary>
public static class SqlSignatureHelp
{
    /// <summary>The call the caret is in: the function name (and its schema when written), the argument index, the '(' offset.</summary>
    public sealed record Call(string? Schema, string Name, int Argument, int OpenParen);

    // Words followed by a parenthesis that are not a call.
    private static readonly HashSet<string> NotCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "IN", "VALUES", "INTO", "OVER", "AS", "EXISTS", "ANY", "ALL", "SOME", "ON", "USING", "AND", "OR", "NOT", "SELECT", "FROM",
        "WHERE", "JOIN", "TABLE", "KEY", "REFERENCES", "CHECK", "UNIQUE", "WITH", "RETURNS", "PARTITION", "BY", "FILTER", "WITHIN",
        "GROUP", "WHEN", "THEN", "ELSE", "CASE", "IS", "LIKE", "BETWEEN", "INDEX", "PRIMARY", "FOREIGN", "DEFAULT",
    };

    /// <summary>The innermost call around the caret, or null when the caret is in no call (or in a comment).</summary>
    public static Call? CallAt(string text, int caret, DbKind kind)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var (start, _) = SqlCompletion.StatementRange(text, caret, kind);
        var before = text[start..caret];
        var tokens = SqlLexer.Tokenize(before + "\0", SqlLexOptions.For(kind));
        // The sentinel swallowed: the caret is in a string (an argument: fine) or in a comment (nothing to show).
        var open = !(tokens.Count > 0 && tokens[^1] is { Kind: SqlTokenKind.Other } last && last.Start == before.Length);
        if (open && (tokens.Count == 0 || tokens[^1].Kind != SqlTokenKind.Quoted)) return null;
        if (!open) tokens.RemoveAt(tokens.Count - 1);

        var frames = new Stack<(string? Schema, string? Name, int Commas, int Open)>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind != SqlTokenKind.Other) continue;
            var c = before[t.Start];
            if (c == '(')
            {
                var (schema, name) = NameBefore(tokens, i, before);
                frames.Push((schema, name, 0, start + t.Start));
            }
            else if (c == ')' && frames.Count > 0) frames.Pop();
            else if (c == ',' && frames.Count > 0)
            {
                var f = frames.Pop();
                frames.Push(f with { Commas = f.Commas + 1 });
            }
        }
        // round((a + b|: the grouping parenthesis is not a call, the enclosing call is.
        foreach (var f in frames)
            if (f.Name is not null) return new Call(f.Schema, f.Name, f.Commas, f.Open);
        return null;
    }

    private static (string? Schema, string? Name) NameBefore(List<SqlToken> tokens, int paren, string s)
    {
        if (paren == 0) return (null, null);
        var t = tokens[paren - 1];
        // A name right before the parenthesis (no space needed, but "round (" is a call too).
        if (t.Kind is not (SqlTokenKind.Word or SqlTokenKind.Quoted)) return (null, null);
        var raw = s[t.Start..t.End];
        if (t.Kind == SqlTokenKind.Quoted && raw[0] == '\'') return (null, null);
        if (t.Kind == SqlTokenKind.Word && NotCalls.Contains(raw)) return (null, null);
        var name = Unquote(raw);
        string? schema = null;
        if (paren >= 3 && tokens[paren - 2] is { Kind: SqlTokenKind.Other } dot && s[dot.Start] == '.'
            && tokens[paren - 3].Kind is SqlTokenKind.Word or SqlTokenKind.Quoted)
            schema = Unquote(s[tokens[paren - 3].Start..tokens[paren - 3].End]);
        return (schema, name);
    }

    private static string Unquote(string raw) =>
        raw.Length >= 2 && raw[0] is '"' or '[' or '`' ? raw[1..^1] : raw;

    /// <summary>The card for the call around the caret; null when there is no call or its function is unknown.</summary>
    public static SignatureHint? At(string text, int caret, ICompletionSchema? schema, DbKind kind)
    {
        if (CallAt(text, caret, kind) is not { } call) return null;
        var routines = (schema?.Routines ?? []).Where(r =>
            string.Equals(r.Ref.Name, call.Name, StringComparison.OrdinalIgnoreCase)
            && (call.Schema is null || string.Equals(r.Ref.Schema, call.Schema, StringComparison.OrdinalIgnoreCase))).ToList();
        if (routines.Count > 0)
        {
            // Of several overloads, the first that has room for the argument the caret is on.
            var r = routines.FirstOrDefault(x => Split(x.Signature ?? "").Count > call.Argument) ?? routines[0];
            var tail = ")" + (r.ReturnType is { Length: > 0 } result ? " → " + result : "");
            var summary = routines.Count > 1 ? $"{routines.Count} overloads" : null;
            return new SignatureHint(r.Ref.Name + "(", Split(r.Signature ?? ""), tail, call.Argument, summary);
        }
        if (call.Schema is null && SqlFunctionDocs.Describe(call.Name, kind) is { } doc) return FromDoc(doc, call.Argument);
        return null;
    }

    /// <summary>Reads a built-in note: <c>NAME(a, b) → type</c> on the first line, the summary on the second.</summary>
    internal static SignatureHint? FromDoc(string doc, int current)
    {
        var lines = doc.Split('\n', 2);
        var line = lines[0];
        var open = line.IndexOf('(');
        if (open < 0) return null;
        var close = Matching(line, open);
        if (close < 0) return null;
        return new SignatureHint(line[..(open + 1)], Split(line[(open + 1)..close]), line[close..], current,
            lines.Length > 1 ? lines[1] : null);
    }

    private static int Matching(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>Splits a parameter list at its top-level commas: <c>numeric(10, 2)</c> stays one parameter.</summary>
    public static IReadOnlyList<string> Split(string list)
    {
        var parts = new List<string>();
        var depth = 0;
        var from = 0;
        for (var i = 0; i < list.Length; i++)
        {
            var c = list[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(list[from..i].Trim());
                from = i + 1;
            }
        }
        var rest = list[from..].Trim();
        if (rest.Length > 0 || parts.Count > 0) parts.Add(rest);
        return parts;
    }
}
