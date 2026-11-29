using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Editing;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// The editing commands of the script editor: line commands (move, duplicate, delete, block comment, next occurrence),
/// font zoom, the right-click menu and the caret highlights. The text logic is in <see cref="LineEdits"/>; this applies it
/// to the editor as one undo step each.
/// </summary>
public partial class ScriptTabView
{
    private CaretHighlights? _highlights;

    private void InitEditing()
    {
        _highlights = new CaretHighlights(Editor.TextArea, () => _vm?.Connection.Kind);
        // Tunnel: before the scroll viewer of the editor scrolls on the wheel.
        Editor.AddHandler(PointerWheelChangedEvent, OnEditorWheel, RoutingStrategies.Tunnel);
    }

    private void ApplyHighlightTheme(Func<string, IBrush?> token) =>
        _highlights?.ApplyTheme(token("DbxHover"), token("DbxPressed"), token("DbxBorderStrong"));

    /// <summary>Runs a command of <see cref="ScriptTabKeys.IsEditorCommand"/>; false when it does not apply here.</summary>
    private bool RunEditorCommand(ScriptKeyAction action)
    {
        if (RunCursorLineCommand(action)) return true;
        if (!ScriptTabKeys.KeepsCursors(action)) CollapseCursors();
        var text = Editor.Document.Text;
        var (anchor, caret) = AnchorAndCaret();
        switch (action)
        {
            case ScriptKeyAction.ToggleBlockComment: Apply(LineEdits.ToggleBlockComment(text, anchor, caret)); return true;
            case ScriptKeyAction.DuplicateLinesDown: Apply(LineEdits.Duplicate(text, anchor, caret, down: true)); return true;
            case ScriptKeyAction.DuplicateLinesUp: Apply(LineEdits.Duplicate(text, anchor, caret, down: false)); return true;
            case ScriptKeyAction.MoveLinesUp: Apply(LineEdits.Move(text, anchor, caret, up: true)); return true;
            case ScriptKeyAction.MoveLinesDown: Apply(LineEdits.Move(text, anchor, caret, up: false)); return true;
            case ScriptKeyAction.DeleteLines: Apply(LineEdits.Delete(text, anchor, caret)); return true;
            case ScriptKeyAction.SelectNextOccurrence:
            case ScriptKeyAction.SelectPreviousOccurrence:
            case ScriptKeyAction.SelectAllOccurrences:
            case ScriptKeyAction.AddCursorAbove:
            case ScriptKeyAction.AddCursorBelow:
            case ScriptKeyAction.CursorsAtLineEnds:
                RunCursorCommand(action);
                return true;
            case ScriptKeyAction.ZoomIn: EditorZoom.Apply(SettingsService.Instance, 1); return true;
            case ScriptKeyAction.ZoomOut: EditorZoom.Apply(SettingsService.Instance, -1); return true;
            case ScriptKeyAction.ZoomReset: EditorZoom.Apply(SettingsService.Instance, 0); return true;
            case ScriptKeyAction.Fold: return FoldAtCaret();
            case ScriptKeyAction.Unfold: return UnfoldAtCaret();
            default: return false;
        }
    }

    // The selection as AvaloniaEdit keeps it: the caret is one end, the anchor the other.
    private (int Anchor, int Caret) AnchorAndCaret()
    {
        var caret = Editor.CaretOffset;
        if (Editor.TextArea.Selection.IsEmpty || Editor.TextArea.Selection.SurroundingSegment is not { } segment) return (caret, caret);
        return (caret == segment.Offset ? segment.EndOffset : segment.Offset, caret);
    }

    private void Apply(EditorEdit? edit)
    {
        if (edit is not { } e) return;
        var document = Editor.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            using (document.RunUpdate()) document.Replace(e.Start, e.Length, e.Text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }
        var length = document.TextLength;
        var anchor = Math.Clamp(e.Anchor, 0, length);
        var caret = Math.Clamp(e.Caret, 0, length);
        Editor.TextArea.ClearSelection();
        Editor.CaretOffset = caret;
        if (anchor != caret)
            Editor.TextArea.Selection = Selection.Create(Editor.TextArea, anchor, caret);
        Editor.TextArea.Caret.BringCaretToView();
    }

