using System.Text;

namespace DbExplorer.Core.Documents;

public enum EditPlanKind { NoChange, Update, Create, Invalid }

public sealed record EditError(string Message);

/// <summary>
/// What Save would send. <paramref name="Set"/> and <paramref name="Removed"/> are attribute names for the change summary;
/// <see cref="Warnings"/> never block a save (the server is the judge).
/// </summary>
public sealed record EditPlan(
    EditPlanKind Kind,
    UpdateItemRequest? Update,
    PutItemRequest? Put,
    IReadOnlyList<string> Set,
    IReadOnlyList<string> Removed,
    IReadOnlyList<EditError> Errors,
    long ApproxBytes)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary><paramref name="KeyText"/> is <c>pk = "a", sk = 3</c>, for confirmations.</summary>
public sealed record DeletePlan(DeleteItemRequest? Request, IReadOnlyList<EditError> Errors, string KeyText);

/// <summary>
/// Turns an edited item into the narrowest write: top-level attributes only, a condition on the touched ones only.
/// Key attributes are never editable (a changed key is a different item).
/// </summary>
public static class DocumentEditPlanner
{
    public const string KeyChangeMessage = "Key attributes cannot be changed here: create a new item, then delete this one.";
    public const string EmptyKeyMessage = "A key value cannot be empty.";
    public const string OverLimitWarning = "This item is over the 400 KB limit: DynamoDB will refuse it.";
    private const long ItemLimit = 400 * 1024;

    public static EditPlan PlanEdit(TableDescription table, DocumentItem original, DocumentItem edited)
    {
        var bytes = ApproxSize(edited);
        var keyNames = table.Keys.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var key in table.Keys)
        {
            if (!original.TryGet(key.Name, out var before))
                return Invalid($"The item has no key attribute \"{key.Name}\".", bytes);
            if (!edited.TryGet(key.Name, out var after)
                || after.GetType() != before.GetType()
                || !DocumentValueComparer.Equal(before, after))
                return Invalid(KeyChangeMessage, bytes);
        }

        var changes = new List<AttributeChange>();
        var checks = new List<AttributeCheck>();
        var set = new List<string>();
        var removed = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in edited.Attributes)
        {
            if (keyNames.Contains(name) || !seen.Add(name)) continue;
            if (!original.TryGet(name, out var old))
            {
                changes.Add(new AttributeChange(name, value));
                checks.Add(new AttributeCheck(name, null));
                set.Add(name);
            }
            else if (!DocumentValueComparer.Equal(old, value))
            {
                changes.Add(new AttributeChange(name, value));
                checks.Add(new AttributeCheck(name, old));
                set.Add(name);
            }
        }
        foreach (var (name, old) in original.Attributes)
        {
            if (keyNames.Contains(name) || !seen.Add(name) || edited.TryGet(name, out _)) continue;
            changes.Add(new AttributeChange(name, null));
            checks.Add(new AttributeCheck(name, old));
            removed.Add(name);
        }

        var warnings = bytes > ItemLimit ? new[] { OverLimitWarning } : [];
        if (changes.Count == 0)
            return new EditPlan(EditPlanKind.NoChange, null, null, [], [], [], bytes) { Warnings = warnings };
        var request = new UpdateItemRequest(table.Name, DocumentKey.From(table, original), changes, checks);
        return new EditPlan(EditPlanKind.Update, request, null, set, removed, [], bytes) { Warnings = warnings };
    }

    public static EditPlan PlanCreate(TableDescription table, DocumentItem item)
    {
        var bytes = ApproxSize(item);
        var errors = new List<EditError>();
        foreach (var key in table.Keys)
        {
            if (!item.TryGet(key.Name, out var value))
            {
                errors.Add(new EditError($"The key attribute \"{key.Name}\" is missing."));
                continue;
            }
            var message = CheckKeyValue(key, value);
            if (message is not null) errors.Add(new EditError(message));
        }
        if (errors.Count > 0)
            return new EditPlan(EditPlanKind.Invalid, null, null, [], [], errors, bytes);

        var partition = table.Keys.First(k => k.Role == KeyRole.Partition).Name;
        var warnings = bytes > ItemLimit ? new[] { OverLimitWarning } : [];
        var set = item.Attributes.Select(a => a.Key).ToList();
        return new EditPlan(EditPlanKind.Create, null, new PutItemRequest(table.Name, item, partition), set, [], [], bytes)
        {
            Warnings = warnings,
        };
    }

    public static DeletePlan PlanDelete(TableDescription table, DocumentItem original)
    {
        try
        {
            var key = DocumentKey.From(table, original);
            return new DeletePlan(new DeleteItemRequest(table.Name, key), [], KeyText(key));
        }
        catch (ArgumentException e)
        {
            return new DeletePlan(null, [new EditError(e.Message)], "");
        }
    }

    private static string? CheckKeyValue(KeyAttribute key, DocumentValue value)
    {
        switch (key.Type)
        {
            case "S" when value is DocString s:
                return s.Text.Length == 0 ? EmptyKeyMessage : null;
            case "N" when value is DocNumber n:
                return DocumentNumbers.IsValid(n.Text) ? null : $"The key attribute \"{key.Name}\" is not a valid number.";
            case "B" when value is DocBinary b:
                return b.Bytes.Length == 0 ? EmptyKeyMessage : null;
            default:
                var expected = key.Type switch { "S" => "a string", "N" => "a number", _ => "binary" };
                return $"The key attribute \"{key.Name}\" must be {expected}.";
        }
    }

    private static EditPlan Invalid(string message, long bytes) =>
        new(EditPlanKind.Invalid, null, null, [], [], [new EditError(message)], bytes);

    private static string KeyText(DocumentKey key) =>
        string.Join(", ", key.Attributes.Select(a => $"{a.Key} = {KeyValueText(a.Value)}"));

    private static string KeyValueText(DocumentValue value) => value switch
    {
        DocString s => "\"" + s.Text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
        DocNumber n => n.Text,
        DocBinary b => "0x" + Convert.ToHexString(b.Bytes.AsSpan(0, Math.Min(b.Bytes.Length, 8))).ToLowerInvariant()
                       + (b.Bytes.Length > 8 ? "…" : ""),
        _ => "?",
    };

    /// <summary>The DynamoDB item size rule as an estimate for the size line.</summary>
    public static long ApproxSize(DocumentItem item) =>
        item.Attributes.Sum(a => (long)Encoding.UTF8.GetByteCount(a.Key) + ValueSize(a.Value));

    private static long ValueSize(DocumentValue value) => value switch
    {
        DocString s => Encoding.UTF8.GetByteCount(s.Text),
        DocNumber n => NumberSize(n.Text),
        DocBinary b => b.Bytes.Length,
        DocBool or DocNull => 1,
        DocList l => 3 + l.Items.Sum(i => 3 + ValueSize(i)),
        DocMap m => 3 + m.Entries.Sum(e => 3 + Encoding.UTF8.GetByteCount(e.Key) + ValueSize(e.Value)),
        DocStringSet ss => ss.Items.Sum(i => (long)Encoding.UTF8.GetByteCount(i)),
        DocNumberSet ns => ns.Items.Sum(NumberSize),
        DocBinarySet bs => bs.Items.Sum(i => (long)i.Length),
        _ => 0,
    };

    private static long NumberSize(string text)
    {
        var digits = text.Count(char.IsAsciiDigit);
        return (digits + 1) / 2 + 1;
    }
}
