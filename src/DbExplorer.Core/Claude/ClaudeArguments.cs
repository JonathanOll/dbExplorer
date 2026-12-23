using System.Text.Json;

namespace DbExplorer.Core.Claude;

/// <summary>The arguments of one call, taken as hostile: unknown names, wrong types and out-of-range values are refused.</summary>
internal sealed class ClaudeArguments
{
    private readonly IReadOnlyDictionary<string, JsonElement> _values;

    private readonly JsonElement _known;

    public ClaudeArguments(IReadOnlyDictionary<string, JsonElement> values, ClaudeToolDefinition tool)
        : this(values, Properties(tool)) { }

    private ClaudeArguments(IReadOnlyDictionary<string, JsonElement> values, JsonElement known)
    {
        _values = values;
        _known = known;
        if (values.Keys.FirstOrDefault(k => !known.TryGetProperty(k, out _)) is { } unknown)
            throw new ClaudeRefusedException($"Unknown argument '{unknown}'.");
    }

    private static JsonElement Properties(ClaudeToolDefinition tool)
    {
        using var schema = JsonDocument.Parse(tool.InputSchema);
        return schema.RootElement.GetProperty("properties").Clone();
    }

    /// <summary>A required list of 1 to <paramref name="maxItems"/> objects, each checked like the call itself.</summary>
    public IReadOnlyList<ClaudeArguments> Objects(string name, int maxItems)
    {
        if (!_values.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
            throw new ClaudeRefusedException($"The argument '{name}' is required.");
        if (value.ValueKind != JsonValueKind.Array) throw new ClaudeRefusedException($"The argument '{name}' must be a list.");
        var count = value.GetArrayLength();
        if (count == 0 || count > maxItems) throw new ClaudeRefusedException($"The argument '{name}' takes 1 to {maxItems} items.");

        var known = _known.GetProperty(name).GetProperty("items").GetProperty("properties");
        return value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object
            // A repeated name keeps its last value, as for the arguments of the call.
            ? new ClaudeArguments(item.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value), known)
            : throw new ClaudeRefusedException($"Each item of '{name}' must be an object.")).ToList();
    }

    /// <summary>A structured argument, for its own parser; null when it is not given.</summary>
    public JsonElement? Raw(string name) => _values.TryGetValue(name, out var value) ? value : null;

    public string Required(string name, int maxLength = 500) =>
        Optional(name, maxLength) is { Length: > 0 } value ? value : throw new ClaudeRefusedException($"The argument '{name}' is required.");

    public string? Optional(string name, int maxLength = 500)
    {
        if (!_values.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ClaudeRefusedException($"The argument '{name}' must be a text.");
        var text = value.GetString()!;
        return text.Length <= maxLength ? text : throw new ClaudeRefusedException($"The argument '{name}' is too long.");
    }

    public int Number(string name, int fallback, int min, int max)
    {
        if (!_values.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new ClaudeRefusedException($"The argument '{name}' must be a whole number.");
        return Math.Clamp(number, min, max);
    }
}
