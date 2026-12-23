using System.Text.Json;
using System.Text.Json.Serialization;

namespace DbExplorer.Core.Config;

[JsonConverter(typeof(JsonStringEnumConverter<SavedTabKind>))]
// New kinds go at the end: the names are what the file holds, and an older build that meets an unknown one sets the whole
// file aside (see docs/development.md).
public enum SavedTabKind { Table, Script, Document }

/// <summary>
/// One open tab as remembered between runs. <see cref="ConnectionId"/> is the connection the tab is on NOW (after a group
/// switch, the member). Tables keep their filter boxes, raw WHERE and sort; scripts keep only their identity and file: the
/// unsaved text lives in the script store, under the same <see cref="ScriptId"/>. A document table keeps its name in
/// <see cref="Table"/> and its filter bar in <see cref="Document"/>.
/// </summary>
public sealed record SavedTab(
    SavedTabKind Kind,
    Guid ConnectionId,
    string? Schema = null,
    string? Table = null,
    Dictionary<string, string>? Filters = null,
    string? RawWhere = null,
    string? SortColumn = null,
    bool SortDescending = false,
    Guid? ScriptId = null,
    string? FilePath = null,
    SavedDocumentQuery? Document = null,
    Guid? ActionId = null);

/// <summary>
/// An action tab that has no file: its buttons live in the autosave under <see cref="Id"/>. Kept apart from
/// <see cref="SavedTabs.Tabs"/> so that an older build, which would open an empty script for it, does not see it.
/// </summary>
/// <param name="Before">The number of <see cref="SavedTabs.Tabs"/> entries in front of it.</param>
public sealed record SavedActionTab(Guid Id, int Before, bool Active = false);

/// <summary>
/// The filter bar of a document tab (DynamoDB) as typed: index, key condition and filters. Never items, a cursor or the table
/// description: a restored tab reads again when asked. Operators are kept as their names, not as enums, so a name this build
/// does not know loads (and is dropped by the tab) instead of making the whole session file unreadable.
/// </summary>
public sealed record SavedDocumentQuery(
    string? Index = null,
    string? PartitionText = null,
    string? SortOp = null,
    string? SortText = null,
    string? SortText2 = null,
    List<SavedDocumentFilter>? Filters = null);

/// <summary>One filter of <see cref="SavedDocumentQuery"/>; <see cref="Op"/> is a filter operator's name.</summary>
public sealed record SavedDocumentFilter(string Name, string Op, string? Value, string Type);

/// <summary>The open tabs in order; <see cref="ActiveIndex"/> is the active one in <see cref="Tabs"/> (-1: none).</summary>
public sealed record SavedTabs(int ActiveIndex, List<SavedTab> Tabs)
{
    /// <summary>The unsaved action tabs; null when there is none.</summary>
    public List<SavedActionTab>? Actions { get; set; }
}

/// <summary>
/// Result of <see cref="TabSessionStore.Load"/>: no session (missing or unusable file), or the tabs; a notice when the file had to be set aside.
/// <see cref="Unreadable"/> is true when the file exists but could not be read (locked): unlike a missing file, it must not be overwritten.
/// </summary>
public sealed record TabSessionLoad(SavedTabs? Session, string? Notice, bool Unreadable = false);

/// <summary>
/// The tabs that were open when the app closed, in one small JSON file (<c>session.json</c>) next to the config. Same
/// conventions as <see cref="ConfigStore"/>: atomic write (temp file + move), a corrupt file is moved to
/// <c>.bad-&lt;timestamp&gt;</c>. Unlike the config, nothing here is ever fatal: loading and saving never throw.
/// </summary>
public sealed class TabSessionStore(string path)
{
    public string FilePath => path;

    /// <summary>A missing file or one that cannot be read (locked) is "no session"; a corrupt one is moved aside, with a notice.</summary>
    public TabSessionLoad Load()
    {
        try
        {
            if (!File.Exists(path)) return new TabSessionLoad(null, null);
            var json = File.ReadAllText(path);
            try
            {
                var session = JsonSerializer.Deserialize(json, SessionJsonContext.Default.SavedTabs);
                if (session?.Tabs is null || session.Tabs.Any(t => t is null) || session.Actions?.Any(a => a is null) == true) throw new JsonException("The session contains null entries.");
                return new TabSessionLoad(session, null);
            }
            catch (Exception e) when (e is JsonException or NotSupportedException)
            {
                var bad = $"{path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(path, bad, overwrite: true);
                return new TabSessionLoad(null,
                    $"{Path.GetFileName(path)} was corrupt ({e.Message}); moved to {Path.GetFileName(bad)}. The tabs were not restored.");
            }
        }
        catch (Exception)
        {
            return new TabSessionLoad(null, null, Unreadable: true);   // locked: start without a session and leave the file alone, always
        }
    }

    /// <summary>Atomic best-effort save. False when it failed: losing the session must never get in the way of anything.</summary>
    public bool Save(SavedTabs session)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(session, SessionJsonContext.Default.SavedTabs));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
