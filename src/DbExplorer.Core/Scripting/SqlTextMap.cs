using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// The tokens of one editor text, for what the editor highlights around the caret: the bracket that matches the one at the
/// caret and the other occurrences of the identifier under it. Built once per text (the lexer of the database kind, so
/// brackets and words in strings and comments are never taken); the queries are cheap.
/// </summary>
public sealed class SqlTextMap
{
    private readonly string _text;
    private readonly List<SqlToken> _tokens;
    private readonly HashSet<string> _keywords;

    private SqlTextMap(string text, DbKind kind)
    {
        _text = text;
        _tokens = SqlLexer.Tokenize(text, SqlLexOptions.For(kind));
        _keywords = KeywordsOf(kind);
    }

    public static SqlTextMap Build(string text, DbKind kind) => new(text ?? "", kind);

    /// <summary>
    /// The offsets of the bracket next to the caret and of its partner, opener first. The bracket after the caret is tried
    /// first, then the one before. Null when the caret touches no bracket or the bracket has no partner.
    /// </summary>
    public (int Open, int Close)? MatchingBracket(int caret)
    {
        var at = BracketTokenAt(caret);
        if (at < 0) at = BracketTokenAt(caret - 1);
        if (at < 0) return null;

        var c = _text[_tokens[at].Start];
        var (open, close) = c is '(' or ')' ? ('(', ')') : ('[', ']');
        var forward = c == open;
        var depth = 0;
        for (var i = at; forward ? i < _tokens.Count : i >= 0; i += forward ? 1 : -1)
        {
            if (_tokens[i].Kind != SqlTokenKind.Other) continue;
            var t = _text[_tokens[i].Start];
            if (t == open) depth += forward ? 1 : -1;
            else if (t == close) depth += forward ? -1 : 1;
            else continue;
            if (depth == 0)
                return forward ? (_tokens[at].Start, _tokens[i].Start) : (_tokens[i].Start, _tokens[at].Start);
        }
        return null;
    }

    // The index of the bracket token that starts at the offset, or -1.
    private int BracketTokenAt(int offset)
    {
        if (offset < 0 || offset >= _text.Length || _text[offset] is not ('(' or ')' or '[' or ']')) return -1;
        var i = IndexAt(offset);
        return i >= 0 && _tokens[i].Kind == SqlTokenKind.Other && _tokens[i].Start == offset ? i : -1;
    }

    /// <summary>
    /// Every place the identifier under the caret appears (as a whole word, ignoring case, with its <c>@</c> prefix when it
    /// is a variable), the one under the caret included. Empty when the caret is not on an identifier, the word is a keyword,
    /// it appears only once, or it appears more than <paramref name="max"/> times (then highlighting would be noise).
    /// </summary>
    public IReadOnlyList<(int Start, int End)> Occurrences(int caret, int max = 200)
    {
        var at = WordTokenTouching(caret);
        if (at < 0) return [];
        var key = KeyOf(at);
        if (_keywords.Contains(key.TrimStart('@'))) return [];

        var found = new List<(int Start, int End)>();
        for (var i = 0; i < _tokens.Count; i++)
        {
            if (_tokens[i].Kind != SqlTokenKind.Word || _tokens[i].End - _tokens[i].Start != _tokens[at].End - _tokens[at].Start) continue;
            if (!string.Equals(KeyOf(i), key, StringComparison.OrdinalIgnoreCase)) continue;
            if (found.Count == max) return [];
            found.Add((StartWithPrefix(i), _tokens[i].End));
        }
        return found.Count < 2 ? [] : found;
    }

    private int WordTokenTouching(int caret)
    {
        foreach (var offset in (ReadOnlySpan<int>)[caret, caret - 1])
        {
            if (offset < 0 || offset >= _text.Length) continue;
            var i = IndexAt(offset);
            if (i >= 0 && _tokens[i].Kind == SqlTokenKind.Word && _tokens[i].Start <= offset && offset < _tokens[i].End) return i;
        }
        return -1;
    }

    // "@id" and "id" are different names: the '@' (or '@@') right before a word belongs to it.
    private int StartWithPrefix(int i)
    {
        var s = _tokens[i].Start;
        while (s > 0 && _text[s - 1] == '@') s--;
        return s;
    }

    private string KeyOf(int i) => _text[StartWithPrefix(i).._tokens[i].End];

    // The last token that starts at or before the offset.
    private int IndexAt(int offset)
    {
        int lo = 0, hi = _tokens.Count - 1, best = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (_tokens[mid].Start <= offset) { best = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return best;
    }

    private static readonly Dictionary<DbKind, HashSet<string>> s_keywords = new();

    private static HashSet<string> KeywordsOf(DbKind kind)
    {
        lock (s_keywords)
        {
            if (s_keywords.TryGetValue(kind, out var set)) return set;
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.UnionWith(SqlCompletionVocabulary.Reserved);
            set.UnionWith(SqlCompletionVocabulary.StatementKeywords(kind).SelectMany(k => k.Split(' ')));
            set.UnionWith(SqlCompletionVocabulary.Keywords(kind).SelectMany(k => k.Split(' ')));
            return s_keywords[kind] = set;
        }
    }
}
