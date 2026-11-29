using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// Keeps the schema the autocomplete of a script tab reads up to date: loads it in the background when the tab's session has
/// none (once per session), and reloads it after a statement that changed it (CREATE, ALTER, DROP). The hook does the database
/// work on the thread pool (<see cref="SessionManager.RefreshSchemaAsync"/>); the routines are read the same way
/// (<see cref="EnsureRoutines"/>); reloads run one at a time (a change made during a reload triggers one more), and stops when the tab closes. A failure
/// only leaves the old schema in place: the completion never reports errors.
/// </summary>
internal sealed class CompletionSchemaLoader(Func<Guid, CancellationToken, Task>? refresh) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private Session? _tried;
    private Task? _running;
    private bool _again;

    /// <summary>The reload in progress (tests wait on it); null when none ran yet.</summary>
    internal Task? Running
    {
        get { lock (_gate) return _running; }
    }

    /// <summary>Starts a load when <paramref name="session"/> has no schema yet; at most once per session. Never blocks.</summary>
    public void EnsureLoaded(Session session)
    {
        if (refresh is null || session.Schema.Count > 0) return;
        lock (_gate)
        {
            if (ReferenceEquals(_tried, session)) return;
            _tried = session;
        }
        Reload(session.Config.Id);
    }

    private Session? _routinesSession;
    private IReadOnlyList<DbExplorer.Core.Model.TableInfo>? _routinesSchema;
    private Task? _routines;

    /// <summary>The routine load in progress or done last (tests wait on it); null when none ran yet.</summary>
    internal Task? RoutinesLoad
    {
        get { lock (_gate) return _routines; }
    }

    /// <summary>
    /// Reads the procedures and functions of <paramref name="session"/> in the background when they are not loaded yet. A schema
    /// reload drops them (<see cref="Session.Routines"/> is null again): they are read once more for each new schema, not on
    /// every keystroke after a failure. Never blocks.
    /// </summary>
    public void EnsureRoutines(Session session)
    {
        if (_cts.IsCancellationRequested || !session.Driver.HasRoutines || session.Routines is not null) return;
        lock (_gate)
        {
            if (_routines is { IsCompleted: false }) return;
            if (ReferenceEquals(_routinesSession, session) && ReferenceEquals(_routinesSchema, session.Schema)) return;
            _routinesSession = session;
            _routinesSchema = session.Schema;
            _routines = LoadRoutinesAsync(session);
        }
    }

    private async Task LoadRoutinesAsync(Session session)
    {
        try
        {
            await session.LoadRoutinesAsync(_cts.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("Completion routine load failed: " + e.Message);
        }
    }

    /// <summary>Reloads the schema of the connection (after a DDL statement ran on it). Never blocks.</summary>
    public void Reload(Guid connectionId)
    {
        if (refresh is null || _cts.IsCancellationRequested) return;
        lock (_gate)
        {
            if (_running is { IsCompleted: false })
            {
                _again = true;
                return;
            }
            _running = LoopAsync(connectionId);
        }
    }

    private async Task LoopAsync(Guid connectionId)
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                // Not ConfigureAwait(false): the hook updates the navigator after the load, on the caller's (UI) thread.
                await refresh!(connectionId, _cts.Token);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.WriteLine("Completion schema load failed: " + e.Message);
            }
            lock (_gate)
            {
                if (!_again) return;
                _again = false;
            }
        }
    }

    // Cancelled, not disposed: a reload still winding down may read the token.
    public void Dispose() => _cts.Cancel();
}
