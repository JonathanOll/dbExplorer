using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// How often each table was used per connection, from the statements that ran (and the query history, read once in the
/// background): the completion ranks frequent tables first. Memory only, thread-safe, cheap to read on every keystroke.
/// </summary>
public sealed class TableUsage
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Dictionary<string, int>> _counts = [];
    private readonly Dictionary<Guid, IReadOnlyDictionary<string, int>> _snapshots = [];

    /// <summary>Counts the tables of a statement that ran on the connection.</summary>
    public void Record(Guid connection, string sql, DbKind kind) => Add(connection, SqlCompletion.TablesIn(sql, kind));

    /// <summary>Counts the statements of the history, oldest to newest (call it off the UI thread: it lexes each one).</summary>
    public void Seed(IEnumerable<HistoryEntry> entries)
    {
        foreach (var e in entries) Record(e.ConnectionId, e.Sql, e.Kind);
    }

    private void Add(Guid connection, IReadOnlyList<string> tables)
    {
        if (tables.Count == 0) return;
        lock (_gate)
        {
            if (!_counts.TryGetValue(connection, out var counts)) _counts[connection] = counts = new(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tables) counts[t] = counts.GetValueOrDefault(t) + 1;
            _snapshots.Remove(connection);
        }
    }

    /// <summary>Use count per table name (case-insensitive); a snapshot that later records do not change.</summary>
    public IReadOnlyDictionary<string, int> For(Guid connection)
    {
        lock (_gate)
        {
            if (_snapshots.TryGetValue(connection, out var snapshot)) return snapshot;
            snapshot = _counts.TryGetValue(connection, out var counts)
                ? new Dictionary<string, int>(counts, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            return _snapshots[connection] = snapshot;
        }
    }
}
