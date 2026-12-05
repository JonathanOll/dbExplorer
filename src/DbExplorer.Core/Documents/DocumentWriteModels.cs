namespace DbExplorer.Core.Documents;

/// <summary>The primary key of one item: partition attribute first, then the sort attribute when the table has one.</summary>
public sealed record DocumentKey(IReadOnlyList<KeyValuePair<string, DocumentValue>> Attributes)
{
    /// <summary>Reads the key attributes of <paramref name="item"/>; throws <see cref="ArgumentException"/> naming a missing one.</summary>
    public static DocumentKey From(TableDescription table, DocumentItem item)
    {
        var ordered = table.Keys.OrderBy(k => k.Role == KeyRole.Partition ? 0 : 1).ToList();
        var attributes = new List<KeyValuePair<string, DocumentValue>>(ordered.Count);
        foreach (var key in ordered)
        {
            if (!item.TryGet(key.Name, out var value))
                throw new ArgumentException($"The item has no key attribute \"{key.Name}\".", nameof(item));
            attributes.Add(new(key.Name, value));
        }
        return new DocumentKey(attributes);
    }
}

/// <summary>One top-level attribute to set (or remove when <paramref name="NewValue"/> is null).</summary>
public sealed record AttributeChange(string Name, DocumentValue? NewValue);

/// <summary>What an attribute must still be when the write lands; null means the attribute must not exist.</summary>
public sealed record AttributeCheck(string Name, DocumentValue? Expected);

/// <summary>Replaces or creates one item. When <paramref name="MustNotExistKey"/> is set the put carries <c>attribute_not_exists(name)</c>: create, never replace.</summary>
public sealed record PutItemRequest(string Table, DocumentItem Item, string? MustNotExistKey);

/// <summary>Sets and removes top-level attributes; the condition always includes <c>attribute_exists(partition key)</c>.</summary>
public sealed record UpdateItemRequest(
    string Table, DocumentKey Key, IReadOnlyList<AttributeChange> Changes, IReadOnlyList<AttributeCheck> Expected);

/// <summary>Deletes one item; the condition is <c>attribute_exists(partition key)</c> so a missing item is reported, not ignored.</summary>
public sealed record DeleteItemRequest(string Table, DocumentKey Key);

public enum WriteOutcome { Done, ConditionFailed }

/// <summary>
/// <paramref name="Item"/> is the new item after an update (ALL_NEW), the stored item after a failed condition
/// (ALL_OLD, null when the item does not exist), null otherwise.
/// </summary>
public sealed record DocumentWriteResult(WriteOutcome Outcome, DocumentItem? Item, double? ConsumedCapacity);
