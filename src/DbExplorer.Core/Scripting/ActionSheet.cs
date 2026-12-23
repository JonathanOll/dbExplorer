using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DbExplorer.Core.Scripting;

/// <summary>One button of an action tab: SQL and the connection it runs on.</summary>
/// <param name="ConnectionId">Empty when a file only names the connection.</param>
/// <param name="ConnectionName">Finds the connection when no saved one has the id (files shared between machines).</param>
public sealed record ActionCard(string Label, string? Description, Guid ConnectionId, string ConnectionName, string Sql)
{
    /// <summary>The tile's width; null lets the tab choose from the number of actions.</summary>
    [JsonIgnore]
    public TileWidth? Width { get; init; }

    // Written by name when it is a preset (older builds read those), else as a number of columns.
    [JsonPropertyName("width"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WidthName => Width is { } w && TileWidths.IsPreset(w) ? TileWidths.Name(w) : null;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Columns => Width is { } w && !TileWidths.IsPreset(w) ? (int)w : null;

    /// <summary>The height the user gave the tile, in pixels; null lets the content decide.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Height { get; init; }

    /// <summary>What the result is verified against; null when nothing is.</summary>
    [JsonIgnore]
    public ActionChecks? Checks { get; init; }

    [JsonPropertyName("checks"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ActionCheck>? Rules => Checks is { Rules.Count: > 0 } c ? c.Rules : null;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExpectRows? ExpectRows => Checks?.Rows;

    /// <summary>The tile shows its SQL; folded by default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowSql { get; init; }

    /// <summary>The tile is reduced to its header.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Minimised { get; init; }
}

/// <summary>The content of an action tab. It holds no secret and no result.</summary>
public sealed record ActionSheet(string Title, IReadOnlyList<ActionCard> Actions);

/// <summary>
/// The <c>.dbxactions</c> file format. A file is taken as hostile: what it holds ends up as buttons that run SQL.
/// </summary>
public static class ActionSheetFile
{
    public const string Extension = ".dbxactions";
    public const int MaxActions = 20;
    public const int MaxFileBytes = 4_000_000;

    private const int Version = 1;
    private const int MaxTitle = 200;
    private const int MaxLabel = 80;
    private const int MaxDescription = 500;
    private const int MaxSql = 100_000;
    private const int MaxName = 200;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // readable diffs: the file is meant to be shared
    };

    private sealed record Document(int Version, string Title, IReadOnlyList<ActionCard> Actions);

    public static bool IsActionFile(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static string Serialize(ActionSheet s) => JsonSerializer.Serialize(new Document(Version, s.Title, s.Actions), Json) + "\n";

    /// <summary>Reads a file's text. Throws <see cref="FormatException"/>, whose message is for the user.</summary>
    public static ActionSheet Parse(string json)
    {
        if (json.Length > MaxFileBytes || Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
            throw new FormatException("The action file is too large.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("This is not an action file.");
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var number) || number != Version)
                throw new FormatException("This action file has an unknown version.");
            var title = Text(root, "title", MaxTitle, keepLines: false) ?? "";
            if (!root.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array
                || actions.GetArrayLength() == 0)
                throw new FormatException("This action file has no action.");
            if (actions.GetArrayLength() > MaxActions) throw new FormatException($"An action file holds at most {MaxActions} actions.");
            return new ActionSheet(title, actions.EnumerateArray().Select(Card).ToList());
        }
        // The two last ones: a broken surrogate pair, raw or escaped.
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new FormatException("This is not a readable action file.", e);
        }
    }

    private static ActionCard Card(JsonElement card)
    {
        if (card.ValueKind != JsonValueKind.Object) throw new FormatException("An action of the file is not readable.");
        var id = Guid.Empty;
        if (Text(card, "connectionId", MaxName, keepLines: false) is { } written && !Guid.TryParse(written, out id))
            throw new FormatException("An action has an unreadable 'connectionId'.");
        return new ActionCard(
            Required(card, "label", MaxLabel, keepLines: false),
            Text(card, "description", MaxDescription, keepLines: true) is { Length: > 0 } description ? description : null,
            id,
            Required(card, "connectionName", MaxName, keepLines: false),
            Required(card, "sql", MaxSql, keepLines: true))
        {
            Width = Number(card, "columns", TileWidths.MinColumns, TileWidths.Columns) is { } columns ? (TileWidth)columns : Width(card),
            Height = Number(card, "height", TileWidths.MinHeight, TileWidths.MaxHeight),
            ShowSql = Flag(card, "showSql"),
            Minimised = Flag(card, "minimised"),
            Checks = ActionChecks.Parse(Element(card, "checks"), Element(card, "expectRows")) is { IsEmpty: false } checks ? checks : null,
        };
    }

    private static TileWidth? Width(JsonElement card) =>
        Text(card, "width", MaxName, keepLines: false) is not { } name ? null
        : TileWidths.Parse(name) ?? throw new FormatException("An action has an unknown 'width'.");

    private static int? Number(JsonElement owner, string name, int min, int max)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= min && number <= max
            ? number
            : throw new FormatException($"'{name}' must be a whole number from {min} to {max}.");
    }

    private static JsonElement? Element(JsonElement owner, string name) => owner.TryGetProperty(name, out var value) ? value : null;

    private static bool Flag(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return false;
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean()
            : throw new FormatException($"'{name}' must be true or false.");
    }

    private static string Required(JsonElement owner, string name, int maxLength, bool keepLines) =>
        Text(owner, name, maxLength, keepLines) is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw new FormatException($"An action has no '{name}'.");

    private static string? Text(JsonElement owner, string name, int maxLength, bool keepLines)
    {
        if (!owner.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new FormatException($"'{name}' must be a text.");
        var text = value.GetString()!;
        if (text.Length > maxLength) throw new FormatException($"'{name}' is too long.");
        return VisibleText.Clean(text, keepLines);
    }
}
