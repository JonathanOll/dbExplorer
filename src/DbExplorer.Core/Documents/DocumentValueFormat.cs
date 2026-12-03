using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DbExplorer.Core.Documents;

/// <summary>Display text and JSON of document values. Nothing here walks into a nested value for a cell.</summary>
public static class DocumentValueFormat
{
    private const string Ellipsis = "…";

    private static readonly JsonWriterOptions CompactOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonWriterOptions IndentedOptions = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" };

    /// <summary>The DynamoDB type code: S N B BOOL NULL L M SS NS BS.</summary>
    public static string TypeLabel(DocumentValue v) => v switch
    {
        DocString => "S",
        DocNumber => "N",
        DocBinary => "B",
        DocBool => "BOOL",
        DocNull => "NULL",
        DocList => "L",
        DocMap => "M",
        DocStringSet => "SS",
        DocNumberSet => "NS",
        DocBinarySet => "BS",
        _ => throw new ArgumentOutOfRangeException(nameof(v), v, "Unknown document value."),
    };

    /// <summary>
    /// The one-line text of a grid cell. Lists and maps show their size only (so a deep value costs nothing), sets show
    /// their members. <paramref name="maxLength"/> at or below 0 means no truncation; a cut text ends with an ellipsis.
    /// </summary>
    public static string CellText(DocumentValue v, int maxLength)
    {
        var text = v switch
        {
            DocString s => s.Text,
            DocNumber n => n.Text,
            DocBool b => b.Value ? "true" : "false",
            DocNull => "NULL",
            DocBinary b => BinaryText(b.Bytes.Length),
            DocList l => $"[{l.Items.Count}]",
            DocMap m => m.Entries.Count == 1 ? "{1 field}" : $"{{{m.Entries.Count} fields}}",
            DocStringSet s => SetText(s.Items),
            DocNumberSet s => SetText(s.Items),
            DocBinarySet s => SetText(s.Items.Select(b => BinaryText(b.Length))),
            _ => throw new ArgumentOutOfRangeException(nameof(v), v, "Unknown document value."),
        };
        return Truncate(text, maxLength);
    }

    public static string ToJson(DocumentValue v, bool indented)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, indented ? IndentedOptions : CompactOptions)) WriteValue(writer, v);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static string ItemToJson(DocumentItem item, bool indented) =>
        ToJson(new DocMap(item.Attributes), indented);

    private static string BinaryText(int length) => length == 1 ? "<binary 1 byte>" : $"<binary {length} bytes>";

    private static string SetText(IEnumerable<string> items) => "{" + string.Join(", ", items) + "}";

    private static string Truncate(string text, int maxLength)
    {
        if (maxLength <= 0 || text.Length <= maxLength) return text;
        var keep = maxLength - 1;
        // A cut between the two halves of a surrogate pair would leave a lone surrogate in the grid.
        if (keep > 0 && char.IsHighSurrogate(text[keep - 1])) keep--;
        return text[..keep] + Ellipsis;
    }

    private static void WriteValue(Utf8JsonWriter writer, DocumentValue v)
    {
        switch (v)
        {
            case DocString s: writer.WriteStringValue(s.Text); break;
            case DocNumber n: writer.WriteRawValue(n.Text); break;   // as sent: a double would round 38 digits
            case DocBool b: writer.WriteBooleanValue(b.Value); break;
            case DocNull: writer.WriteNullValue(); break;
            case DocBinary b: writer.WriteBase64StringValue(b.Bytes); break;
            case DocList l:
                writer.WriteStartArray();
                foreach (var item in l.Items) WriteValue(writer, item);
                writer.WriteEndArray();
                break;
            case DocMap m:
                writer.WriteStartObject();
                foreach (var entry in m.Entries)
                {
                    writer.WritePropertyName(entry.Key);
                    WriteValue(writer, entry.Value);
                }
                writer.WriteEndObject();
                break;
            case DocStringSet s:
                writer.WriteStartArray();
                foreach (var item in s.Items) writer.WriteStringValue(item);
                writer.WriteEndArray();
                break;
            case DocNumberSet s:
                writer.WriteStartArray();
                foreach (var item in s.Items) writer.WriteRawValue(item);
                writer.WriteEndArray();
                break;
            case DocBinarySet s:
                writer.WriteStartArray();
                foreach (var item in s.Items) writer.WriteBase64StringValue(item);
                writer.WriteEndArray();
                break;
            default: throw new ArgumentOutOfRangeException(nameof(v), v, "Unknown document value.");
        }
    }
}
