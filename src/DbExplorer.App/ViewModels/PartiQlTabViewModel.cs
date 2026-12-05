using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// A PartiQL script on a DynamoDB connection: SELECT statements run one page at a time, each statement in its own result tab
/// with a Load more button. Nothing runs without a user action; the live scan warning and completion use only what the
/// session already holds. Running lives in <c>PartiQlTabViewModel.Run.cs</c>, completion in <c>.Completion.cs</c>.
/// </summary>
public sealed partial class PartiQlTabViewModel : TabViewModel
{
    public const string ScanWarningText = "This SELECT has no condition on the partition key: it scans the whole table.";
    public const string SessionClosedText = "The connection was closed: run the statement again to read more.";

    private readonly PartiQlTabHooks _hooks;
    private readonly int _number;
    private readonly Debouncer _persistTimer = new();
    private readonly Debouncer _warnTimer = new();
    private readonly object _persistGate = new();
    private int _warnGeneration;
    private volatile bool _closed;

    /// <param name="number">Numbers the title ("PartiQL 1").</param>
    /// <param name="restored">A script kept by <see cref="ScriptSessionStore"/>: its id and text are taken over. Nothing
    /// connects or runs until the user presses Run.</param>
    public PartiQlTabViewModel(ConnectionConfig connection, PartiQlTabHooks hooks, int number, SavedScript? restored = null)
        : base(connection)
    {
        _hooks = hooks;
        _number = number;
        Id = restored?.TabId ?? Guid.NewGuid();
        _text = restored?.Text ?? "";
    }

    /// <summary>Identity of the tab; also the name of its autosave file.</summary>
    public Guid Id { get; }

    public override string Title => $"PartiQL {_number}";

    public override string IconKey => "IconScript";

    /// <summary>The connection is flagged read-only: only the wording of a refusal changes, writes are refused either way.</summary>
    public bool IsReadOnly => Connection.ReadOnly;

    /// <summary>How long a burst of typing waits before the autosave; tests shorten it.</summary>
    public TimeSpan PersistDelay { get; set; } = TimeSpan.FromSeconds(1);

    [ObservableProperty] private string _text;
    [ObservableProperty] private int _caretOffset;
    [ObservableProperty] private int _selectionStart;
    [ObservableProperty] private int _selectionLength;
    private ExportServices? _exportServices;

    /// <summary>Copy and export of the result grids; set by the shell, handed to every result tab.</summary>
    public ExportServices? ExportServices
    {
        get => _exportServices;
        set
        {
            _exportServices = value;
            foreach (var tab in ResultTabs.OfType<PartiQlResultTab>()) tab.ExportServices = value;
        }
    }

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private IResultTab? _selectedResultTab;

    /// <summary>The amber band over the editor: the statement at the caret would scan the whole table; null otherwise.</summary>
    [ObservableProperty] private string? _scanWarning;

    /// <summary>One tab per statement of the last run.</summary>
    public ObservableCollection<IResultTab> ResultTabs { get; } = [];

    partial void OnTextChanged(string value)
    {
        SchedulePersist();
        ScheduleWarning();
    }

    partial void OnCaretOffsetChanged(int value) => ScheduleWarning();

    // ---- live scan warning ----

    private void ScheduleWarning()
    {
        if (_closed) return;
        var text = Text;
        var caret = CaretOffset;
        var generation = Interlocked.Increment(ref _warnGeneration);
        var context = SynchronizationContext.Current;
        _warnTimer.Schedule(TimeSpan.FromMilliseconds(300), () =>
        {
            var warning = WarningFor(text, caret);
            void Apply()
            {
                if (generation == Volatile.Read(ref _warnGeneration) && !_closed) ScanWarning = warning;
            }
            if (context is null) Apply();
            else context.Post(_ => Apply(), null);
        });
    }

    /// <summary>Recomputes <see cref="ScanWarning"/> now (the debounce calls it too). Reads only the cached description.</summary>
    public void UpdateScanWarning()
    {
        Interlocked.Increment(ref _warnGeneration);
        ScanWarning = WarningFor(Text, CaretOffset);
    }

    private string? WarningFor(string text, int caret)
    {
        try
        {
            if (PartiQlSplitter.StatementAtCaret(text, caret) is not { } statement) return null;
            if (PartiQlScanDetector.SourceOf(statement.Text) is not { } source) return null;
            if (_hooks.FindSession(Connection.Id) is not { IsClosed: false } session) return null;
            if (!session.TryGetDescription(source.Table, out var description)) return null;
            return PartiQlScanDetector.Analyze(statement.Text, description) == ScanVerdict.Scan ? ScanWarningText : null;
        }
        catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException)
        {
            return null;   // a warning is a hint: never worth an error
        }
    }

    // ---- keeping the text across restarts ----

    private bool ShouldPersist => !string.IsNullOrWhiteSpace(Text);

    private void SchedulePersist()
    {
        if (_hooks.Store is null || _closed) return;
        _persistTimer.Schedule(PersistDelay, PersistNow);
    }

    /// <summary>Writes (or, for an empty script, deletes) the autosave copy now. Called on tab change and exit.</summary>
    public void FlushPersist()
    {
        _persistTimer.Cancel();
        PersistNow();
    }

    private void PersistNow()
    {
        if (_hooks.Store is not { } store) return;
        lock (_persistGate)
        {
            if (_closed) return;
            try
            {
                if (ShouldPersist) store.Save(Id, Connection.Id, Text, null);
                else store.Delete(Id);
            }
            catch (Exception)
            {
                // best effort: losing the autosave must never disturb editing
            }
        }
    }

    /// <summary>The tab was closed: stops what runs, forgets the autosave copy, and ends the timers.</summary>
    public void Close()
    {
        _closed = true;
        _persistTimer.Cancel();
        _warnTimer.Cancel();
        _runCts?.Cancel();
        _moreCts?.Cancel();
        lock (_persistGate)
        {
            try { _hooks.Store?.Delete(Id); }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine("PartiQL tab: discarding the autosave failed: " + e.Message); }
        }
    }
}
