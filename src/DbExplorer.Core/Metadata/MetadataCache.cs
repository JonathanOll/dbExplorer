using System.Text.Json;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Metadata;

/// <summary>Lightweight searchable snapshot of a table or view: name and column names only.</summary>
public record CachedTable(TableRef Ref, bool IsView, string[] Columns);

//// <summary>Persists one JSON file per connection id so searches work without connecting.</summary>
public class MetadataCache(string dir)
{
    /// <summary>The format of the tables file: bumped when it changes, so an older or newer file is ignored, never misread.</summary>
    internal const int FormatVersion = 1;

    private static readonly JsonSerializerOptions Options = new();

    /// <summary>Writes the names of the schema, stamped with the format version and the fingerprint of <paramref name="config"/>.</summary>
    public void Save(ConnectionConfig config, IReadOnlyList<TableInfo> schema) =>
        Write(config, schema.Select(t => new CachedTable(t.Ref, t.IsView, t.Columns.Select(c => c.Name).ToArray())).ToList());

    /// <summary>
    /// Writes the table names of a document connection (no schema, no columns: a DynamoDB table has none to list), in the same
    /// file and format as <see cref="Save"/> so the search across connections reads both the same way.
    /// </summary>
    public void SaveTableNames(ConnectionConfig config, IReadOnlyList<string> names) =>
        Write(config, names.Select(name => new CachedTable(new TableRef(null, name), false, [])).ToList());

    private void Write(ConnectionConfig config, List<CachedTable> tables)
    {
        var file = new CachedTablesFile
        {
            Version = FormatVersion,
            Fingerprint = ConnectionFingerprint.Of(config),
            Tables = tables,
        };

        Directory.CreateDirectory(dir);
        var path = PathFor(config.Id);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, MetadataJsonContext.Default.CachedTablesFile));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Returns the cached tables, or an empty list when there is no cache, the file is unreadable, its format is not this one
    /// (files written before the fingerprint existed included: the next connect rewrites them) or it was written for another
    /// database than the one <paramref name="config"/> points at now.
    /// </summary>
    public IReadOnlyList<CachedTable> Load(ConnectionConfig config)
    {
        var path = PathFor(config.Id);
        try
        {
            if (!File.Exists(path)) return [];
            var file = JsonSerializer.Deserialize(File.ReadAllText(path), MetadataJsonContext.Default.CachedTablesFile);
            if (file is not { Tables: { } entries } || file.Version != FormatVersion || file.Fingerprint != ConnectionFingerprint.Of(config))
                return [];
            if (entries.Any(e => e is null || e.Ref is null || e.Ref.Name is null || e.Columns is null)) return [];
            return entries;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Routines are read after the tables, so they have a file of their own.</summary>
    public void SaveRoutines(Guid connectionId, IReadOnlyList<RoutineInfo> routines)
    {
        Directory.CreateDirectory(dir);
        var path = RoutinesPathFor(connectionId);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(routines, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Returns the cached procedures and functions, or an empty list when there are none or the file is unreadable.</summary>
    public IReadOnlyList<RoutineInfo> LoadRoutines(Guid connectionId)
    {
        var path = RoutinesPathFor(connectionId);
        try
        {
            if (!File.Exists(path)) return [];
            var entries = JsonSerializer.Deserialize<List<RoutineInfo>>(File.ReadAllText(path), Options);
            if (entries is null || entries.Any(e => e is null || e.Ref is null || e.Ref.Name is null)) return [];
            return entries;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Delete(Guid connectionId)
    {
        foreach (var path in new[] { PathFor(connectionId), RoutinesPathFor(connectionId) })
            if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(Guid connectionId) => Path.Combine(dir, connectionId.ToString("N") + ".json");

    private string RoutinesPathFor(Guid connectionId) => Path.Combine(dir, connectionId.ToString("N") + ".routines.json");
}
