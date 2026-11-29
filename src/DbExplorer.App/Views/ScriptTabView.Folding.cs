using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Folding;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

// Code folding: the ranges come from SqlFolding (Core), computed off the UI thread a short pause after the last edit, and are
// handed to AvaloniaEdit's FoldingManager, which matches them by start offset: a fold stays folded when the text around it
// changes. The gutter chevrons and the "… N lines" pill are ours (FoldMargin, FoldPillGenerator).
public partial class ScriptTabView
{
    private static readonly TimeSpan FoldPause = TimeSpan.FromMilliseconds(350);

    private FoldingManager? _folding;
    private FoldMargin? _foldMargin;
    private FoldPillGenerator? _foldPills;
    private DispatcherTimer? _foldTimer;
    private int _foldGeneration;   // bumped by every edit: a computation started before it is dropped

    /// <summary>The folding manager of the editor (for tests).</summary>
    internal FoldingManager? Folding => _folding;

    private void InitFolding()
    {
        var area = Editor.TextArea;
        _folding = FoldingManager.Install(area);
        // AvaloniaEdit's boxed +/- margin goes; its element generator stays, it connects the manager to the text view.
        foreach (var margin in area.LeftMargins.OfType<FoldingMargin>().ToList()) area.LeftMargins.Remove(margin);
        _foldMargin = new FoldMargin { Manager = _folding };
        _foldMargin.Toggled += OnFoldsToggled;
        area.LeftMargins.Add(_foldMargin);   // the last margin: the chevrons sit right before the text
        _foldPills = new FoldPillGenerator(_folding);
        _foldPills.Unfolded += OnFoldsToggled;
        area.TextView.ElementGenerators.Insert(0, _foldPills);
        area.PointerEntered += (_, _) => _foldMargin.ShowOpen = true;
        area.PointerExited += (_, _) => _foldMargin.ShowOpen = false;
        _foldTimer = new DispatcherTimer { Interval = FoldPause };
        _foldTimer.Tick += (_, _) =>
        {
            _foldTimer.Stop();
            ComputeFoldsInBackground();
        };
        Editor.Document.Changed += (_, _) =>
        {
            _foldGeneration++;
            _foldTimer.Stop();
            _foldTimer.Start();
        };
    }

    private void ApplyFoldingTheme(Func<string, IBrush?> token)
    {
        if (_foldMargin is null || _foldPills is null) return;
        _foldMargin.OpenBrush = token("DbxTextDim");
        _foldMargin.FoldedBrush = token("DbxIcon");
        _foldMargin.HoverBrush = token("DbxHover");
        _foldPills.TextBrush = token("DbxTextDim");
        _foldPills.PillBrush = token("DbxHover");
        _foldMargin.InvalidateVisual();
        Editor.TextArea.TextView.Redraw();   // the pills are text elements: they take the new brushes when rebuilt
    }

