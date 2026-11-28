using System.Text.Json;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// What the value viewer shows for one cell: the text (JSON indented for reading), a line saying what it is, and the original
/// text that Copy puts on the clipboard.
/// </summary>
public sealed class ValueViewerViewModel
{
    public ValueViewerViewModel(string column, string value, bool isBinary)
    {
        Column = column;
        CopyText = value;
        string? pretty = null;
        IsJson = !isBinary && TryIndentJson(value, out pretty);
        Shown = IsJson ? pretty! : value;
        KindText = isBinary ? $"Binary, {Math.Max(0, (value.Length - 2) / 2):N0} bytes (hex)"
            : IsJson ? "JSON, indented for reading"
            : $"Text, {value.Length:N0} characters";
    }

    public string Column { get; }

    /// <summary>The text in the box: indented when it is a JSON object or array, as stored otherwise.</summary>
    public string Shown { get; }

    /// <summary>The original value: Copy never puts the indented form on the clipboard.</summary>
    public string CopyText { get; }

    public bool IsJson { get; }

    /// <summary><c>Text, 1,204 characters</c>, <c>JSON, indented for reading</c> or <c>Binary, 16 bytes (hex)</c>.</summary>
    public string KindText { get; }

    /// <summary>Indents a JSON object or array; false (and null) for anything else, including invalid JSON.</summary>
    public static bool TryIndentJson(string text, out string? pretty)
    {
        pretty = null;
        var trimmed = text.AsSpan().Trim();
        if (trimmed.Length < 2 || !((trimmed[0] == '{' && trimmed[^1] == '}') || (trimmed[0] == '[' && trimmed[^1] == ']'))) return false;
        try
        {
            using var document = JsonDocument.Parse(text);
            pretty = JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
