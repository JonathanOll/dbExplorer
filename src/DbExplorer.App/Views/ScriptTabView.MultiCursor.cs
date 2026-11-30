using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using DbExplorer.App.Settings;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// Several cursors in the script editor. AvaloniaEdit has one caret: it keeps showing the primary cursor and its selection,
/// <see cref="MultiCaretRenderer"/> paints the others, and while there are several the keys that edit or move are applied
/// here to all of them through the Core model (<see cref="MultiSelection"/>, <see cref="MultiEdits"/>, <see cref="MultiCaretMoves"/>),
/// each as one undo step: typing, deleting, Enter, Tab, the arrows, Home / End, the clipboard (keys and right-click menu), the
/// line commands (move, duplicate, delete, comments) and an accepted completion. Undo and redo bring the cursors back
/// (<see cref="MultiCursorHistory"/>). Alt+click or middle-click adds or removes a cursor; Alt+drag or middle-drag makes one
/// per line of a column selection. Anything else that moves the caret or changes the text (a click, a search, Ctrl+A,
/// PageUp / PageDown, Ctrl+Home / End, the view-model) goes back to one cursor: there is no sensible place for the others.
/// </summary>
public partial class ScriptTabView
{
    private MultiCaretRenderer? _multiRenderer;
    private MultiSelection? _multi;
    private bool _applyingMulti;
    private bool _lastMultiWasTyping;
    // The closers auto-pairing added at the cursors: only those are stepped over, or removed with their opener.
    private readonly List<TextAnchor> _multiClosers = [];
    // For undo and redo: the cursors around each multi-cursor edit; the version right after the last one (typing continues it).
    private readonly MultiCursorHistory _history = new();
    private ITextSourceVersion? _lastMultiVersion;
    private bool _steppingHistory;
    // Up / Down: the visual column each cursor wants, kept across shorter lines until another key or edit.
    private IReadOnlyList<int>? _verticalColumns;
    // Alt is held on a click: the cursors before it, and where the press was (a drag makes a column selection instead).
    private (Point At, MultiSelection Before)? _altPress;
    // The middle button is down: AvaloniaEdit ignores it, so the click and the column selection of a drag are made here.
    private (Point At, TextViewPosition Start, MultiSelection Before, bool Dragged)? _middlePress;

    /// <summary>The cursors while there are several; null with one (tests and the status badge read it).</summary>
    internal MultiSelection? Cursors => _multi;

