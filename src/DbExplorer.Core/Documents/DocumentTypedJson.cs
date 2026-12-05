using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DbExplorer.Core.Documents;

/// <summary>One problem in an edited typed-JSON text. Line and column are 1-based; <paramref name="Path"/> like <c>tags.SS[2]</c>.</summary>
public sealed record TypedJsonError(string Message, int Line, int Column, string? Path);

/// <summary>The item, or null when <paramref name="Errors"/> is not empty.</summary>
public sealed record ParseResult(DocumentItem? Item, IReadOnlyList<TypedJsonError> Errors);

/// <summary>
/// The DynamoDB JSON form of an item (<c>{"S": "x"}</c>, <c>{"N": "12"}</c>, ...), the one text a person can edit
/// without losing a type: numbers stay text, binary stays base64, sets and NULL stay what they are. Parsing never
/// rewrites anything: what parses is exactly what was typed, anything else is an error.
/// </summary>
public static class DocumentTypedJson
{
    private const int MaxErrors = 20;
    private const int MaxLevels = 32;
    // Each item level costs two reader levels (wrapper + container): this bounds the recursion, MaxLevels is the real rule.
    private const int ReaderDepth = 128;
    private const string TooDeep = "Items nest at most 32 levels.";

    private static readonly JsonWriterOptions WriterOptions =
        new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" };

