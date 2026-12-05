namespace DbExplorer.Core.Documents;

/// <param name="Types">DynamoDB type codes in first-seen order.</param>
public sealed record SampledAttribute(string Name, IReadOnlyList<string> Types, int Present, bool IsKey, int Percent);

/// <param name="More">The table had more items than the sample read.</param>
/// <param name="Truncated">The attribute names were cut at <see cref="DocumentAttributeSample.MaxAttributes"/>.</param>
public sealed record AttributeSample(
    string Table, int ItemCount, bool More, IReadOnlyList<SampledAttribute> Attributes, bool Truncated = false);

/// <summary>What the attributes of a few items look like. A sample, never a schema: nothing here reads the table.</summary>
public static class DocumentAttributeSample
{
    /// <summary>Items read by one sample: one ordinary page, so the cost is that of any read.</summary>
    public const int Limit = 50;

    /// <summary>A pathological set of items cannot grow the list without bound.</summary>
    public const int MaxAttributes = 500;

    /// <param name="keys">Key attribute names (from the description); they sort first.</param>
    public static AttributeSample Build(string table, IReadOnlyList<DocumentItem> items, bool more, IReadOnlyCollection<string>? keys = null)
    {
        var order = new List<string>();
        var types = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var present = new Dictionary<string, int>(StringComparer.Ordinal);
        var truncated = false;
        foreach (var item in items)
        {
            foreach (var (name, value) in item.Attributes)
            {
                if (!types.TryGetValue(name, out var list))
                {
                    if (order.Count >= MaxAttributes)
                    {
                        truncated = true;
                        continue;
                    }
                    order.Add(name);
                    types[name] = list = [];
                    present[name] = 0;
                }
                present[name]++;
                var label = DocumentValueFormat.TypeLabel(value);
                if (!list.Contains(label)) list.Add(label);
            }
        }

        var keySet = keys is null ? [] : new HashSet<string>(keys, StringComparer.Ordinal);
        var attributes = order
            .Select((name, i) => (name, i))
            .OrderByDescending(x => keySet.Contains(x.name))
            .ThenByDescending(x => present[x.name])
            .ThenBy(x => x.i)
            .Select(x => new SampledAttribute(x.name, types[x.name], present[x.name], keySet.Contains(x.name),
                (int)(present[x.name] * 100L / items.Count)))
            .ToList();
        return new AttributeSample(table, items.Count, more, attributes, truncated);
    }
}
