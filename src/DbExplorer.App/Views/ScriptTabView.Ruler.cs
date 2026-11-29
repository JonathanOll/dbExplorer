using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Search;

namespace DbExplorer.App.Views;

// The overview ruler beside the vertical scrollbar: the marks are gathered here (run results, error, caret statement,
// occurrences, find matches, cursors) as document lines, at most once per dispatcher pass however many sources changed.
public partial class ScriptTabView
{
    /// <summary>More find matches than this and the ruler shows only the first ones: past that they are a solid stripe anyway.</summary>
    private const int MaxRulerMatches = 2000;

    private SearchPanel? _searchPanel;
    private bool _rulerPending;

    private void InitRuler(SearchPanel searchPanel)
    {
        _searchPanel = searchPanel;
        Ruler.TextView = Editor.TextArea.TextView;
        Ruler.ScrollRequested += top =>
        {
            var textView = Editor.TextArea.TextView;
            // The clicked point goes to the middle of the editor, like a jump to a line.
            var offset = Math.Max(0, top - textView.Bounds.Height / 2);
            Editor.ScrollToVerticalOffset(offset);
        };
        searchPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == SearchPanel.SearchPatternProperty || e.Property == SearchPanel.MatchCaseProperty
                || e.Property == SearchPanel.WholeWordsProperty || e.Property == SearchPanel.UseRegexProperty
                || e.Property.Name == nameof(SearchPanel.IsOpened) || e.Property.Name == nameof(SearchPanel.IsClosed))
                ScheduleRuler();
        };
        _highlights!.OccurrencesChanged += ScheduleRuler;
        Editor.TextArea.Caret.PositionChanged += (_, _) => ScheduleRuler();
        Editor.Document.Changed += (_, _) => ScheduleRuler();
    }

    private void ApplyRulerTheme(Func<string, IBrush?> token)
    {
        Ruler.OkBrush = token("DbxSuccess");
        Ruler.ErrorBrush = token("DbxError");
        Ruler.AccentBrush = token("DbxAccent");
        Ruler.DimBrush = token("DbxBorderStrong");
        Ruler.InvalidateVisual();
    }

    /// <summary>Gathers the marks again after the current work (several changes in one pass cost one gathering).</summary>
    private void ScheduleRuler()
    {
        if (_rulerPending) return;
        _rulerPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rulerPending = false;
            RefreshRuler();
        }, DispatcherPriority.Background);
    }

    /// <summary>Gathers the marks now (tests).</summary>
    internal void RefreshRuler()
    {
        var document = Editor.Document;
        var marks = new List<RulerMark>();
        void Add(int start, int end, RulerMarkKind kind)
        {
            start = Math.Clamp(start, 0, document.TextLength);
            end = Math.Clamp(end, start, document.TextLength);
            var first = document.GetLineByOffset(start).LineNumber;
            var last = document.GetLineByOffset(Math.Max(start, end - 1)).LineNumber;
            marks.Add(new RulerMark(first, Math.Max(first, last), kind));
        }

        if (_vm is { } vm)
        {
            foreach (var mark in vm.RunMarks) Add(mark.Start, mark.End, mark.IsError ? RulerMarkKind.RunError : RulerMarkKind.RunOk);
            if (vm.CaretStatement is { } cue) Add(cue.Start, cue.End, RulerMarkKind.CaretStatement);
        }
        if (_squiggle.Offset is { } error) Add(error, error, RulerMarkKind.ErrorPosition);
        if (_highlights is { } highlights)
            foreach (var (start, end) in highlights.Occurrences.Spans) Add(start, end, RulerMarkKind.Occurrence);
        if (Cursors is { } cursors)
            foreach (var cursor in cursors.Items) Add(cursor.Caret, cursor.Caret, RulerMarkKind.Cursor);
        AddSearchMatches(document, Add);
        Ruler.SetMarks(marks);
    }

    private void AddSearchMatches(TextDocument document, Action<int, int, RulerMarkKind> add)
    {
        if (_searchPanel is not { IsOpened: true } panel || string.IsNullOrEmpty(panel.SearchPattern)) return;
        try
        {
            var strategy = SearchStrategyFactory.Create(panel.SearchPattern, !panel.MatchCase, panel.WholeWords,
                panel.UseRegex ? SearchMode.RegEx : SearchMode.Normal);
            var count = 0;
            foreach (var match in strategy.FindAll(document, 0, document.TextLength))
            {
                add(match.Offset, match.EndOffset, RulerMarkKind.SearchMatch);
                if (++count >= MaxRulerMatches) break;
            }
        }
        catch (SearchPatternException)
        {
            // a regex being typed: no marks until it is valid
        }
    }
}