    // Before the completion and the pairing: while there are several cursors, typed text is handled here only.
    private void InitMultiCursor()
    {
        var area = Editor.TextArea;
        _multiRenderer = new MultiCaretRenderer(area);
        area.TextEntering += OnMultiTextEntering;
        area.Caret.PositionChanged += (_, _) => OnForeignMove();
        area.SelectionChanged += (_, _) => OnForeignMove();
        area.Document.Changing += OnMultiDocumentChanging;
        area.DocumentChanged += (_, _) =>
        {
            if (area.Document is { } document) document.Changing += OnMultiDocumentChanging;
            DropCursors();
        };
        area.LostFocus += (_, _) => _multiRenderer.RestartBlink();
        area.GotFocus += (_, _) => _multiRenderer.RestartBlink();
        area.AddHandler(PointerPressedEvent, OnMultiPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        area.AddHandler(PointerReleasedEvent, OnMultiPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        area.AddHandler(PointerMovedEvent, OnMiddlePointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        area.PointerCaptureLost += (_, _) => _middlePress = null;
    }

    // ---- the state ----

    // The cursors as they are now: the several ones, a column selection turned into one cursor a line, or the editor's own.
    private MultiSelection CurrentCursors()
    {
        if (_multi is { } multi) return multi;
        if (Editor.TextArea.Selection is RectangleSelection rectangle && FromRectangle(rectangle) is { } column) return column;
        var (anchor, caret) = AnchorAndCaret();
        return MultiSelection.Single(new TextSelection(anchor, caret));
    }

    private MultiSelection? FromRectangle(RectangleSelection rectangle)
    {
        var segments = rectangle.Segments.ToList();
        if (segments.Count < 2) return null;
        var backward = rectangle.EndPosition.VisualColumn < rectangle.StartPosition.VisualColumn;
        var items = segments.Select(s => TextSelection.Range(s.StartOffset, s.EndOffset, backward)).ToList();
        // The primary is the line the caret is on: the last line when dragged down, the first when dragged up.
        var primary = rectangle.EndPosition.Line >= rectangle.StartPosition.Line ? items.Count - 1 : 0;
        return MultiSelection.Create(items, primary);
    }

    /// <summary>Shows the cursors: the primary as the editor's caret and selection, the others painted; one cursor ends the multi mode.</summary>
    private void ShowCursors(MultiSelection cursors)
    {
        var area = Editor.TextArea;
        cursors = cursors.Clamp(Editor.Document.TextLength);
        var primary = cursors.Primary;
        _verticalColumns = null;
        _applyingMulti = true;
        try
        {
            area.ClearSelection();
            area.Caret.Offset = primary.Caret;
            if (!primary.IsEmpty) area.Selection = Selection.Create(area, primary.Anchor, primary.Caret);
        }
        finally
        {
            _applyingMulti = false;
        }
        var several = cursors.Count > 1;
        if (several && _multi is null) _completion?.Close();   // the completion list is for one cursor
        _multi = several ? cursors : null;
        if (!several) _multiClosers.Clear();
        _multiRenderer?.Set(_multi);
        UpdateCursorBadge();
        ScheduleRuler();
        area.Caret.BringCaretToView();
    }

    /// <summary>Back to the primary cursor alone (Esc, the commands that work on one selection).</summary>
    private void CollapseCursors()
    {
        if (_multi is { } multi) ShowCursors(MultiSelection.Single(multi.Primary));
    }

    // Forgets the other cursors without touching the editor (it already shows what the user did).
    private void DropCursors()
    {
        _lastMultiWasTyping = false;
        if (_multi is null) return;
        _multi = null;
        _multiClosers.Clear();
        _multiRenderer?.Set(null);
        ScheduleRuler();
        UpdateCursorBadge();
    }

    private void OnForeignMove()
    {
        if (_applyingMulti || _altPress is not null) return;
        _lastMultiWasTyping = false;
        if (_multi is { } multi && (Editor.CaretOffset != multi.Primary.Caret || SelectionDiffers(multi.Primary))) DropCursors();
        else _multiRenderer?.RestartBlink();
    }

    private bool SelectionDiffers(TextSelection primary)
    {
        var (anchor, caret) = AnchorAndCaret();
        return primary.IsEmpty ? anchor != caret : (anchor, caret) != (primary.Anchor, primary.Caret);
    }

    private void OnMultiDocumentChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (_applyingMulti) return;
        DropCursors();
        if (!_steppingHistory) _history.Edited();
    }

    private void UpdateCursorBadge()
    {
        CursorBadge.IsVisible = _multi is not null;
        if (_multi is { } multi) CursorBadgeText.Text = multi.Summary;
    }

    // ---- edits ----

    private PairingContext Pairing() => new(
        _vm?.Connection.Kind ?? DbKind.SqlServer,
        SettingsService.Instance.Current.Editor.AutoCloseBrackets,
        offset => _multiClosers.Any(a => !a.IsDeleted && a.Offset == offset));

    /// <summary>
    /// Writes an edit made at every cursor into the document as one undo step (typing a word continues the step of the letter
    /// before it, like the editor's own typing), then shows the new cursors.
    /// </summary>
    private void ApplyCursorEdit(MultiSelection before, MultiEditResult edit, bool typing = false)
    {
        var document = Editor.Document;
        if (edit.Changes.Count > 0)
        {
            var continued = typing && _lastMultiWasTyping && _lastMultiVersion is { } last && IsCurrent(last);
            var textBefore = document.Text;
            _applyingMulti = true;
            try
            {
                if (continued) document.UndoStack.StartContinuedUndoGroup();
                else document.UndoStack.StartUndoGroup();
                try
                {
                    using (document.RunUpdate())
                        for (var i = edit.Changes.Count - 1; i >= 0; i--)
                            document.Replace(edit.Changes[i].Start, edit.Changes[i].Length, edit.Changes[i].Text);
                }
                finally
                {
                    document.UndoStack.EndUndoGroup();
                }
            }
            finally
            {
                _applyingMulti = false;
            }
            var shown = edit.Selections.Clamp(document.TextLength);
            if (continued) _history.Extend(edit.Text, shown);
            else _history.Record(textBefore, before, edit.Text, shown);
            _lastMultiVersion = document.Version;
            foreach (var at in edit.Closers)
            {
                var anchor = document.CreateAnchor(Math.Min(at, document.TextLength));
                anchor.MovementType = AnchorMovementType.AfterInsertion;   // typing inside the pair pushes the closer along
                _multiClosers.Add(anchor);
            }
            _multiClosers.RemoveAll(a => a.IsDeleted);
        }
        ShowCursors(edit.Selections);
        _lastMultiWasTyping = typing;
    }

    private bool IsCurrent(ITextSourceVersion version) =>
        Editor.Document.Version is { } now && version.BelongsToSameDocumentAs(now) && version.CompareAge(now) == 0;

    /// <summary>
    /// Ctrl+Z (undo) or Ctrl+Y / Ctrl+Shift+Z (redo), made here so the cursors of a multi-cursor edit come back with its text.
    /// A step of a one-cursor edit leaves the caret where the editor puts it. False when there is nothing to undo or redo.
    /// </summary>
    private bool StepHistory(bool undo)
    {
        if (Editor.IsReadOnly || !(undo ? Editor.CanUndo : Editor.CanRedo)) return false;
        var from = Editor.Document.Text;
        _steppingHistory = true;
        try
        {
            if (undo) Editor.Undo();
            else Editor.Redo();
        }
        finally
        {
            _steppingHistory = false;
        }
        _lastMultiWasTyping = false;
        var to = Editor.Document.Text;
        if ((undo ? _history.Undone(from, to) : _history.Redone(from, to)) is { } cursors) ShowCursors(cursors);
        return true;
    }

    private void OnMultiTextEntering(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || e.Text is not { Length: > 0 } text || Editor.IsReadOnly) return;
        if (_multi is null && Editor.TextArea.Selection is not RectangleSelection) return;
        var cursors = CurrentCursors();
        if (cursors.Count < 2) return;
        var content = Editor.Document.Text;
        e.Handled = true;
        if (text is "\n" or "\r" or "\r\n")
        {
            ApplyCursorEdit(cursors, MultiEdits.NewLine(content, cursors));
            return;
        }
        ApplyCursorEdit(cursors, MultiEdits.Type(content, cursors, text, Pairing()), typing: text.All(c => char.IsLetterOrDigit(c) || c == '_'));
        OpenCompletionAfterTyping(text);   // the editor raises TextEntered only for the text it typed itself
    }

    /// <summary>The keys that act at every cursor while there are several; true when the key was used.</summary>
    private bool HandleCursorKey(KeyEventArgs e)
    {
        var (key, modifiers) = (e.Key, e.KeyModifiers);
        if (key == Key.Z && modifiers == KeyModifiers.Control) return e.Handled = StepHistory(undo: true);
        if ((key == Key.Y && modifiers == KeyModifiers.Control) || (key == Key.Z && modifiers == (KeyModifiers.Control | KeyModifiers.Shift)))
            return e.Handled = StepHistory(undo: false);
        if (_multi is null && Editor.TextArea.Selection is not RectangleSelection) return false;
        if (ScriptTabKeys.IsModifier(key)) return false;
        // The open completion list keeps its own keys: they move in it, accept (at every cursor) or close it.
        if (_completion is not null && key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Enter or Key.Tab or Key.Escape) return false;
        var columns = _verticalColumns;
        var cursors = CurrentCursors();
        if (cursors.Count < 2) return false;
        var text = Editor.Document.Text;
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var plain = modifiers is KeyModifiers.None or KeyModifiers.Shift;
        var word = modifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift);
        var editable = !Editor.IsReadOnly;

        CaretMove? move = key switch
        {
            Key.Left when plain => CaretMove.Left,
            Key.Right when plain => CaretMove.Right,
            Key.Left when word => CaretMove.WordLeft,
            Key.Right when word => CaretMove.WordRight,
            Key.Home when plain => CaretMove.Home,
            Key.End when plain => CaretMove.End,
            _ => null,
        };
        if (key is Key.Up or Key.Down && plain)
        {
            _lastMultiWasTyping = false;
            var (moved, wanted) = MultiCaretMoves.MoveVertical(text, cursors, key == Key.Down, shift, Editor.Options.IndentationSize, columns);
            ShowCursors(moved);
            _verticalColumns = wanted;
            return e.Handled = true;
        }
        if (move is { } m)
        {
            _lastMultiWasTyping = false;
            ShowCursors(MultiCaretMoves.Move(text, cursors, m, shift));
            return e.Handled = true;
        }

        switch (key)
        {
            case Key.Escape when modifiers == KeyModifiers.None:
                ShowCursors(MultiSelection.Single(cursors.Primary));
                return e.Handled = true;
            case Key.Back when plain && editable:
                ApplyCursorEdit(cursors, MultiEdits.Backspace(text, cursors, Pairing()));
                return e.Handled = true;
            case Key.Back when modifiers == KeyModifiers.Control && editable:
                ApplyCursorEdit(cursors, MultiEdits.DeleteWord(text, cursors, left: true));
                return e.Handled = true;
            case Key.Delete when modifiers == KeyModifiers.None && editable:
                ApplyCursorEdit(cursors, MultiEdits.Delete(text, cursors));
                return e.Handled = true;
            case Key.Delete when modifiers == KeyModifiers.Control && editable:
                ApplyCursorEdit(cursors, MultiEdits.DeleteWord(text, cursors, left: false));
                return e.Handled = true;
            case Key.Enter when plain && editable:
                ApplyCursorEdit(cursors, MultiEdits.NewLine(text, cursors));
                return e.Handled = true;
            case Key.Tab when plain && editable:
                ApplyCursorEdit(cursors, MultiEdits.Indent(text, cursors, Editor.Options.IndentationString, Editor.Options.IndentationSize, outdent: shift));
                return e.Handled = true;
            case Key.C or Key.Insert when modifiers == KeyModifiers.Control:
                SetClipboard(MultiEdits.Copy(text, cursors));
                return e.Handled = true;
            case Key.X when modifiers == KeyModifiers.Control && editable:
                CutAtCursors(cursors);
                return e.Handled = true;
            case Key.V when modifiers == KeyModifiers.Control && editable:
                PasteAtCursors(cursors);
                return e.Handled = true;
        }
        return false;
    }

