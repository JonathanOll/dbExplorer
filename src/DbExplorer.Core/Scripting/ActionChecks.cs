using System.Text.Json;
using System.Text.Json.Serialization;

namespace DbExplorer.Core.Scripting;

/// <summary>How a check compares; written snake_case in files and in the Claude tools.</summary>
[JsonConverter(typeof(CheckOperatorConverter))]
public enum CheckOperator { Equals, NotEquals, Greater, GreaterOrEqual, Less, LessOrEqual, IsNull, NotNull }

/// <summary>snake_case names for <see cref="CheckOperator"/>.</summary>
public sealed class CheckOperatorConverter() : JsonStringEnumConverter<CheckOperator>(JsonNamingPolicy.SnakeCaseLower, false);

public enum CheckValueKind { Text, Number, Bool }

/// <summary>A constant a column is compared with: its text, and whether it was written as a text, a number or a boolean.</summary>
[JsonConverter(typeof(CheckValueConverter))]
public sealed record CheckValue(string Text, CheckValueKind Kind);

/// <summary>Writes a <see cref="CheckValue"/> as the JSON scalar it came from.</summary>
public sealed class CheckValueConverter : JsonConverter<CheckValue>
{
    public override CheckValue Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var value = document.RootElement;
        return value.ValueKind switch
        {
            JsonValueKind.String => new CheckValue(value.GetString()!, CheckValueKind.Text),
            JsonValueKind.Number => new CheckValue(value.GetRawText(), CheckValueKind.Number),
            JsonValueKind.True or JsonValueKind.False => new CheckValue(value.GetRawText(), CheckValueKind.Bool),
            _ => throw new JsonException("A value is a text, a number or a boolean."),
        };
    }

    public override void Write(Utf8JsonWriter writer, CheckValue value, JsonSerializerOptions options)
    {
        if (value.Kind == CheckValueKind.Text) writer.WriteStringValue(value.Text);
        else writer.WriteRawValue(value.Text);
    }
}

/// <summary>One declarative rule on every row: a column against another column or a constant. No expression, no code.</summary>
public sealed record ActionCheck(
    string Column, CheckOperator Operator,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OtherColumn = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CheckValue? Value = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null)
{
    [JsonIgnore]
    public bool IsNullTest => Operator is CheckOperator.IsNull or CheckOperator.NotNull;

    /// <summary>The label, else the rule in words.</summary>
    public string Describe() => Label ?? $"{Column} {Words(Operator)}" + (IsNullTest ? ""
        : " " + (OtherColumn ?? (Value!.Kind == CheckValueKind.Text ? $"'{VisibleText.Clean(Value.Text, keepLines: false)}'" : Value.Text)));

    public static string Words(CheckOperator op) => op switch
    {
        CheckOperator.Equals => "=",
        CheckOperator.NotEquals => "≠",
        CheckOperator.Greater => ">",
        CheckOperator.GreaterOrEqual => "≥",
        CheckOperator.Less => "<",
        CheckOperator.LessOrEqual => "≤",
        CheckOperator.IsNull => "is NULL",
        _ => "is not NULL",
    };
}

/// <summary>How many rows the result should have.</summary>
public sealed record ExpectRows(CheckOperator Operator, long Value)
{
    public string Describe() => $"rows {ActionCheck.Words(Operator)} {Value}";
}

/// <summary>What an action verifies on its result. Compared by content, so an unchanged action stays unchanged.</summary>
public sealed record ActionChecks(IReadOnlyList<ActionCheck> Rules, ExpectRows? Rows = null)
{
    public const int MaxRules = 10;
    private const int MaxColumn = 128;
    private const int MaxValue = 200;
    private const int MaxLabel = 80;

    public static ActionChecks None { get; } = new([]);

    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>The same rules, through the checks of <see cref="Parse"/>: for those another process sent.</summary>
    public ActionChecks Validated() => Parse(JsonSerializer.SerializeToElement(Rules, Camel),
        Rows is null ? null : JsonSerializer.SerializeToElement(Rows, Camel)) ?? None;

    [JsonIgnore]
    public bool IsEmpty => Rules.Count == 0 && Rows is null;

    public bool Equals(ActionChecks? other) => other is not null && Rows == other.Rows && Rules.SequenceEqual(other.Rules);

    public override int GetHashCode() => HashCode.Combine(Rules.Count, Rows);

