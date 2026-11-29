using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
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
/// each as one undo step. Anything else that moves the caret or changes the text (a click, a search, Ctrl+A, the view-model)
/// goes back to one cursor.
/// </summary>
public partial class ScriptTabView
{
    private const int MaxUndoMarks = 100;

    private MultiCaretRenderer? _multiRenderer;
    private MultiSelection? _multi;
    private bool _applyingMulti;
    private bool _lastMultiWasTyping;
    // The closers auto-pairing added at the cursors: only those are stepped over, or removed with their opener.
    private readonly List<TextAnchor> _multiClosers = [];
    // For Ctrl+Z: the cursors before each multi-cursor edit, with the document version right after it.
    private readonly List<(ITextSourceVersion After, MultiSelection Before)> _multiUndo = [];
    // Alt is held on a click: the cursors before it, and where the press was (a drag makes a column selection instead).
    private (Point At, MultiSelection Before)? _altPress;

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
        if (!_applyingMulti) DropCursors();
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
            var continued = typing && _lastMultiWasTyping && _multiUndo.Count > 0 && IsCurrent(_multiUndo[^1].After);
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
            if (continued) _multiUndo[^1] = (document.Version, _multiUndo[^1].Before);
            else
            {
                _multiUndo.Add((document.Version, before));
                if (_multiUndo.Count > MaxUndoMarks) _multiUndo.RemoveAt(0);
            }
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

    // Ctrl+Z right after a multi-cursor edit: the text and the cursors come back. False: the editor undoes on its own.
    private bool UndoCursorEdit()
    {
        if (_multiUndo.Count == 0 || !IsCurrent(_multiUndo[^1].After) || !Editor.CanUndo) return false;
        var before = _multiUndo[^1].Before;
        _multiUndo.RemoveAt(_multiUndo.Count - 1);
        Editor.Undo();
        ShowCursors(before);
        return true;
    }

    private void OnMultiTextEntering(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || e.Text is not { Length: > 0 } text || Editor.IsReadOnly) return;
        if (_multi is null && Editor.TextArea.Selection is not RectangleSelection) return;
        var cursors = CurrentCursors();
        if (cursors.Count < 2) return;
        var content = Editor.Document.Text;
        if (text is "\n" or "\r" or "\r\n") ApplyCursorEdit(cursors, MultiEdits.NewLine(content, cursors));
        else ApplyCursorEdit(cursors, MultiEdits.Type(content, cursors, text, Pairing()), typing: text.All(c => char.IsLetterOrDigit(c) || c == '_'));
        e.Handled = true;
    }

    /// <summary>The keys that act at every cursor while there are several; true when the key was used.</summary>
    private bool HandleCursorKey(KeyEventArgs e)
    {
        var (key, modifiers) = (e.Key, e.KeyModifiers);
        if (key == Key.Z && modifiers == KeyModifiers.Control && !Editor.IsReadOnly) return e.Handled = UndoCursorEdit();
        if (_multi is null && Editor.TextArea.Selection is not RectangleSelection) return false;
        if (ScriptTabKeys.IsModifier(key)) return false;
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
            Key.Up when plain => CaretMove.Up,
            Key.Down when plain => CaretMove.Down,
            Key.Home when plain => CaretMove.Home,
            Key.End when plain => CaretMove.End,
            _ => null,
        };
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
            {
                var (result, copied) = MultiEdits.Cut(text, cursors);
                SetClipboard(copied);
                ApplyCursorEdit(cursors, result);
                return e.Handled = true;
            }
            case Key.V when modifiers == KeyModifiers.Control && editable:
                PasteAtCursors(cursors);
                return e.Handled = true;
        }
        return false;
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
            ScriptKeyAction.AddCursorAbove => cursors.AddLine(text, above: true),
            ScriptKeyAction.AddCursorBelow => cursors.AddLine(text, above: false),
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

    // ---- Alt+click ----

    private void OnMultiPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _altPress = null;
        if (e.KeyModifiers != KeyModifiers.Alt || e.ClickCount != 1 || !e.GetCurrentPoint(Editor.TextArea).Properties.IsLeftButtonPressed) return;
        if (e.GetPosition(Editor.TextArea.TextView) is not { X: >= 0 } at) return;   // the line numbers and marks keep their own clicks
        _altPress = (at, CurrentCursors());
    }

    private void OnMultiPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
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

    private int? OffsetAt(Point inTextView)
    {
        var view = Editor.TextArea.TextView;
        if (view.GetPosition(inTextView + view.ScrollOffset) is not { } position) return null;
        return Editor.Document.GetOffset(position.Location);
    }

    /// <summary>Alt+click for tests: adds a cursor at the offset, or removes the one there.</summary>
    internal void ToggleCursorAt(int offset) => ShowCursors(CurrentCursors().Toggle(offset));
}
