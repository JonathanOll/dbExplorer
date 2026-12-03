using System.Text.RegularExpressions;

namespace DbExplorer.Core.Documents;

/// <summary>A filter as the filter bar edits it. <paramref name="Type"/> is <c>S</c>, <c>N</c> or <c>BOOL</c>.</summary>
public sealed record DocumentFilterSpec(string Name, FilterOp Op, string? Value, string Type);

/// <summary>The sort condition as typed: text, never typed values, because that is what is edited and saved.</summary>
public sealed record DocumentSortSpec(SortOp Op, string Text, string? Text2);

/// <summary>What the filter bar holds. A blank <paramref name="PartitionText"/> means Scan.</summary>
public sealed record DocumentQuerySpec(
    string? Index, string PartitionText, DocumentSortSpec? Sort, IReadOnlyList<DocumentFilterSpec> Filters);

/// <summary>
/// <paramref name="Field"/> is <c>Index</c>, <c>Partition</c>, <c>Sort</c>, <c>Sort2</c> or <c>Filter{n}</c>, with n the
/// 0-based position in <see cref="DocumentQuerySpec.Filters"/>.
/// </summary>
public sealed record DocumentQueryError(string Field, string Message);

/// <summary><paramref name="FirstRequest"/> is null when <paramref name="Errors"/> is not empty.</summary>
public sealed record DocumentReadPlan(
    DocumentMode Mode,
    string ModeText,
    IReadOnlyList<KeyAttribute> KeySchema,
    DocumentPageRequest? FirstRequest,
    IReadOnlyList<DocumentQueryError> Errors);