    // The cursors while there are several (a column selection counts); null with one.
    private MultiSelection? SeveralCursors() =>
        _multi is null && Editor.TextArea.Selection is not RectangleSelection ? null : CurrentCursors() is { Count: > 1 } c ? c : null;

    private void CutAtCursors(MultiSelection cursors)
    {
        var (result, copied) = MultiEdits.Cut(Editor.Document.Text, cursors);
        SetClipboard(copied);
        ApplyCursorEdit(cursors, result);
    }

    // ---- the line commands and the comments, at every cursor ----

    /// <summary>
    /// A line command of <see cref="ScriptTabKeys.IsEditorCommand"/> at every cursor (lines several cursors share are taken
    /// once, lines that follow each other move or go together), one undo step. False: not a line command, or one cursor.
    /// </summary>
    private bool RunCursorLineCommand(ScriptKeyAction action)
    {
        if (action is not (ScriptKeyAction.ToggleBlockComment or ScriptKeyAction.DuplicateLinesDown or ScriptKeyAction.DuplicateLinesUp
            or ScriptKeyAction.MoveLinesUp or ScriptKeyAction.MoveLinesDown or ScriptKeyAction.DeleteLines)) return false;
        if (SeveralCursors() is not { } cursors) return false;
        if (Editor.IsReadOnly) return true;
        var text = Editor.Document.Text;
        _lastMultiWasTyping = false;
        var edit = action switch
        {
            ScriptKeyAction.ToggleBlockComment => MultiLineEdits.ToggleBlockComment(text, cursors),
            ScriptKeyAction.DuplicateLinesDown => MultiLineEdits.Duplicate(text, cursors, down: true),
            ScriptKeyAction.DuplicateLinesUp => MultiLineEdits.Duplicate(text, cursors, down: false),
            ScriptKeyAction.MoveLinesUp => MultiLineEdits.Move(text, cursors, up: true),
            ScriptKeyAction.MoveLinesDown => MultiLineEdits.Move(text, cursors, up: false),
            _ => MultiLineEdits.Delete(text, cursors),
        };
        if (edit is not null) ApplyCursorEdit(cursors, edit);
        return true;
    }

