namespace DbExplorer.Core.Documents;

/// <summary>One item: its attributes in the order the engine returned them.</summary>
public sealed record DocumentItem(IReadOnlyList<KeyValuePair<string, DocumentValue>> Attributes)
{
    /// <summary>Attribute names are free text: the match is ordinal and case sensitive.</summary>
    public bool TryGet(string name, out DocumentValue value)
    {
        foreach (var attribute in Attributes)
        {
            if (!string.Equals(attribute.Key, name, StringComparison.Ordinal)) continue;
            value = attribute.Value;
            return true;
        }
        value = null!;
        return false;
    }
}
