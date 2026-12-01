using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

// The table and column names of the metadata cache, for a tab whose connection is not open (restored tab, after a restart or a
// disconnect): completion, hover card and go to definition work without connecting. Read once per connection, in the background,
// the first time something asks; the open session's own schema replaces it as soon as there is one.
public sealed partial class ScriptTabViewModel
{
    private CachedNamesLoad? _cachedNames;
    private CancellationTokenSource? _cachedNamesCts;

    /// <summary>One read of the cache for one connection settings; <see cref="Schema"/> stays null when there is nothing usable.</summary>
    private sealed class CachedNamesLoad(Guid connectionId, string fingerprint)
    {
        public Guid ConnectionId { get; } = connectionId;
        public string Fingerprint { get; } = fingerprint;
        public volatile ICompletionSchema? Schema;
        public Task Task { get; set; } = Task.CompletedTask;
    }

    /// <summary>The cache read in progress or done last (tests wait on it); null when none started.</summary>
    internal Task? CachedNamesLoadTask => _cachedNames?.Task;

    /// <summary>
    /// The cached names of this tab's connection once they are read; null while they are being read, when the connection has no
    /// cache or it belongs to another database (the connection was repointed). Starts the read on first call, never blocks.
    /// </summary>
    private ICompletionSchema? CachedNames()
    {
        if (_hooks.LoadCachedSchema is not { } load || _closed) return null;
        var connection = Connection;
        var fingerprint = ConnectionFingerprint.Of(connection);
        if (_cachedNames is { } current && current.ConnectionId == connection.Id && current.Fingerprint == fingerprint)
            return current.Schema;

        var next = _cachedNames = new CachedNamesLoad(connection.Id, fingerprint);
        _cachedNamesCts ??= new CancellationTokenSource();
        next.Task = ReadCachedNamesAsync(next, connection, load, _cachedNamesCts.Token);
        return null;
    }

    private async Task ReadCachedNamesAsync(
        CachedNamesLoad load, ConnectionConfig connection, Func<ConnectionConfig, IReadOnlyList<CachedTable>> read, CancellationToken ct)
    {
        try
        {
            var usage = _hooks.Usage?.For(connection.Id);
            var schema = await Task.Run(() =>
            {
                var tables = read(connection);
                return tables.Count == 0 ? null : CachedSchema.From(tables, usage);
            }, ct);   // not ConfigureAwait(false): the notification below is raised on the caller's (UI) thread

            // A connect (or a repoint) dropped this read meanwhile: its answer is stale.
            if (ct.IsCancellationRequested || !ReferenceEquals(_cachedNames, load)) return;
            load.Schema = schema;
            if (schema is not null) OnPropertyChanged(nameof(CompletionSchema));
        }
        catch (Exception e)
        {
            // Only the offline names are missing: the cache is a convenience, it never reports an error.
            System.Diagnostics.Trace.WriteLine("Cached schema names: read failed: " + e.Message);
        }
    }
}
