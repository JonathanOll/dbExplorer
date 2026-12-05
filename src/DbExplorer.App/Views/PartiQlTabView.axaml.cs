using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Editing;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.App.Views;

/// <summary>
/// A PartiQL tab on a DynamoDB connection: editor, toolbar, the amber scan band and one result tab per statement. All logic is in
/// <see cref="PartiQlTabViewModel"/>; this only does what needs a visual: the editor sync, keys, the completion popup, focus,
/// the clipboard. The AvaloniaEdit theme and the editor live here, so nothing of them exists before the first PartiQL tab.
/// </summary>
public partial class PartiQlTabView : UserControl
{
    private readonly SqlColorizer _colorizer = new();
    private PartiQlTabViewModel? _vm;
    private bool _syncing;
    private CompletionWindow? _completion;

    public PartiQlTabView()
    {
        InitializeComponent();
        _colorizer.Highlighter = PartiQlHighlighter.Instance;
        _colorizer.Attach(Editor.Document, Editor.TextArea.TextView);
        Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        Editor.TextChanged += OnEditorTextChanged;
        Editor.TextArea.Caret.PositionChanged += (_, _) => PushCaretAndSelection();
        Editor.TextArea.SelectionChanged += (_, _) => PushCaretAndSelection();
        Editor.TextArea.TextEntered += OnTextEntered;
        ActualThemeVariantChanged += (_, _) => ApplyEditorTheme();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Attach(DataContext as PartiQlTabViewModel);
        DetachedFromVisualTree += (_, _) =>
        {
            SettingsService.Instance.Changed -= OnSettingsChanged;
            _completion?.Close();
            Attach(null);
        };
        AttachedToVisualTree += (_, _) =>
        {
            SettingsService.Instance.Changed += OnSettingsChanged;
            ApplyEditorSettings(SettingsService.Instance.Current.Editor);
            ApplyResultsShare();
            Attach(DataContext as PartiQlTabViewModel);
            ApplyEditorTheme();
            Editor.Focus();
        };
    }

    /// <summary>The completion window while it is open; null otherwise.</summary>
    internal CompletionWindow? OpenCompletion => _completion;

    private void OnSettingsChanged(AppSettings settings) => ApplyEditorSettings(settings.Editor);

    private void ApplyEditorSettings(EditorSettings editor)
    {
        Editor.ShowLineNumbers = editor.LineNumbers;
        Editor.WordWrap = editor.WordWrap;
        Editor.Options.HighlightCurrentLine = editor.HighlightCurrentLine;
        Editor.Options.IndentationSize = editor.TabSize;
        Editor.TextArea.TextView.Redraw();
    }

    // Syntax kind -> theme token (Theme.axaml), the same ones as the SQL editor
    private static readonly (SqlSyntax Kind, string Token)[] SyntaxTokens =
    [
        (SqlSyntax.Keyword, "DbxSyntaxKeyword"), (SqlSyntax.Function, "DbxSyntaxFunction"), (SqlSyntax.Type, "DbxSyntaxType"),
        (SqlSyntax.Number, "DbxSyntaxNumber"), (SqlSyntax.String, "DbxSyntaxString"), (SqlSyntax.Comment, "DbxSyntaxComment"),
        (SqlSyntax.Operator, "DbxSyntaxOperator"), (SqlSyntax.Variable, "DbxSyntaxVariable"), (SqlSyntax.Identifier, "DbxSyntaxIdentifier"),
    ];

    private void ApplyEditorTheme()
    {
        var variant = ActualThemeVariant;
        IBrush? Token(string key) => this.TryFindResource(key, variant, out var value) ? value as IBrush : null;

        _colorizer.SetBrushes(SyntaxTokens.Select(t => KeyValuePair.Create(t.Kind, Token(t.Token))));
        Editor.LineNumbersForeground = Token("DbxEditorGutterText");
        Editor.TextArea.SelectionBrush = Token("DbxEditorSelection");
        var currentLine = Token("DbxEditorCurrentLine");
        Editor.TextArea.TextView.CurrentLineBackground = currentLine;
        Editor.TextArea.TextView.CurrentLineBorder = currentLine is null ? null : new Pen(currentLine, 0);
        foreach (var rule in Editor.TextArea.LeftMargins.OfType<Line>())
        {
            rule.StrokeDashArray = null;
            rule.Stroke = Token("DbxEditorGutterBorder");
            rule.Margin = new Thickness(8, 0, 6, 0);
        }
        Editor.TextArea.TextView.Redraw();
    }

