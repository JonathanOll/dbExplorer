using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

// Error positions in the editor: the wavy underline under the token a failed statement points at, its tooltip, and the
// "Go to error" action of the error card.
public partial class ScriptTabView
{
    private readonly ErrorSquiggleRenderer _squiggle = new();
    private ScriptTabViewModel? _squiggleVm;
    private bool _squiggleTipOpen;

    private void InitErrorSquiggle()
    {
        var textView = Editor.TextArea.TextView;
        textView.BackgroundRenderers.Add(_squiggle);
        textView.PointerMoved += OnSquigglePointerMoved;
        textView.PointerExited += (_, _) => CloseSquiggleTip();
        ActualThemeVariantChanged += (_, _) => ApplySquiggleBrush();
        DataContextChanged += (_, _) => FollowSquiggle(DataContext as ScriptTabViewModel);
        AttachedToVisualTree += (_, _) =>
        {
            ApplySquiggleBrush();
            FollowSquiggle(DataContext as ScriptTabViewModel);
        };
        DetachedFromVisualTree += (_, _) => FollowSquiggle(null);
    }

    private void ApplySquiggleBrush()
    {
        _squiggle.Brush = this.TryFindResource("DbxError", ActualThemeVariant, out var value) ? value as IBrush : null;
        Editor.TextArea.TextView.InvalidateLayer(_squiggle.Layer);
    }

    private void FollowSquiggle(ScriptTabViewModel? next)
    {
        if (ReferenceEquals(_squiggleVm, next)) return;
        if (_squiggleVm is not null) _squiggleVm.Results.CollectionChanged -= OnSquiggleResultsChanged;
        _squiggleVm = next;
        _squiggle.Clear();
        if (next is null) return;
        next.Results.CollectionChanged += OnSquiggleResultsChanged;
        // A tab shown again keeps its underline while the text is the one that ran; after Attach has put that text in.
        Dispatcher.UIThread.Post(ShowErrorSquiggle, DispatcherPriority.Loaded);
    }

    private void OnSquiggleResultsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add) ShowErrorSquiggle();
        else _squiggle.Clear();
    }

    private void ShowErrorSquiggle()
    {
        if (_squiggleVm is not { ResultsMatchText: true } vm || Editor.Text != vm.Text) return;
        if (vm.Results.LastOrDefault(r => r.HasErrorPosition) is not { ErrorStart: { } start, ErrorEnd: { } end, Error: { } message }) return;
        _squiggle.Set(Editor.TextArea.TextView, start, end - start, message);
    }

    private void OnSquigglePointerMoved(object? sender, PointerEventArgs e)
    {
        var textView = Editor.TextArea.TextView;
        if (_squiggle.Message is { } message && _squiggle.HitTest(textView, e.GetPosition(textView)))
        {
            if (_squiggleTipOpen) return;
            ToolTip.SetTip(textView, message);
            ToolTip.SetIsOpen(textView, true);
            _squiggleTipOpen = true;
        }
        else CloseSquiggleTip();
    }

    private void CloseSquiggleTip()
    {
        if (!_squiggleTipOpen) return;
        _squiggleTipOpen = false;
        var textView = Editor.TextArea.TextView;
        ToolTip.SetIsOpen(textView, false);
        ToolTip.SetTip(textView, null);
    }

    private void OnGoToErrorClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is { } vm && (sender as Control)?.DataContext is StatementResultViewModel result) vm.GoToError(result);
    }
}
