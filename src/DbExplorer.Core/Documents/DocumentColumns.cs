namespace DbExplorer.Core.Documents;

/// <summary>
/// The grid columns of a document table. Items have no schema, so the columns are discovered page after page and
/// never removed until <see cref="Reset"/>: a column that vanished on page 2 would make the grid jump.
/// </summary>
public sealed class DocumentColumns
{
    // Attribute names are free text: ordinal, case sensitive.
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];

    /// <summary>Key attributes first (partition, then sort), then every other attribute in first-seen order.</summary>
    public IReadOnlyList<string> Names => _names;

    public void Reset(IReadOnlyList<KeyAttribute> keySchema)
    {
        _seen.Clear();
        _names.Clear();
        foreach (var key in keySchema.Where(k => k.Role == KeyRole.Partition)) Take(key.Name);
        foreach (var key in keySchema.Where(k => k.Role == KeyRole.Sort)) Take(key.Name);
    }

    public void Add(IEnumerable<DocumentItem> items)
    {
        foreach (var item in items)
        foreach (var attribute in item.Attributes)
            Take(attribute.Key);
    }

    private void Take(string name)
    {
        if (_seen.Add(name)) _names.Add(name);
    }
}
