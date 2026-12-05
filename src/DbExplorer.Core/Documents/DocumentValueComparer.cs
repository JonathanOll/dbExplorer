namespace DbExplorer.Core.Documents;

/// <summary>
/// Structural equality of document values: the records compare lists and binary by reference, so "did the user change
/// this attribute" needs its own rule. Numbers compare by text on purpose ("1" and "1.0" differ): the editor shows the
/// text it got, so any difference is the user's and the server decides on numeric equivalence. DynamoDB nests at most
/// 32 levels, so plain recursion is bounded.
/// </summary>
public static class DocumentValueComparer
{
    public static bool Equal(DocumentValue? a, DocumentValue? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        switch (a)
        {
            case DocString s when b is DocString t: return string.Equals(s.Text, t.Text, StringComparison.Ordinal);
            case DocNumber n when b is DocNumber m: return string.Equals(n.Text.Trim(), m.Text.Trim(), StringComparison.Ordinal);
            case DocBinary x when b is DocBinary y: return x.Bytes.AsSpan().SequenceEqual(y.Bytes);
            case DocBool p when b is DocBool q: return p.Value == q.Value;
            case DocNull when b is DocNull: return true;
            case DocList l when b is DocList k:
                if (l.Items.Count != k.Items.Count) return false;
                for (var i = 0; i < l.Items.Count; i++)
                    if (!Equal(l.Items[i], k.Items[i])) return false;
                return true;
            case DocMap u when b is DocMap v: return MapsEqual(u, v);
            case DocStringSet ss when b is DocStringSet tt: return SetEqual(ss.Items, tt.Items);
            case DocNumberSet ns when b is DocNumberSet ms:
                return SetEqual(ns.Items.Select(i => i.Trim()).ToList(), ms.Items.Select(i => i.Trim()).ToList());
            case DocBinarySet bs when b is DocBinarySet cs:
                return SetEqual(bs.Items.Select(Convert.ToBase64String).ToList(), cs.Items.Select(Convert.ToBase64String).ToList());
            default: return false;
        }
    }

    private static bool MapsEqual(DocMap a, DocMap b)
    {
        if (a.Entries.Count != b.Entries.Count) return false;
        var other = new Dictionary<string, DocumentValue>(b.Entries.Count, StringComparer.Ordinal);
        foreach (var e in b.Entries) other[e.Key] = e.Value;
        if (other.Count != b.Entries.Count) return false;
        foreach (var e in a.Entries)
            if (!other.TryGetValue(e.Key, out var v) || !Equal(e.Value, v)) return false;
        return true;
    }

    private static bool SetEqual(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count) return false;
        return new HashSet<string>(a, StringComparer.Ordinal).SetEquals(b);
    }
}