/// <summary>
/// Turns the filter bar text into a typed first page request, or into inline field errors. Everything the server
/// would answer with a ValidationException is checked here, so a typo never costs a round trip.
/// </summary>
public static class DocumentQueryPlanner
{
    // [0-9] and \z, not \d and $: \d matches other scripts' digits and $ matches before a trailing newline, and
    // DocumentValueFormat.ToJson throws on a DocNumber text that is not a plain number.
    private static readonly Regex NumberPattern = new(
        @"^-?[0-9]+(\.[0-9]+)?([eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant);

    public static DocumentReadPlan Plan(TableDescription table, DocumentQuerySpec spec, int limit = 100)
    {
        IReadOnlyList<KeyAttribute> schema = table.Keys;
        var index = string.IsNullOrEmpty(spec.Index) ? null : spec.Index;
        if (index != null)
        {
            var found = table.Indexes.FirstOrDefault(i => string.Equals(i.Name, index, StringComparison.Ordinal));
            if (found == null)
            {
                return new DocumentReadPlan(
                    DocumentMode.Scan, "Scan", schema, null,
                    [new DocumentQueryError("Index", $"The index \"{index}\" was not found on this table.")]);
            }
            schema = found.Keys;
        }

        var partitionKey = schema.FirstOrDefault(k => k.Role == KeyRole.Partition);
        var sortKey = schema.FirstOrDefault(k => k.Role == KeyRole.Sort);
        var isQuery = !string.IsNullOrWhiteSpace(spec.PartitionText);
        var mode = isQuery ? DocumentMode.Query : DocumentMode.Scan;
        var modeText = (isQuery, index) switch
        {
            (true, null) => $"Query on {partitionKey?.Name}",
            (true, _) => $"Query on index {index}",
            (false, null) => "Scan",
            (false, _) => $"Scan on index {index}",
        };

        var errors = new List<DocumentQueryError>();
        KeyCondition? keyCondition = null;
        if (isQuery && partitionKey != null)
        {
            var partition = ParseKey(partitionKey, spec.PartitionText, "Partition", errors);
            var sort = PlanSort(spec.Sort, sortKey, errors);
            if (partition != null && errors.Count == 0)
                keyCondition = new KeyCondition(partitionKey.Name, partition, sort);
        }
        else if (!isQuery && IsSet(spec.Sort))
        {
            errors.Add(new DocumentQueryError("Sort", "A sort condition needs a partition key value."));
        }

        var filters = new List<AttributeFilter>();
        for (var n = 0; n < spec.Filters.Count; n++)
        {
            var filter = PlanFilter(spec.Filters[n], n, isQuery, schema, errors);
            if (filter != null) filters.Add(filter);
        }

        if (errors.Count > 0) return new DocumentReadPlan(mode, modeText, schema, null, errors);

        var request = new DocumentPageRequest(table.Name, index, keyCondition, filters, null, limit);
        return new DocumentReadPlan(mode, modeText, schema, request, []);
    }

    /// <summary>The same request, starting at <paramref name="cursor"/> (null for the first page).</summary>
    public static DocumentPageRequest WithCursor(DocumentPageRequest request, DocumentCursor? cursor) =>
        request with { Cursor = cursor };

    // Whether a Scan should complain about the sort row: an operator left with empty boxes is ignored there. The upper box
    // counts only for Between: any other operator does not read it.
    private static bool IsSet(DocumentSortSpec? sort) =>
        sort != null
        && (!string.IsNullOrWhiteSpace(sort.Text) || (sort.Op == SortOp.Between && !string.IsNullOrWhiteSpace(sort.Text2)));

    // A null sort is "no condition" (no operator chosen); a chosen operator needs its value, or the key would be sent empty.
    private static SortCondition? PlanSort(DocumentSortSpec? sort, KeyAttribute? sortKey, List<DocumentQueryError> errors)
    {
        if (sort == null) return null;
        if (sortKey == null)
        {
            errors.Add(new DocumentQueryError("Sort", "This key has no sort key."));
            return null;
        }
        if (sort.Op == SortOp.BeginsWith && sortKey.Type == "N")
        {
            errors.Add(new DocumentQueryError("Sort", "begins_with works on text and binary keys."));
            return null;
        }

        DocumentValue? value = null;
        if (string.IsNullOrWhiteSpace(sort.Text))
            errors.Add(new DocumentQueryError("Sort", "Enter a value."));
        else
            value = ParseKey(sortKey, sort.Text, "Sort", errors);
        DocumentValue? value2 = null;
        if (sort.Op == SortOp.Between)
        {
            if (string.IsNullOrWhiteSpace(sort.Text2))
                errors.Add(new DocumentQueryError("Sort2", "Between needs two values."));
            else
                value2 = ParseKey(sortKey, sort.Text2, "Sort2", errors);
        }

        if (value == null || (sort.Op == SortOp.Between && value2 == null)) return null;
        return new SortCondition(sortKey.Name, sort.Op, value, value2);
    }

    private static DocumentValue? ParseKey(KeyAttribute key, string text, string field, List<DocumentQueryError> errors)
    {
        switch (key.Type)
        {
            case "N":
                if (NumberPattern.IsMatch(text)) return new DocNumber(text);
                errors.Add(new DocumentQueryError(field, $"\"{text}\" is not a number ({key.Name} is a number key)."));
                return null;
            case "B":
                var bytes = new byte[text.Length / 4 * 3 + 3];
                if (Convert.TryFromBase64String(text, bytes, out var written)) return new DocBinary(bytes[..written]);
                errors.Add(new DocumentQueryError(field, $"\"{text}\" is not valid base64 ({key.Name} is a binary key)."));
                return null;
            default:
                return new DocString(text);
        }
    }

    private static AttributeFilter? PlanFilter(
        DocumentFilterSpec filter, int n, bool isQuery, IReadOnlyList<KeyAttribute> schema, List<DocumentQueryError> errors)
    {
        var field = $"Filter{n}";
        if (string.IsNullOrWhiteSpace(filter.Name))
        {
            errors.Add(new DocumentQueryError(field, "Name the attribute."));
            return null;
        }
        // The key condition already constrains these attributes, and the engine refuses them in a filter expression.
        if (isQuery && schema.Any(k => string.Equals(k.Name, filter.Name, StringComparison.Ordinal)))
        {
            errors.Add(new DocumentQueryError(field, "Key attributes cannot be filtered in a Query: use the key condition."));
            return null;
        }
        if (filter.Op is FilterOp.Exists or FilterOp.NotExists) return new AttributeFilter(filter.Name, filter.Op, null);

        if (filter.Type is not ("S" or "N" or "BOOL"))
        {
            errors.Add(new DocumentQueryError(field, "The type must be S, N or BOOL."));
            return null;
        }
        if (string.IsNullOrEmpty(filter.Value))
        {
            errors.Add(new DocumentQueryError(field, "Enter a value."));
            return null;
        }
        if (filter.Op is FilterOp.Contains or FilterOp.BeginsWith && filter.Type != "S")
        {
            errors.Add(new DocumentQueryError(field, "contains and begins_with work on text."));
            return null;
        }

        var text = filter.Value;
        switch (filter.Type)
        {
            case "N":
                if (NumberPattern.IsMatch(text)) return new AttributeFilter(filter.Name, filter.Op, new DocNumber(text));
                errors.Add(new DocumentQueryError(field, $"\"{text}\" is not a number ({filter.Name} is a number)."));
                return null;
            case "BOOL":
                // The engine orders booleans only by equality: < and > on a BOOL is a ValidationException.
                if (filter.Op is FilterOp.Lt or FilterOp.Le or FilterOp.Gt or FilterOp.Ge)
                {
                    errors.Add(new DocumentQueryError(field, "true / false only compare with = or <>."));
                    return null;
                }
                if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
                    return new AttributeFilter(filter.Name, filter.Op, new DocBool(true));
                if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
                    return new AttributeFilter(filter.Name, filter.Op, new DocBool(false));
                errors.Add(new DocumentQueryError(field, $"\"{text}\" is not true or false."));
                return null;
            default:
                return new AttributeFilter(filter.Name, filter.Op, new DocString(text));
        }
    }
}
