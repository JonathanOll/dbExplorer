using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// Where the selected text appears again, for Ctrl+F3 and Ctrl+Shift+L. Case is ignored. A selected whole identifier is
/// matched as a word through the lexer (<see cref="SqlTextMap"/>: not inside strings or comments); a keyword, or anything
/// else that is selected, is matched as plain text.
/// </summary>
public static class TextOccurrences
{
    /// <summary>The occurrences of <c>text[start..end]</c>, in text order, that range itself included; empty for an empty range.</summary>
    public static IReadOnlyList<(int Start, int End)> Find(string text, int start, int end, DbKind kind)
    {
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);
        if (end == start) return [];
        var needle = text[start..end];
        if (IsWholeWord(text, start, end))
        {
            var lexed = SqlTextMap.Build(text, kind).Occurrences(start, int.MaxValue);
            if (lexed.Contains((start, end))) return lexed;
            return Scan(text, needle, wholeWord: true);
        }
        return Scan(text, needle, wholeWord: false);
    }

    /// <summary>Whether the range is a whole identifier: word characters only, no word character right before or after it.</summary>
    public static bool IsWholeWord(string text, int start, int end) =>
        end > start && Enumerable.Range(start, end - start).All(i => IsWordChar(text[i]))
        && (start == 0 || !IsWordChar(text[start - 1])) && (end >= text.Length || !IsWordChar(text[end]));

    private static List<(int Start, int End)> Scan(string text, string needle, bool wholeWord)
    {
        var found = new List<(int, int)>();
        for (var i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase); i >= 0;
             i = i + 1 > text.Length ? -1 : text.IndexOf(needle, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (wholeWord && !IsWholeWord(text, i, i + needle.Length)) continue;
            if (found.Count > 0 && i < found[^1].Item2) continue;   // never overlapping: "aaa" holds "aa" once
            found.Add((i, i + needle.Length));
        }
        return found;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '@' or '#' or '$';
}
