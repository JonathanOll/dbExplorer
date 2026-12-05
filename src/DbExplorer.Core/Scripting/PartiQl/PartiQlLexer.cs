namespace DbExplorer.Core.Scripting.PartiQl;

internal enum PartiQlTokenKind
{
    /// <summary>Unquoted identifier or keyword (non-ASCII characters belong to a word).</summary>
    Word,
    /// <summary>Single-quoted string literal (never inspected for keywords).</summary>
    String,
    /// <summary>Double-quoted name (never inspected for keywords).</summary>
    QuotedName,
    /// <summary>A <c>?</c> placeholder.</summary>
    Parameter,
    Semicolon,
    /// <summary>Any other single significant character (digits, operators, brackets...).</summary>
    Other,
}

/// <param name="End">Exclusive end offset.</param>
/// <param name="Unterminated">A string or quoted name that runs to the end of the text.</param>
internal readonly record struct PartiQlToken(PartiQlTokenKind Kind, int Start, int End, bool Unterminated = false);

/// <param name="OpenComment">A <c>/*</c> comment that never closes (it hides the rest of the text).</param>
internal sealed record PartiQlLexResult(List<PartiQlToken> Tokens, bool OpenComment);

/// <summary>Splits PartiQL text into significant tokens; whitespace and comments are skipped. Strings and quoted names are opaque.</summary>
internal static class PartiQlLexer
{
    public static List<PartiQlToken> Tokenize(string text) => Lex(text).Tokens;

    public static PartiQlLexResult Lex(string text)
    {
        var tokens = new List<PartiQlToken>();
        var openComment = false;
        var i = 0;
        var n = text.Length;
        while (i < n)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '-' && i + 1 < n && text[i + 1] == '-')
            {
                // A line comment ends at \n or \r (a lone \r counts).
                while (i < n && text[i] != '\n' && text[i] != '\r') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0) { openComment = true; i = n; }
                else i = close + 2;
                continue;
            }

            if (c == '\'' || c == '"')
            {
                var start = i;
                i++;
                var closed = false;
                while (i < n)
                {
                    if (text[i] == c)
                    {
                        if (i + 1 < n && text[i + 1] == c) { i += 2; continue; }
                        i++;
                        closed = true;
                        break;
                    }
                    i++;
                }
                tokens.Add(new PartiQlToken(c == '\'' ? PartiQlTokenKind.String : PartiQlTokenKind.QuotedName, start, i, !closed));
                continue;
            }

            if (IsWordStart(c))
            {
                var start = i;
                while (i < n && IsWordPart(text[i])) i++;
                tokens.Add(new PartiQlToken(PartiQlTokenKind.Word, start, i));
                continue;
            }

            var kind = c switch
            {
                '?' => PartiQlTokenKind.Parameter,
                ';' => PartiQlTokenKind.Semicolon,
                _ => PartiQlTokenKind.Other,
            };
            tokens.Add(new PartiQlToken(kind, i, i + 1));
            i++;
        }
        return new PartiQlLexResult(tokens, openComment);
    }

    private static bool IsWordStart(char c) => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' || c > 0x7F;

    private static bool IsWordPart(char c) => IsWordStart(c) || c is >= '0' and <= '9';
}
