using AvaloniaEdit.Rendering;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// The statement marks of the editor: the caret cue (what Ctrl+Enter runs) and the marks of the last run. The ranges and what a
// click does live in the view-model; this only hands them to the renderer.
public partial class ScriptTabView
{
    private void RefreshMarks()
    {
        if (_vm is null)
        {
            if (_marks.HasMarks) _marks.Clear();
        }
        else
        {
            var marks = _vm.RunMarks;
            var selected = _vm.SelectedResult is { } result ? marks.FirstOrDefault(m => ReferenceEquals(m.Result, result)) : null;
            _marks.Set(marks, selected, _vm.CaretStatement);
        }
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        ScheduleRuler();
    }

    // The run glyph of the caret cue: the same run as Ctrl+Enter, for exactly the statement the cue shows.
    private void OnRunCueRequested()
    {
        if (_vm is { CanRun: true } vm) _ = RunSafe(vm, vm.RunCueStatementAsync);
    }

    private void OnRunMarkClicked(RunMark mark) => _vm?.SelectMark(mark);
}