    private void ComputeFoldsInBackground()
    {
        if (_folding is null) return;
        var text = Editor.Document.Text;
        var kind = _vm?.Connection.Kind ?? DbKind.SqlServer;
        var generation = _foldGeneration;
        _ = Task.Run(() => SqlFolding.Compute(text, kind)).ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully && generation == _foldGeneration) ApplyFolds(text, task.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Recomputes the fold ranges now, on the UI thread (a tab attaching, tests).</summary>
    internal void UpdateFoldsNow()
    {
        _foldTimer?.Stop();
        var text = Editor.Document.Text;
        ApplyFolds(text, SqlFolding.Compute(text, _vm?.Connection.Kind ?? DbKind.SqlServer));
    }

    private void ApplyFolds(string text, IReadOnlyList<SqlFold> folds)
    {
        if (_folding is null || Editor.Document.TextLength != text.Length) return;
        var document = Editor.Document;
        var ranges = new List<NewFolding>(folds.Count);
        foreach (var fold in folds)
        {
            if (fold.End > document.TextLength) break;
            var hidden = document.GetLineByOffset(fold.End).LineNumber - document.GetLineByOffset(fold.Start).LineNumber;
            ranges.Add(new NewFolding(fold.Start, fold.End) { Name = hidden == 1 ? "… 1 line" : $"… {hidden} lines" });
        }
        _folding.UpdateFoldings(ranges, -1);
        OnFoldsToggled();
    }

    // Folding changes the line heights: the gutter, the marks and the ruler follow.
    private void OnFoldsToggled()
    {
        _foldMargin?.InvalidateVisual();
        _marks.Margin.InvalidateVisual();
        ScheduleRuler();
    }

    /// <summary>Ctrl+Shift+[: folds the innermost open range around the caret line.</summary>
    internal bool FoldAtCaret()
    {
        if (_folding is null) return false;
        var caret = Editor.CaretOffset;
        var line = Editor.Document.GetLineByOffset(caret);
        FoldingSection? target = null;
        foreach (var fold in _folding.AllFoldings)
        {
            if (fold.IsFolded || fold.StartOffset > line.EndOffset || fold.EndOffset < line.Offset) continue;
            if (target is null || fold.StartOffset > target.StartOffset) target = fold;
        }
        if (target is null) return false;
        target.IsFolded = true;
        // The caret must not stay in the text that is now hidden.
        if (caret > target.StartOffset && caret < target.EndOffset) Editor.CaretOffset = target.StartOffset;
        OnFoldsToggled();
        return true;
    }

    /// <summary>Ctrl+Shift+]: unfolds the folded ranges that start on the caret line or hold the caret.</summary>
    internal bool UnfoldAtCaret()
    {
        if (_folding is null) return false;
        var caret = Editor.CaretOffset;
        var line = Editor.Document.GetLineByOffset(caret);
        var any = false;
        foreach (var fold in _folding.AllFoldings)
        {
            if (!fold.IsFolded) continue;
            var onLine = fold.StartOffset >= line.Offset && fold.StartOffset <= line.EndOffset;
            if (!onLine && !(fold.StartOffset <= caret && caret <= fold.EndOffset)) continue;
            fold.IsFolded = false;
            any = true;
        }
        if (any) OnFoldsToggled();
        return any;
    }

    /// <summary>Ctrl+K, Ctrl+0 / Ctrl+K, Ctrl+J: every range folded, or none.</summary>
    internal void SetAllFolded(bool folded)
    {
        if (_folding is null) return;
        foreach (var fold in _folding.AllFoldings) fold.IsFolded = folded;
        // A folded range can hide the caret: it goes to the start of the outermost one that holds it.
        if (folded && _folding.GetFoldingsContaining(Editor.CaretOffset).Where(f => f.StartOffset < Editor.CaretOffset)
                .OrderBy(f => f.StartOffset).FirstOrDefault() is { } outer)
            Editor.CaretOffset = outer.StartOffset;
        OnFoldsToggled();
    }

    // The tab control recreates this view when the tab comes back: the folds are kept on the view-model, for the same text.
    private void SaveFolds(ScriptTabViewModel vm)
    {
        if (_folding is null) return;
        vm.FoldState = new ScriptFoldState(Editor.Document.Text, _folding.AllFoldings.Where(f => f.IsFolded).Select(f => f.StartOffset).ToArray());
    }

    private void RestoreFolds(ScriptTabViewModel vm)
    {
        if (_folding is null) return;
        _folding.Clear();
        UpdateFoldsNow();
        if (vm.FoldState is not { } state || state.Text != Editor.Document.Text || state.FoldedStarts.Count == 0) return;
        var starts = state.FoldedStarts.ToHashSet();
        foreach (var fold in _folding.AllFoldings)
            if (starts.Contains(fold.StartOffset)) fold.IsFolded = true;
        OnFoldsToggled();
    }

    private void OnMenuFoldAll(object? sender, RoutedEventArgs e) => SetAllFolded(true);

    private void OnMenuUnfoldAll(object? sender, RoutedEventArgs e) => SetAllFolded(false);
}