    /// <summary>Ctrl+/ (null), Ctrl+K Ctrl+C (true), Ctrl+K Ctrl+U (false): the lines of every cursor, or the selected lines with one.</summary>
    private void CommentLines(bool? comment)
    {
        if (SeveralCursors() is not { } cursors)
        {
            CommentSelectedLines(comment);
            return;
        }
        if (Editor.IsReadOnly) return;
        _lastMultiWasTyping = false;
        if (MultiLineEdits.ToggleLineComment(Editor.Document.Text, cursors, comment) is { } edit) ApplyCursorEdit(cursors, edit);
    }

    // ---- completion at every cursor ----

    // Only when every cursor has typed the same word: the list is the primary's, and it fits the others too.
    private bool CompletionFitsCursors() => _multi is not { } cursors || MultiEdits.SharedPrefix(Editor.Document.Text, cursors) is not null;

    /// <summary>
    /// An item accepted while there are several cursors: what it replaced at the primary (<paramref name="start"/> to
    /// <paramref name="end"/>) is replaced at every cursor, as one undo step. A snippet goes in with its placeholders. False with one cursor.
    /// </summary>
    private bool AcceptCompletionAtCursors(CompletionItem item, int start, int end)
    {
        if (_multi is not { } cursors || Editor.IsReadOnly) return false;
        var text = Editor.Document.Text;
        var caret = cursors.Primary.Caret;
        if (start > caret || end < start || end > text.Length) return false;
        var inserted = item.Kind == CompletionKind.Snippet ? SqlSnippets.Preview(item.Text) : item.Text;
        _lastMultiWasTyping = false;
        ApplyCursorEdit(cursors, MultiEdits.Complete(text, cursors, caret - start, text[start..end], inserted, inserted.Length));
        return true;
    }

