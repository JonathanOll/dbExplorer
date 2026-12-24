using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The autosave of an action tab, which works like the one of a script: a tab with unsaved work (no file, or a layout that
/// differs from it) keeps a copy that survives a restart or a crash; saving, closing or discarding the tab deletes it.
/// </summary>
public sealed partial class ActionTabViewModel
{
    private readonly Debouncer _persistTimer = new();
    private readonly object _persistGate = new();
    private int _persistVersion;
    private bool _persistFailed;
    private bool _discarding;
    private bool _closed;

    /// <summary>How long after the last layout change the copy is written.</summary>
    public TimeSpan PersistDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The user chose Discard while the window was closing: the tab must not be restored.</summary>
    public bool IsDiscarded => _discarding;

    private bool AutosaveWorks => _hooks.Store is not null && !_persistFailed;

    private void SchedulePersist()
    {
        if (_hooks.Store is null || _closed) return;
        _persistTimer.Schedule(PersistDelay, PreparePersist());
    }

    /// <summary>Writes (or, when there is nothing unsaved, deletes) the copy now. Called on tab change and exit.</summary>
    public void FlushPersist()
    {
        _persistTimer.Cancel();
        if (_hooks.Store is null || _closed) return;
        PreparePersist()();
    }

    // The content is taken now, on the caller's thread: the steps must not be read from the timer's.
    private Action PreparePersist()
    {
        var store = _hooks.Store!;
        var text = HasUnsavedWork && !_discarding
            ? new ActionAutosave(ToSheet(), FromClaude, Cards.Select(c => c.BoundId).ToList()).Serialize()
            : null;
        var (connection, path) = (Connection.Id, FilePath);
        int version;
        lock (_persistGate) version = ++_persistVersion;
        return () =>
        {
            lock (_persistGate)
            {
                if (_closed || version != _persistVersion) return;
                try
                {
                    if (text is null) store.Delete(Id);
                    else store.Save(Id, connection, text, path);
                    _persistFailed = false;
                }
                catch (Exception)
                {
                    // best effort, but remembered: closing the window must not rely on a copy that could not be written
                    _persistFailed = true;
                }
            }
        };
    }

    /// <summary>Closing the window does not ask while the autosave works, as for a script.</summary>
    public override async Task<bool> ConfirmExitAsync()
    {
        if (!HasUnsavedWork) return true;
        FlushPersist();   // surfaces a failing store now rather than at the very end
        return AutosaveWorks || await ConfirmCloseAsync();
    }

    public override bool NeedsExitConfirmation => HasUnsavedWork && !AutosaveWorks;

    public override void CloseAborted()
    {
        if (!_discarding) return;
        _discarding = false;
        FlushPersist();
    }

    /// <summary>The tab was closed by the user: stops the runs and forgets the copy for good.</summary>
    public void Close()
    {
        _persistTimer.Cancel();
        lock (_persistGate)
        {
            _closed = true;
            _hooks.Store?.Delete(Id);
        }
        CancelRuns();
    }
}
