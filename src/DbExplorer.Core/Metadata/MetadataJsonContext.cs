using System.Text.Json.Serialization;

namespace DbExplorer.Core.Metadata;

/// <summary>What <see cref="MetadataCache"/> writes for the tables of one connection (lower-case envelope, names as before).</summary>
internal sealed class CachedTablesFile
{
    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("fingerprint")]
    public string? Fingerprint { get; set; }

    [JsonPropertyName("tables")]
    public List<CachedTable>? Tables { get; set; }
}

// Source-generated like the start-up files: a script tab reads this file on first use, and reflection metadata for it would
// cost the first completion some tens of milliseconds.
[JsonSerializable(typeof(CachedTablesFile))]
internal partial class MetadataJsonContext : JsonSerializerContext;