    private async void SetClipboard(string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
        }
        catch (Exception)
        {
            // the clipboard can be busy: nothing to report for a copy
        }
    }

    private async void PasteAtCursors(MultiSelection cursors)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            var (version, multi) = (Editor.Document.Version, _multi);
            var pasted = await clipboard.TryGetTextAsync();
            // Only onto the cursors it was asked for: a key or a click while the clipboard answered wins.
            if (string.IsNullOrEmpty(pasted) || !IsCurrent(version) || !ReferenceEquals(_multi, multi)) return;
            ApplyCursorEdit(cursors, MultiEdits.Paste(Editor.Document.Text, cursors, pasted));
        }
        catch (Exception)
        {
            // the clipboard can be busy: nothing pasted
        }
    }

    // ---- the commands that make cursors ----

    /// <summary>Ctrl+F3, Ctrl+Shift+F3, Ctrl+Shift+L, Ctrl+Alt+Up / Down, Shift+Alt+I.</summary>
    internal void RunCursorCommand(ScriptKeyAction action)
    {
        var text = Editor.Document.Text;
        var kind = _vm?.Connection.Kind ?? DbKind.SqlServer;
        var cursors = CurrentCursors();
        _lastMultiWasTyping = false;
        MultiSelection? next = action switch
        {
            ScriptKeyAction.SelectNextOccurrence => cursors.AddNextOccurrence(text, kind),
            ScriptKeyAction.SelectPreviousOccurrence => cursors.Count > 1 ? cursors.Remove(cursors.PrimaryIndex) : PreviousOccurrence(text, cursors.Primary),
            ScriptKeyAction.SelectAllOccurrences => cursors.AllOccurrences(text, kind),
            ScriptKeyAction.AddCursorAbove => cursors.AddLine(text, above: true, Editor.Options.IndentationSize),
            ScriptKeyAction.AddCursorBelow => cursors.AddLine(text, above: false, Editor.Options.IndentationSize),
            ScriptKeyAction.CursorsAtLineEnds => cursors.AtLineEnds(text),
            _ => null,
        };
        if (next is not null) ShowCursors(next);
    }

    private static MultiSelection? PreviousOccurrence(string text, TextSelection primary) =>
        LineEdits.NextOccurrence(text, primary.Anchor, primary.Caret, forward: false) is var (start, end)
            ? MultiSelection.Single(new TextSelection(start, end))
            : null;

    private void OnMenuSelectAllOccurrences(object? sender, RoutedEventArgs e) => RunCursorCommand(ScriptKeyAction.SelectAllOccurrences);

    // ---- Alt+click and Alt+drag, middle-click and middle-drag ----

    private void OnMultiPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _altPress = null;
        var properties = e.GetCurrentPoint(Editor.TextArea).Properties;
        if (properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed)
        {
            OnMiddlePointerPressed(e);
            return;
        }
        if (e.KeyModifiers != KeyModifiers.Alt || e.ClickCount != 1 || !properties.IsLeftButtonPressed) return;
        if (e.GetPosition(Editor.TextArea.TextView) is not { X: >= 0 } at) return;   // the line numbers and marks keep their own clicks
        _altPress = (at, CurrentCursors());
    }

    private void OnMiddlePointerPressed(PointerPressedEventArgs e)
    {
        _middlePress = null;
        var area = Editor.TextArea;
        if (e.GetPosition(area.TextView) is not { X: >= 0 } at || PositionAt(at) is not { } start) return;
        // Captured so the drag keeps reaching the editor when the pointer leaves it.
        e.Pointer.Capture(area);
        e.Handled = true;
        area.Focus();
        _middlePress = (at, start, CurrentCursors(), false);
    }

    private void OnMiddlePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_middlePress is not { } press || !e.GetCurrentPoint(Editor.TextArea).Properties.IsMiddleButtonPressed) return;
        var at = e.GetPosition(Editor.TextArea.TextView);
        if (!press.Dragged && Math.Abs(at.X - press.At.X) + Math.Abs(at.Y - press.At.Y) <= 4) return;
        _middlePress = press with { Dragged = true };
        ShowColumnSelection(press.Start, at);
        e.Handled = true;
    }

    // The column selection from the press to the pointer, as Alt+drag shows it: the caret follows the pointer.
    private RectangleSelection? ShowColumnSelection(TextViewPosition start, Point to)
    {
        if (PositionAt(to) is not { } end) return null;
        var area = Editor.TextArea;
        area.Caret.Position = end;
        var rectangle = new RectangleSelection(area, start, end);
        area.Selection = rectangle;
        return rectangle;
    }

    private void OnMultiPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Middle)
        {
            OnMiddlePointerReleased(e);
            return;
        }
        if (_altPress is not { } press) return;
        _altPress = null;
        var at = e.GetPosition(Editor.TextArea.TextView);
        if (Math.Abs(at.X - press.At.X) + Math.Abs(at.Y - press.At.Y) > 4)
        {
            // A drag: AvaloniaEdit made a column selection, kept as one cursor (or selection) per line.
            ShowCursors(Editor.TextArea.Selection is RectangleSelection rectangle && FromRectangle(rectangle) is { } column
                ? column
                : MultiSelection.Single(new TextSelection(AnchorAndCaret().Anchor, Editor.CaretOffset)));
            return;
        }
        var offset = OffsetAt(press.At);
        ShowCursors(offset is { } o ? press.Before.Toggle(o) : press.Before);
    }

    private void OnMiddlePointerReleased(PointerReleasedEventArgs e)
    {
        if (_middlePress is not { } press) return;
        _middlePress = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        var at = e.GetPosition(Editor.TextArea.TextView);
        var dragged = press.Dragged || Math.Abs(at.X - press.At.X) + Math.Abs(at.Y - press.At.Y) > 4;
        if (!dragged)
        {
            ShowCursors(OffsetAt(press.At) is { } o ? press.Before.Toggle(o) : press.Before);
            return;
        }
        // Like the end of Alt+drag: one cursor (or selection) per line; on one line, the selection that was dragged.
        var rectangle = ShowColumnSelection(press.Start, at);
        if (rectangle is not null && FromRectangle(rectangle) is { } column)
        {
            ShowCursors(column);
            return;
        }
        var document = Editor.Document;
        ShowCursors(MultiSelection.Single(new TextSelection(document.GetOffset(press.Start.Location), Editor.CaretOffset)));
    }

    /// <summary>
    /// The position under a point of the text view, past the end of a line too (virtual space) so a column follows the
    /// pointer; above or below the text it is on the first or last line. Null when nothing is laid out.
    /// </summary>
    private TextViewPosition? PositionAt(Point inTextView)
    {
        var view = Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var p = inTextView + view.ScrollOffset;
        p = new Point(Math.Max(0, p.X), Math.Clamp(p.Y, 0, Math.Max(0, view.DocumentHeight - 0.01)));
        return view.GetVisualLineFromVisualTop(p.Y) is { } line ? line.GetTextViewPosition(p, allowVirtualSpace: true) : null;
    }

    private int? OffsetAt(Point inTextView)
    {
        var view = Editor.TextArea.TextView;
        if (view.GetPosition(inTextView + view.ScrollOffset) is not { } position) return null;
        return Editor.Document.GetOffset(position.Location);
    }

    /// <summary>Alt+click for tests: adds a cursor at the offset, or removes the one there.</summary>
    internal void ToggleCursorAt(int offset) => ShowCursors(CurrentCursors().Toggle(offset));
}