    public static string Write(DocumentItem item)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, WriterOptions))
        {
            w.WriteStartObject();
            foreach (var a in item.Attributes)
            {
                w.WritePropertyName(a.Key);
                WriteTyped(w, a.Value);
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static ParseResult Parse(string text)
    {
        var errors = new List<TypedJsonError>();
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(new TypedJsonError("The text is empty.", 1, 1, null));
            return new ParseResult(null, errors);
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        var parser = new Parser(bytes, text, errors);
        DocumentItem? item = null;
        try
        {
            item = parser.ParseRoot();
        }
        catch (StopParsing)
        {
        }
        catch (JsonException e)
        {
            // A reader error is fatal (the rest of the text cannot be trusted), but errors found before it still count.
            var message = e.Message;
            var cut = message.IndexOf(" Path:", StringComparison.Ordinal);
            if (cut < 0) cut = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
            if (cut > 0) message = message[..cut];
            if (message.Contains("maximum configured depth", StringComparison.OrdinalIgnoreCase)) message = TooDeep;
            if (errors.Count < MaxErrors)
                errors.Add(new TypedJsonError(message, (int)(e.LineNumber ?? 0) + 1, (int)(e.BytePositionInLine ?? 0) + 1, null));
        }
        return errors.Count > 0 ? new ParseResult(null, errors) : new ParseResult(item, errors);
    }

    private static void WriteTyped(Utf8JsonWriter w, DocumentValue v)
    {
        w.WriteStartObject();
        switch (v)
        {
            case DocString s: w.WriteString("S", s.Text); break;
            case DocNumber n: w.WriteString("N", n.Text); break;
            case DocBinary b: w.WriteBase64String("B", b.Bytes); break;
            case DocBool b: w.WriteBoolean("BOOL", b.Value); break;
            case DocNull: w.WriteBoolean("NULL", true); break;
            case DocList l:
                w.WriteStartArray("L");
                foreach (var i in l.Items) WriteTyped(w, i);
                w.WriteEndArray();
                break;
            case DocMap m:
                w.WriteStartObject("M");
                foreach (var e in m.Entries)
                {
                    w.WritePropertyName(e.Key);
                    WriteTyped(w, e.Value);
                }
                w.WriteEndObject();
                break;
            case DocStringSet s:
                w.WriteStartArray("SS");
                foreach (var i in s.Items) w.WriteStringValue(i);
                w.WriteEndArray();
                break;
            case DocNumberSet s:
                w.WriteStartArray("NS");
                foreach (var i in s.Items) w.WriteStringValue(i);
                w.WriteEndArray();
                break;
            case DocBinarySet s:
                w.WriteStartArray("BS");
                foreach (var i in s.Items) w.WriteBase64StringValue(i);
                w.WriteEndArray();
                break;
            default: throw new ArgumentOutOfRangeException(nameof(v), v, "Unknown document value.");
        }
        w.WriteEndObject();
    }

    private sealed class StopParsing : Exception;

    private ref struct Parser
    {
        private Utf8JsonReader _r;
        private readonly byte[] _bytes;
        private readonly string _text;
        private readonly List<TypedJsonError> _errors;

        public Parser(byte[] bytes, string text, List<TypedJsonError> errors)
        {
            _bytes = bytes;
            _text = text;
            _errors = errors;
            _r = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                MaxDepth = ReaderDepth,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
            });
        }

        public DocumentItem? ParseRoot()
        {
            _r.Read();
            if (_r.TokenType != JsonTokenType.StartObject)
            {
                Add("The item must be a JSON object.", null);
                throw new StopParsing();
            }
            var entries = ParseEntries(0, null);
            if (_r.Read()) Add("Unexpected content after the item.", null);   // the reader throws first in practice
            return new DocumentItem(entries);
        }

        /// <summary>Reads the properties of the object the reader stands on; every value is a typed wrapper.</summary>
        private List<KeyValuePair<string, DocumentValue>> ParseEntries(int level, string? path)
        {
            var entries = new List<KeyValuePair<string, DocumentValue>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (_r.Read() && _r.TokenType == JsonTokenType.PropertyName)
            {
                var name = _r.GetString()!;
                var childPath = path is null ? name : path + ".M." + name;
                var nameOffset = _r.TokenStartIndex;
                if (name.Length == 0) AddAt(nameOffset, "An attribute name cannot be empty.", childPath);
                else if (!seen.Add(name)) AddAt(nameOffset, $"Duplicate attribute name \"{name}\".", childPath);
                _r.Read();
                var value = ParseValue(level + 1, childPath);
                if (value is not null) entries.Add(new KeyValuePair<string, DocumentValue>(name, value));
            }
            return entries;
        }

        /// <summary>One typed wrapper. Null (after an error was recorded) when the value cannot be built.</summary>
        private DocumentValue? ParseValue(int level, string path)
        {
            if (level > MaxLevels)
            {
                Add(TooDeep, path);
                throw new StopParsing();
            }
            if (_r.TokenType != JsonTokenType.StartObject)
            {
                Add("Each value must be an object with one type tag, such as {\"S\": \"text\"}.", path);
                _r.Skip();
                return null;
            }

            DocumentValue? result = null;
            var tags = 0;
            var wrapperStart = _r.TokenStartIndex;
            while (_r.Read() && _r.TokenType == JsonTokenType.PropertyName)
            {
                var tag = _r.GetString()!;
                var tagOffset = _r.TokenStartIndex;
                _r.Read();
                tags++;
                if (tags > 1)
                {
                    if (tags == 2) AddAt(tagOffset, "A value takes exactly one type tag.", path);
                    _r.Skip();
                    result = null;
                    continue;
                }
                result = ParseTagged(tag, level, path, tagOffset);
            }
            if (tags == 0) AddAt(wrapperStart, "A value takes exactly one type tag.", path);
            return tags == 1 ? result : null;
        }

        private DocumentValue? ParseTagged(string tag, int level, string path, long tagOffset)
        {
            switch (tag)
            {
                case "S":
                    if (!Expect(JsonTokenType.String, "S must be a string.", path)) return null;
                    return new DocString(_r.GetString()!);
                case "N":
                    {
                        if (!Expect(JsonTokenType.String, "N must be a string such as \"12\" (numbers are text so no digit is lost).", path)) return null;
                        var text = _r.GetString()!;
                        if (DocumentNumbers.IsValid(text)) return new DocNumber(text);
                        Add(NotANumber(text), path);
                        return null;
                    }
                case "B":
                    {
                        if (!Expect(JsonTokenType.String, "B must be a base64 string.", path)) return null;
                        var text = _r.GetString()!;
                        if (TryBase64(text, out var bytes)) return new DocBinary(bytes);
                        Add("B is not valid base64.", path);
                        return null;
                    }
                case "BOOL":
                    if (_r.TokenType is JsonTokenType.True or JsonTokenType.False) return new DocBool(_r.GetBoolean());
                    Add("BOOL must be true or false.", path);
                    _r.Skip();
                    return null;
                case "NULL":
                    if (_r.TokenType == JsonTokenType.True) return new DocNull();
                    Add("NULL must be true.", path);
                    _r.Skip();
                    return null;
                case "L": return ParseList(level, path);
                case "M":
                    if (!Expect(JsonTokenType.StartObject, "M must be an object.", path)) return null;
                    return CollectMap(level, path);
                case "SS": case "NS": case "BS":
                    return ParseSet(tag, path);
                default:
                    AddAt(tagOffset, $"Unknown type \"{tag}\": use S, N, B, BOOL, NULL, L, M, SS, NS or BS.", path);
                    _r.Skip();
                    return null;
            }
        }

        private DocumentValue? CollectMap(int level, string path)
        {
            // Entries that failed are dropped; the errors already say so and the result is discarded.
            return new DocMap(ParseEntries(level, path));
        }

        private DocumentValue? ParseList(int level, string path)
        {
            if (!Expect(JsonTokenType.StartArray, "L must be an array.", path)) return null;
            var items = new List<DocumentValue>();
            var index = 0;
            while (_r.Read() && _r.TokenType != JsonTokenType.EndArray)
            {
                var v = ParseValue(level + 1, $"{path}.L[{index}]");
                if (v is not null) items.Add(v);
                index++;
            }
            return new DocList(items);
        }

        private DocumentValue? ParseSet(string tag, string path)
        {
            if (!Expect(JsonTokenType.StartArray, $"{tag} must be an array.", path)) return null;
            var strings = new List<string>();
            var blobs = new List<byte[]>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            var count = 0;
            var arrayStart = _r.TokenStartIndex;
            while (_r.Read() && _r.TokenType != JsonTokenType.EndArray)
            {
                var at = $"{path}.{tag}[{index}]";
                index++;
                count++;
                if (_r.TokenType != JsonTokenType.String)
                {
                    Add($"{tag} members must be strings" + (tag == "SS" ? "." : " (numbers as text, binary as base64)."), at);
                    _r.Skip();
                    continue;
                }
                var text = _r.GetString()!;
                byte[]? blob = null;
                if (tag == "NS" && !DocumentNumbers.IsValid(text)) { Add(NotANumber(text), at); continue; }
                if (tag == "BS" && !TryBase64(text, out blob)) { Add("BS member is not valid base64.", at); continue; }
                if (!seen.Add(tag == "BS" ? Convert.ToBase64String(blob!) : text))
                {
                    Add($"Duplicate member in a set: {(tag == "BS" ? "<binary>" : "\"" + text + "\"")}.", at);
                    continue;
                }
                if (tag == "BS") blobs.Add(blob!); else strings.Add(text);
            }
            if (count == 0)
            {
                AddAt(arrayStart, "A set cannot be empty.", path + "." + tag);
                return null;
            }
            return tag switch
            {
                "SS" => new DocStringSet(strings),
                "NS" => new DocNumberSet(strings),
                _ => new DocBinarySet(blobs),
            };
        }

        private static string NotANumber(string text) =>
            $"\"{text}\" is not a valid number (plain digits, at most 38 significant, exponent between -130 and 125).";

        private static bool TryBase64(string text, out byte[] bytes)
        {
            bytes = [];
            // Convert tolerates whitespace; a person pasting a line-wrapped base64 gets an error instead of a silent change.
            foreach (var c in text)
                if (char.IsWhiteSpace(c)) return false;
            try
            {
                bytes = Convert.FromBase64String(text);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private bool Expect(JsonTokenType type, string message, string path)
        {
            if (_r.TokenType == type) return true;
            Add(message, path);
            _r.Skip();
            return false;
        }

        private void Add(string message, string? path) => AddAt(_r.TokenStartIndex, message, path);

        private void AddAt(long byteOffset, string message, string? path)
        {
            var (line, col) = Locate(byteOffset);
            _errors.Add(new TypedJsonError(message, line, col, path));
            if (_errors.Count >= MaxErrors) throw new StopParsing();
        }

        /// <summary>1-based line and column (in characters) of a UTF-8 byte offset.</summary>
        private (int Line, int Column) Locate(long byteOffset)
        {
            var charIndex = Encoding.UTF8.GetCharCount(_bytes, 0, (int)Math.Min(byteOffset, _bytes.Length));
            var line = 1;
            var lineStart = 0;
            for (var i = 0; i < charIndex && i < _text.Length; i++)
            {
                if (_text[i] != '\n') continue;
                line++;
                lineStart = i + 1;
            }
            return (line, charIndex - lineStart + 1);
        }
    }
}
