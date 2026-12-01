using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>A statement of the last run as the editor marks it: where it is in the text now, and what it gave.</summary>
public sealed record RunMark(StatementResultViewModel Result, int Start, int End)
{
    private const int MaxTipLength = 300;

    public bool IsError => Result.HasError;

    /// <summary>"60 rows · 12 ms" for a statement that worked, the error (shortened) for one that failed.</summary>
    public string ToolTip => Result.Error is { } error
        ? error.Length > MaxTipLength ? error[..MaxTipLength].TrimEnd() + "…" : error
        : Result.StatusText;
}

/// <summary>
/// The marks of the editor: the statement Ctrl+Enter would run (the caret cue) and the statements of the last run. The run marks
/// follow the edits of the script like anchors, and go only when their own statement is edited.
/// </summary>
public sealed partial class ScriptTabViewModel
{
    /// <summary>Tooltip (and accessible name) of the run glyph of the caret cue.</summary>
    public static string RunCueTip => "Run this statement" + KeyHint.Suffix("script.run-statement");

    private const int MaxTrackedChanges = 10_000;

    private readonly TextRangeTracker<StatementResultViewModel> _markRanges = new();
    private readonly List<TextChange> _changesSinceRun = [];   // edits made while a run adds its results (they point into its text)
    private bool _changesOverflowed;
    private readonly Debouncer _caretTimer = new();
    private int _caretGeneration;

    /// <summary>
    /// The statement Ctrl+Enter runs for the caret (start inclusive, end exclusive), or null when there is a selection (the
    /// selection runs), the script is empty or holds a single statement (no cue needed). Follows the caret after
    /// <see cref="CaretStatementDelay"/>, computed off the UI thread.
    /// </summary>
    [ObservableProperty] private (int Start, int End)? _caretStatement;

    /// <summary>How long the caret must rest before the cue moves (it is not recomputed on every key of a burst).</summary>
    public TimeSpan CaretStatementDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>The editor's folded ranges while the tab is behind another (the view keeps them here, then takes them back).</summary>
    public ScriptFoldState? FoldState { get; set; }

    /// <summary>Where the statements of the last run are in the text now; a statement edited since is not in it.</summary>
    public IReadOnlyList<RunMark> RunMarks
    {
        get
        {
            var marks = new List<RunMark>();
            foreach (var result in Results)
                if (_markRanges.TryGet(result, out var range)) marks.Add(new RunMark(result, range.Start, range.End));
            return marks;
        }
    }

    /// <summary>Where the statement of <paramref name="result"/> is in the text now; null when it was edited since the run.</summary>
    public (int Start, int End)? CurrentRangeOf(StatementResultViewModel result)
    {
        return _markRanges.TryGet(result, out var range) ? range : null;
    }

    /// <summary>A click on a run mark: its result tab comes to the front.</summary>
    public void SelectMark(RunMark mark)
    {
        if (!Results.Contains(mark.Result)) return;
        if (mark.Result.IsQuiet) SelectedResult = mark.Result;   // no tab of its own: at least the statement is the selected one
        else SelectedResultTab = mark.Result;
    }

    /// <summary>The run glyph of the caret cue: runs exactly the statement the cue shows (Ctrl+Enter without a selection).</summary>
    public Task RunCueStatementAsync()
    {
        if (CaretStatement is not { } cue || Selection is { } sel && sel.End != sel.Start) return RunStatementAsync();
        var at = ScriptSplitter.StatementAtCaret(Text, Connection.Kind, cue.Start);
        return at is null ? RunStatementAsync() : RunAsync([at]);
    }

    /// <summary>The statement the caret cue shows for a caret at <paramref name="caret"/>: null for an empty or single-statement script.</summary>
    public static (int Start, int End)? CaretStatementFor(string text, DbKind kind, int caret) =>
        text.Length == 0 || ScriptSplitter.StatementAtCaretWithScope(text, kind, caret) is not { IsWholeScript: false } found
            ? null
            : (found.Statement.Start, found.Statement.End);

    /// <summary>Computes <see cref="CaretStatement"/> now, on the calling thread (tests, and an editor attaching).</summary>
    public void RefreshCaretStatementNow()
    {
        _caretTimer.Cancel();
        _caretGeneration++;
        CaretStatement = HasSelection() ? null : CaretStatementFor(Text, Connection.Kind, CaretOffset);
    }

    private bool HasSelection() => Selection is { } sel && sel.End != sel.Start;

    private void ScheduleCaretStatement()
    {
        if (_closed) return;
        var generation = ++_caretGeneration;
        if (HasSelection())
        {
            _caretTimer.Cancel();
            CaretStatement = null;
            return;
        }
        var text = Text;
        var caret = CaretOffset;
        var kind = Connection.Kind;
        var context = SynchronizationContext.Current;
        _caretTimer.Schedule(CaretStatementDelay, () =>
        {
            var range = CaretStatementFor(text, kind, caret);
            void Apply()
            {
                if (generation == Volatile.Read(ref _caretGeneration) && !_closed) CaretStatement = range;
            }
            if (context is null) Apply();
            else context.Post(_ => Apply(), null);
        });
    }

    partial void OnCaretOffsetChanged(int value) => ScheduleCaretStatement();

    partial void OnTextChanged(string? oldValue, string newValue)
    {
        // Only diff the texts when something follows them: a keystroke on a big script without marks costs nothing.
        var tracking = _markRanges.Count > 0 || IsRunning || CaretStatement is not null;
        if (tracking && TextChange.Between(oldValue ?? "", newValue) is { } change)
        {
            _markRanges.Apply(change, newValue);
            if (IsRunning)
            {
                if (_changesSinceRun.Count < MaxTrackedChanges) _changesSinceRun.Add(change);
                else _changesOverflowed = true;
            }
            // The cue moves with the text at once; the debounced pass then finds the statement the caret is in now.
            if (CaretStatement is { } cue) CaretStatement = change.Map(cue.Start, cue.End);
        }
        ScheduleCaretStatement();
    }

    private void OnResultsChangedForMarks(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            // A new run: its results point into the text as it is now.
            _markRanges.Clear();
            _changesSinceRun.Clear();
            _changesOverflowed = false;
            return;
        }
        if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is null || _changesOverflowed) return;
        foreach (StatementResultViewModel result in e.NewItems)
        {
            if (!result.HasRange) continue;
            (int Start, int End)? range = (result.StartOffset, result.EndOffset);
            // The text may have been edited while the run went on: bring the range from the run's text to the current one.
            foreach (var change in _changesSinceRun)
                if (range is { } r) range = change.Map(r.Start, r.End);
            if (range is { } current) _markRanges.Set(result, current.Start, current.End);
        }
    }

    private void CloseMarks()
    {
        _caretTimer.Dispose();
        _markRanges.Clear();
    }
}