    // The tab control recreates this view when the tab is selected again: always follow the current view-model.
    private void Attach(PartiQlTabViewModel? next)
    {
        if (ReferenceEquals(_vm, next)) return;
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = next;
        if (_vm is null) return;
        _vm.PropertyChanged += OnViewModelChanged;
        _syncing = true;
        try
        {
            Editor.Text = _vm.Text;
            Editor.CaretOffset = Math.Min(_vm.CaretOffset, Editor.Document.TextLength);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_syncing || _vm is null) return;
        _vm.Text = Editor.Text;
    }

    private void PushCaretAndSelection()
    {
        if (_syncing || _vm is null) return;
        _vm.CaretOffset = Editor.CaretOffset;
        _vm.SelectionStart = Editor.SelectionLength > 0 ? Editor.SelectionStart : Editor.CaretOffset;
        _vm.SelectionLength = Editor.SelectionLength;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName == nameof(PartiQlTabViewModel.Text) && Editor.Text != _vm.Text)
        {
            _syncing = true;
            try { Editor.Text = _vm.Text; }
            finally { _syncing = false; }
        }
    }

    // ---- editor and results panes ----

    private void ApplyResultsShare()
    {
        if (ResultsPaneLayout.Share is not { } share) return;
        var rows = SplitGrid.RowDefinitions;
        rows[0].Height = new GridLength(1 - share, GridUnitType.Star);
        rows[2].Height = new GridLength(share, GridUnitType.Star);
    }

    // The end of a drag on the splitter: the new proportions are kept for every tab and for the next launch.
    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        var rows = SplitGrid.RowDefinitions;
        var total = rows[0].ActualHeight + rows[2].ActualHeight;
        if (total <= 0) return;
        ResultsPaneLayout.Share = Math.Clamp(rows[2].ActualHeight / total, ResultsPaneLayout.MinShare, ResultsPaneLayout.MaxShare);
    }

    // ---- result tab buttons ----

    // "Go to statement": select it in the editor and bring it into view.
    private void OnGoToStatementClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is not PartiQlResultTab tab) return;
            var length = Editor.Document.TextLength;
            var start = Math.Clamp(tab.StartOffset, 0, length);
            var end = Math.Clamp(tab.EndOffset, start, length);
            Editor.Select(start, end - start);
            Editor.TextArea.Caret.BringCaretToView();
            Editor.Focus();
        }
        catch (Exception)
        {
            // a stale range: nothing to select
        }
    }

    private async void OnCopyErrorClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if ((sender as Control)?.DataContext is PartiQlResultTab { ErrorText: { } text } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(text);
        }
        catch (Exception)
        {
            // the clipboard can be busy: nothing to report for a copy
        }
    }

    // ---- keys ----

    // Tunnelling: runs before the editor sees the key, so Ctrl+Enter never inserts a line break.
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is not { } vm) return;
        var resolved = ScriptTabKeys.Resolve(e.Key, e.KeyModifiers);
        switch (resolved)
        {
            case ScriptKeyAction.RunStatement: Run(vm, vm.RunStatementAsync, e); return;
            case ScriptKeyAction.RunScript: Run(vm, vm.RunScriptAsync, e); return;
            case ScriptKeyAction.Cancel:
                vm.Cancel();
                e.Handled = true;
                return;
            case ScriptKeyAction.CancelIfBusy:
                if (!vm.IsBusy) return;   // Esc keeps its other jobs (the completion list) when nothing runs
                vm.Cancel();
                e.Handled = true;
                return;
            case ScriptKeyAction.ToggleComment:
                if (!Editor.IsKeyboardFocusWithin) return;
                CommentSelectedLines();
                e.Handled = true;
                return;
            case ScriptKeyAction.SwitchPane:
                if (Editor.IsKeyboardFocusWithin) ResultTabStrip.Focus();
                else Editor.Focus();
                e.Handled = true;
                return;
            case ScriptKeyAction.Complete:
                if (!Editor.IsKeyboardFocusWithin) return;
                ShowCompletion();
                e.Handled = true;
                return;
            case ScriptKeyAction.ToggleBlockComment:
            case ScriptKeyAction.DuplicateLinesDown:
            case ScriptKeyAction.DuplicateLinesUp:
            case ScriptKeyAction.MoveLinesUp:
            case ScriptKeyAction.MoveLinesDown:
            case ScriptKeyAction.ZoomIn:
            case ScriptKeyAction.ZoomOut:
            case ScriptKeyAction.ZoomReset:
                if (Editor.TextArea.IsFocused && RunEditorCommand(resolved)) e.Handled = true;
                return;
            default:
                // The keys of the SQL editor that make no sense here (plans, format, groups, save) go nowhere; the digit keys pick a result tab.
                if (ScriptTabKeys.ResultTabIndex(e.Key, e.KeyModifiers) is { } index && index < vm.ResultTabs.Count)
                {
                    vm.SelectedResultTab = vm.ResultTabs[index];
                    e.Handled = true;
                }
                return;
        }
    }

    private static void Run(PartiQlTabViewModel vm, Func<Task> action, KeyEventArgs e)
    {
        e.Handled = true;
        _ = RunSafe(action);
    }

    // The view-model reports its own failures; this only keeps an unexpected one from crashing the app.
    private static async Task RunSafe(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine("PartiQL tab: " + ex.Message); }
    }

    private bool RunEditorCommand(ScriptKeyAction action)
    {
        var text = Editor.Document.Text;
        var (anchor, caret) = AnchorAndCaret();
        switch (action)
        {
            case ScriptKeyAction.ToggleBlockComment: Apply(LineEdits.ToggleBlockComment(text, anchor, caret)); return true;
            case ScriptKeyAction.DuplicateLinesDown: Apply(LineEdits.Duplicate(text, anchor, caret, down: true)); return true;
            case ScriptKeyAction.DuplicateLinesUp: Apply(LineEdits.Duplicate(text, anchor, caret, down: false)); return true;
            case ScriptKeyAction.MoveLinesUp: Apply(LineEdits.Move(text, anchor, caret, up: true)); return true;
            case ScriptKeyAction.MoveLinesDown: Apply(LineEdits.Move(text, anchor, caret, up: false)); return true;
            case ScriptKeyAction.ZoomIn: EditorZoom.Apply(SettingsService.Instance, 1); return true;
            case ScriptKeyAction.ZoomOut: EditorZoom.Apply(SettingsService.Instance, -1); return true;
            case ScriptKeyAction.ZoomReset: EditorZoom.Apply(SettingsService.Instance, 0); return true;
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

    // One undo step per edit.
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
        if (anchor != caret) Editor.TextArea.Selection = Selection.Create(Editor.TextArea, anchor, caret);
        Editor.TextArea.Caret.BringCaretToView();
    }

    // Ctrl+/: "--" on the selected lines, or off when every one of them has it.
    private void CommentSelectedLines()
    {
        var document = Editor.Document;
        var selectionStart = Editor.SelectionStart;
        var selectionEnd = selectionStart + Editor.SelectionLength;
        var first = document.GetLineByOffset(selectionStart).LineNumber;
        var last = document.GetLineByOffset(selectionEnd).LineNumber;
        if (selectionEnd > selectionStart && last > first && document.GetLineByNumber(last).Offset == selectionEnd) last--;

        var lines = Enumerable.Range(first, last - first + 1).Select(document.GetLineByNumber)
            .Select(l => (Line: l, Text: document.GetText(l.Offset, l.Length)))
            .Where(l => l.Text.Trim().Length > 0).ToList();
        if (lines.Count == 0) return;
        static bool IsCommented(string text) => text.TrimStart().StartsWith("--", StringComparison.Ordinal);
        var uncomment = lines.All(l => IsCommented(l.Text));

        using (document.RunUpdate())
        {
            foreach (var (line, text) in Enumerable.Reverse(lines))
            {
                var indent = text.Length - text.TrimStart().Length;
                if (uncomment) document.Remove(line.Offset + indent, text.Length > indent + 2 && text[indent + 2] == ' ' ? 3 : 2);
                else document.Insert(line.Offset + indent, "-- ");
            }
        }
    }

    // ---- completion: the shared popup over PartiQlCompletion; it reads only what the session already holds ----

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_completion is not null || _vm is not { IsBusy: false } || Editor.SelectionLength > 0 || e.Text is not { Length: 1 } text) return;
        var caret = Editor.CaretOffset;
        var document = Editor.Document;
        if (text[0] is '"' or '.')
        {
            ShowCompletion();
        }
        else if (char.IsLetter(text[0]))
        {
            var start = caret;
            while (start > 0 && IsIdentChar(document.GetCharAt(start - 1))) start--;
            if (caret - start >= 2) ShowCompletion();
        }
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c is '_';

    /// <summary>Opens the list at the caret; nothing happens when there is nothing to offer here.</summary>
    internal void ShowCompletion()
    {
        if (_vm is not { } vm) return;
        _completion?.Close();
        var caret = Editor.CaretOffset;
        var items = vm.Complete(caret);
        if (items.Count == 0) return;

        ScriptTabView.EnsureCompletionStyles();
        // The list narrows on what follows an opening quote; the quote is replaced with the item (which brings its own).
        var start = items[0].ReplaceStart;
        if (start < caret && Editor.Document.GetCharAt(start) == '"') start++;
        var window = new CompletionWindow(Editor.TextArea) { StartOffset = start };
        foreach (var item in items) window.CompletionList.CompletionData.Add(new SqlCompletionData(item));
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completion, window)) _completion = null;
        };
        _completion = window;
        window.Show();
        window.CompletionList.SelectedItem = window.CompletionList.CompletionData[0];   // the best match: Enter takes it
    }
}