    // Ctrl+wheel: the editor font, one pixel a notch (the plain wheel still scrolls).
    private void OnEditorWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || e.Delta.Y == 0) return;
        EditorZoom.Apply(SettingsService.Instance, e.Delta.Y > 0 ? 1 : -1);
        e.Handled = true;
    }

    // ---- the right-click menu ----

    // What depends on the editor at the moment the menu opens: "Run selection" or "Run statement", and the clipboard items.
    private void OnEditorMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var selected = !Editor.TextArea.Selection.IsEmpty;
        MenuRun.Header = selected ? "Run selection" : "Run statement";
        MenuPlan.Header = selected ? "Explain plan of the selection" : "Explain plan";
        // With several cursors the menu acts like Ctrl+X / Ctrl+C: bare carets cut or copy their lines.
        var several = SeveralCursors() is not null;
        MenuCut.IsEnabled = (selected || several) && !Editor.IsReadOnly;
        MenuCopy.IsEnabled = selected || several;
        MenuSelectAll.IsEnabled = Editor.Document.TextLength > 0;
        MenuSelectOccurrences.IsEnabled = Editor.Document.TextLength > 0;
        UpdateGoToDefinitionItem();
        var foldable = _folding?.AllFoldings.Any() == true;
        MenuFoldAll.IsEnabled = foldable;
        MenuUnfoldAll.IsEnabled = foldable;
    }

    private void OnMenuToggleComment(object? sender, RoutedEventArgs e) => CommentLines(null);

    private void OnMenuBlockComment(object? sender, RoutedEventArgs e) => RunEditorCommand(ScriptKeyAction.ToggleBlockComment);

    private void OnMenuCut(object? sender, RoutedEventArgs e)
    {
        if (SeveralCursors() is not { } cursors) Editor.Cut();
        else if (!Editor.IsReadOnly) CutAtCursors(cursors);
    }

    private void OnMenuCopy(object? sender, RoutedEventArgs e)
    {
        if (SeveralCursors() is { } cursors) SetClipboard(MultiEdits.Copy(Editor.Document.Text, cursors));
        else Editor.Copy();
    }

    private void OnMenuPaste(object? sender, RoutedEventArgs e)
    {
        if (SeveralCursors() is not { } cursors) Editor.Paste();
        else if (!Editor.IsReadOnly) PasteAtCursors(cursors);
    }

    private void OnMenuSelectAll(object? sender, RoutedEventArgs e) => Editor.SelectAll();

    // The menu closes before the item runs: the editor gets its focus (and caret) back for the next key.
    private void OnEditorMenuClosed(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => Editor.TextArea.Focus());

    // ---- the no-WHERE band ----

    // The band asks with "Don't run" focused (Enter or Esc keep the safe choice); once answered the editor has the focus again.
    private void OnWriteCheckChanged(ScriptTabViewModel vm)
    {
        if (vm.HasWriteCheck) Dispatcher.UIThread.Post(() => WriteCheckSafe.Focus(), DispatcherPriority.Loaded);
        else Editor.TextArea.Focus();
    }

    // ---- the parameters band ----

    // The band opens with the first value box focused and its text selected (a remembered value is replaced by typing).
    private void OnParameterPromptChanged(ScriptTabViewModel vm)
    {
        if (vm.HasParameterPrompt) Dispatcher.UIThread.Post(FocusFirstParameter, DispatcherPriority.Loaded);
        else Editor.TextArea.Focus();
    }

    private void FocusFirstParameter()
    {
        if (ParameterRows.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("paramValue")) is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
        else ParameterAccept.Focus();
    }

    // Enter accepts from anywhere in the band but a button (it presses itself) or an open dropdown; Esc cancels.
    private void OnParameterBandKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is not { HasParameterPrompt: true } vm) return;
        var dropDown = e.Source is ComboBox { IsDropDownOpen: true };
        if (e.Key == Key.Escape && !dropDown)
        {
            vm.CancelParameters();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && !dropDown && e.Source is not Button)
        {
            vm.AcceptParameters();
            e.Handled = true;
        }
    }
}