    public string Describe() => string.Join("\n",
        Rules.Select(r => r.Describe()).Concat(Rows is null ? [] : new[] { Rows.Describe() }));

    /// <summary>
    /// Reads rules from a file or a tool call, both hostile: unknown names, wrong types and incomplete rules are refused
    /// with a <see cref="FormatException"/>. <paramref name="otherColumn"/> is the name of that property there. Null when
    /// neither part is given (an empty list is given: it removes the rules).
    /// </summary>
    public static ActionChecks? Parse(JsonElement? checks, JsonElement? expectRows, string otherColumn = "otherColumn")
    {
        if (checks is { ValueKind: JsonValueKind.Null }) checks = null;
        if (expectRows is { ValueKind: JsonValueKind.Null }) expectRows = null;
        if (checks is null && expectRows is null) return null;

        var rules = new List<ActionCheck>();
        if (checks is { } list)
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxRules)
                throw new FormatException($"'checks' is a list of at most {MaxRules} rules.");
            rules.AddRange(list.EnumerateArray().Select(item => Rule(item, otherColumn)));
        }
        ExpectRows? rows = null;
        if (expectRows is { } expected)
        {
            Known(expected, "operator", "value");
            var op = Operator(expected);
            if (op is CheckOperator.IsNull or CheckOperator.NotNull || !expected.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var count) || count < 0)
                throw new FormatException("'expect_rows' is a comparison operator and a number of rows.");
            rows = new ExpectRows(op, count);
        }
        return new ActionChecks(rules, rows);
    }

    private static ActionCheck Rule(JsonElement rule, string otherColumn)
    {
        Known(rule, "column", "operator", otherColumn, "value", "label");
        var op = Operator(rule);
        var column = Text(rule, "column", MaxColumn) ?? throw new FormatException("A check names a 'column'.");
        var other = Text(rule, otherColumn, MaxColumn);
        CheckValue? constant = null;
        if (rule.TryGetProperty("value", out var value) && value.ValueKind != JsonValueKind.Null)
            constant = value.ValueKind switch
            {
                // As written: it is what rows are compared with (Describe cleans it to show it).
                JsonValueKind.String when value.GetString()!.Length <= MaxValue => new CheckValue(value.GetString()!, CheckValueKind.Text),
                JsonValueKind.String => throw new FormatException("'value' of a check is too long."),
                JsonValueKind.Number when value.GetRawText().Length <= MaxValue => new CheckValue(value.GetRawText(), CheckValueKind.Number),
                JsonValueKind.True or JsonValueKind.False => new CheckValue(value.GetRawText(), CheckValueKind.Bool),
                _ => throw new FormatException("The 'value' of a check is a text, a number or a boolean."),
            };
        var given = (other is null ? 0 : 1) + (constant is null ? 0 : 1);
        var wanted = op is CheckOperator.IsNull or CheckOperator.NotNull ? 0 : 1;
        if (given != wanted)
            throw new FormatException(wanted == 0 ? "A NULL check takes neither a value nor another column."
                : "A check takes one of 'value' or the other column.");
        return new ActionCheck(column, op, other, constant, Text(rule, "label", MaxLabel));
    }

    private static void Known(JsonElement owner, params string[] names)
    {
        if (owner.ValueKind != JsonValueKind.Object) throw new FormatException("A check is an object.");
        if (owner.EnumerateObject().FirstOrDefault(p => !names.Contains(p.Name)) is { Value.ValueKind: not JsonValueKind.Undefined } unknown)
            throw new FormatException($"A check has no '{unknown.Name}'.");
    }

    private static CheckOperator Operator(JsonElement owner) =>
        Text(owner, "operator", 40) is { } name
        && Enum.GetValues<CheckOperator>().Select(o => (CheckOperator?)o)
            .FirstOrDefault(o => JsonNamingPolicy.SnakeCaseLower.ConvertName(o.ToString()!) == name) is { } found
            ? found
            : throw new FormatException("A check has an unknown 'operator'.");

    private static string? Text(JsonElement owner, string name, int maxLength)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new FormatException($"'{name}' of a check must be a text.");
        var text = value.GetString()!;
        if (text.Length > maxLength) throw new FormatException($"'{name}' of a check is too long.");
        text = VisibleText.Clean(text, keepLines: false);
        return text.Length > 0 ? text : null;
    }
}
