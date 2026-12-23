using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DbExplorer.Core.Scripting;

/// <summary>What the autosave of an unsaved action tab holds.</summary>
/// <param name="FromClaude">The buttons were proposed by Claude Code: the tab keeps saying so.</param>
/// <param name="Bound">The connection each button was tied to when the tab opened (null: none), in the order of the sheet.</param>
public sealed record ActionAutosave(ActionSheet Sheet, bool FromClaude, IReadOnlyList<Guid?> Bound)
{
    public string Serialize() => new JsonObject
    {
        ["fromClaude"] = FromClaude,
        ["bound"] = new JsonArray(Bound.Select(id => (JsonNode?)JsonValue.Create(id?.ToString())).ToArray()),
        ["sheet"] = JsonNode.Parse(ActionSheetFile.Serialize(Sheet)),
    }.ToJsonString();

    /// <summary>
    /// Reads a copy back, as hostile as a shared file (see <see cref="ActionSheetFile.Parse"/>). Throws
    /// <see cref="FormatException"/>.
    /// </summary>
    public static ActionAutosave Parse(string json)
    {
        // Escaping and the envelope make a copy somewhat larger than the file; the sheet inside has the file's limit.
        if (json.Length > ActionSheetFile.MaxFileBytes * 2) throw new FormatException("The action copy is too large.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var sheet = ActionSheetFile.Parse(root.GetProperty("sheet").GetRawText());
            var bound = root.GetProperty("bound").EnumerateArray()
                .Select(e => e.ValueKind == JsonValueKind.String && Guid.TryParse(e.GetString(), out var id) ? id : (Guid?)null)
                .ToList();
            if (bound.Count != sheet.Actions.Count) throw new FormatException("The action copy is not readable.");
            return new ActionAutosave(sheet, root.GetProperty("fromClaude").ValueKind == JsonValueKind.True, bound);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new FormatException("The action copy is not readable.", e);
        }
    }
}
