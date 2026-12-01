using Avalonia.Input;

namespace DbExplorer.App.Views;

/// <summary>What a key chord does in the script editor.</summary>
public enum ScriptKeyAction
{
    None,
    RunStatement,
    RunScript,
    RunStatementOnGroup,
    RunScriptOnGroup,
    Save,
    Cancel,

    /// <summary>Esc: stops the run, but only while one is running (otherwise the editor keeps the key).</summary>
    CancelIfBusy,

    /// <summary>Ctrl+/: comments or uncomments the selected lines.</summary>
    ToggleComment,

    /// <summary>F6: moves the focus between the editor and the results.</summary>
    SwitchPane,

    /// <summary>Ctrl+Space: opens the completion list at the caret.</summary>
    Complete,

    /// <summary>Ctrl+L: the estimated execution plan of the selection or the statement at the caret (nothing runs).</summary>
    EstimatedPlan,

    /// <summary>Ctrl+M: switches "Actual plan" on or off for the next runs.</summary>
    ToggleActualPlan,

    /// <summary>Ctrl+Shift+F: formats the selection, or the whole script when nothing is selected.</summary>
    FormatSql,

    /// <summary>Ctrl+K: the first key of a two-key chord (see <see cref="ScriptTabKeys.ResolveChord"/>).</summary>
    StartChord,

    /// <summary>Ctrl+K, Ctrl+C: comments the selected lines.</summary>
    CommentLines,

    /// <summary>Ctrl+K, Ctrl+U: uncomments the selected lines.</summary>
    UncommentLines,

    /// <summary>Shift+Alt+A: puts <c>/* */</c> around the selection (or the line), or takes it off.</summary>
    ToggleBlockComment,

    /// <summary>Shift+Alt+Down: copies the selected lines below.</summary>
    DuplicateLinesDown,

    /// <summary>Shift+Alt+Up: copies the selected lines above.</summary>
    DuplicateLinesUp,

    /// <summary>Alt+Up: moves the selected lines up one line.</summary>
    MoveLinesUp,

    /// <summary>Alt+Down: moves the selected lines down one line.</summary>
    MoveLinesDown,

    /// <summary>Ctrl+D: deletes the selected lines (AvaloniaEdit's own key, kept and made one undo step).</summary>
    DeleteLines,

    /// <summary>Ctrl+F3: selects the word at the caret, then adds the next place the selected text appears as one more cursor.</summary>
    SelectNextOccurrence,

    /// <summary>Ctrl+Shift+F3: with several cursors, drops the last one added; with one, the previous place the selected text appears.</summary>
    SelectPreviousOccurrence,

    /// <summary>Ctrl+Shift+L: a cursor on every place the selected text (or the word at the caret) appears.</summary>
    SelectAllOccurrences,

    /// <summary>Ctrl+Alt+Up: one more cursor on the line above.</summary>
    AddCursorAbove,

    /// <summary>Ctrl+Alt+Down: one more cursor on the line below.</summary>
    AddCursorBelow,

    /// <summary>Shift+Alt+I: a cursor at the end of every selected line.</summary>
    CursorsAtLineEnds,

    /// <summary>Ctrl+= (or Ctrl++ / numpad +): a larger editor font.</summary>
    ZoomIn,

    /// <summary>Ctrl+- (or numpad -): a smaller editor font.</summary>
    ZoomOut,

    /// <summary>Ctrl+0: the default editor font size.</summary>
    ZoomReset,

    /// <summary>F12: goes to what the name at the caret stands for (its table, definition or declaration).</summary>
    GoToDefinition,

    /// <summary>Ctrl+Shift+[ (or numpad -): folds the innermost range around the caret line.</summary>
    Fold,

    /// <summary>Ctrl+Shift+] (or numpad +): unfolds the folded ranges on the caret line.</summary>
    Unfold,

    /// <summary>Ctrl+K, Ctrl+0: folds every range.</summary>
    FoldAll,

    /// <summary>Ctrl+K, Ctrl+J: unfolds every range.</summary>
    UnfoldAll,

    /// <summary>Ctrl+K, Ctrl+L: unfolds the folded block at the caret, or folds it (letters: the same keys on every layout).</summary>
    ToggleFold,
}

/// <summary>One line of the shortcuts flyout.</summary>
public sealed record ScriptShortcut(string Label, string Keys);

/// <summary>
/// The key chords of the script tab as a pure mapping, so they can be tested without a window. Modifiers are compared for
/// equality: Ctrl+Shift+Enter (run on group) is not Ctrl+Enter (run here), Ctrl+Shift+F5 is not F5. The window-level shortcuts
/// (<see cref="MainShortcuts"/>) never use Enter or F5 with Shift, so these chords reach the editor.
/// </summary>
public static class ScriptTabKeys
{
    public static ScriptKeyAction Resolve(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.Enter, KeyModifiers.Control) => ScriptKeyAction.RunStatement,
        (Key.Enter, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.RunStatementOnGroup,
        (Key.F5, KeyModifiers.None) => ScriptKeyAction.RunScript,
        (Key.F5, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.RunScriptOnGroup,
        (Key.S, KeyModifiers.Control) => ScriptKeyAction.Save,
        (Key.Cancel or Key.Pause, KeyModifiers.Control) => ScriptKeyAction.Cancel,
        (Key.Escape, KeyModifiers.None) => ScriptKeyAction.CancelIfBusy,
        (Key.OemQuestion or Key.Divide, KeyModifiers.Control) => ScriptKeyAction.ToggleComment,
        (Key.F6, KeyModifiers.None) => ScriptKeyAction.SwitchPane,
        (Key.Space, KeyModifiers.Control) => ScriptKeyAction.Complete,
        (Key.L, KeyModifiers.Control) => ScriptKeyAction.EstimatedPlan,
        (Key.M, KeyModifiers.Control) => ScriptKeyAction.ToggleActualPlan,
        (Key.F, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.FormatSql,
        (Key.K, KeyModifiers.Control) => ScriptKeyAction.StartChord,
        (Key.A, KeyModifiers.Shift | KeyModifiers.Alt) => ScriptKeyAction.ToggleBlockComment,
        (Key.Down, KeyModifiers.Shift | KeyModifiers.Alt) => ScriptKeyAction.DuplicateLinesDown,
        (Key.Up, KeyModifiers.Shift | KeyModifiers.Alt) => ScriptKeyAction.DuplicateLinesUp,
        (Key.Up, KeyModifiers.Alt) => ScriptKeyAction.MoveLinesUp,
        (Key.Down, KeyModifiers.Alt) => ScriptKeyAction.MoveLinesDown,
        (Key.D, KeyModifiers.Control) => ScriptKeyAction.DeleteLines,
        (Key.F3, KeyModifiers.Control) => ScriptKeyAction.SelectNextOccurrence,
        (Key.F3, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.SelectPreviousOccurrence,
        (Key.L, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.SelectAllOccurrences,
        // Not character keys: AltGr (Ctrl+Alt) layouts cannot type anything with them.
        (Key.Up, KeyModifiers.Control | KeyModifiers.Alt) => ScriptKeyAction.AddCursorAbove,
        (Key.Down, KeyModifiers.Control | KeyModifiers.Alt) => ScriptKeyAction.AddCursorBelow,
        (Key.I, KeyModifiers.Shift | KeyModifiers.Alt) => ScriptKeyAction.CursorsAtLineEnds,
        (Key.F12, KeyModifiers.None) => ScriptKeyAction.GoToDefinition,
        // By virtual key, as VS Code on Windows: the [ and ] keys of US, the ")" and "^" keys of AZERTY (no AltGr). The
        // numpad pair works on every layout.
        (Key.OemOpenBrackets or Key.Subtract, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.Fold,
        (Key.OemCloseBrackets or Key.Add, KeyModifiers.Control | KeyModifiers.Shift) => ScriptKeyAction.Unfold,
        // Ctrl+= is the "+" key without Shift; Ctrl+Shift+= (Ctrl++) and the numpad keys too.
        _ => ZoomKeys.Resolve(key, modifiers) switch
        {
            ZoomKey.In => ScriptKeyAction.ZoomIn,
            ZoomKey.Out => ScriptKeyAction.ZoomOut,
            ZoomKey.Reset => ScriptKeyAction.ZoomReset,
            _ => ScriptKeyAction.None,
        },
    };

    /// <summary>The actions that only mean something while the editor has the focus (they edit the text or its font).</summary>
    public static bool IsEditorCommand(ScriptKeyAction action) => action is ScriptKeyAction.ToggleBlockComment
        or ScriptKeyAction.DuplicateLinesDown or ScriptKeyAction.DuplicateLinesUp or ScriptKeyAction.MoveLinesUp
        or ScriptKeyAction.MoveLinesDown or ScriptKeyAction.DeleteLines or ScriptKeyAction.SelectNextOccurrence
        or ScriptKeyAction.SelectPreviousOccurrence or ScriptKeyAction.ZoomIn or ScriptKeyAction.ZoomOut or ScriptKeyAction.ZoomReset
        or ScriptKeyAction.SelectAllOccurrences or ScriptKeyAction.AddCursorAbove or ScriptKeyAction.AddCursorBelow
        or ScriptKeyAction.CursorsAtLineEnds or ScriptKeyAction.Fold or ScriptKeyAction.Unfold;

    /// <summary>The editor commands that keep several cursors (they make or change them, or only zoom); the others first go back to one.</summary>
    public static bool KeepsCursors(ScriptKeyAction action) => action is ScriptKeyAction.SelectNextOccurrence
        or ScriptKeyAction.SelectPreviousOccurrence or ScriptKeyAction.SelectAllOccurrences or ScriptKeyAction.AddCursorAbove
        or ScriptKeyAction.AddCursorBelow or ScriptKeyAction.CursorsAtLineEnds or ScriptKeyAction.ZoomIn or ScriptKeyAction.ZoomOut
        or ScriptKeyAction.ZoomReset;

    /// <summary>
    /// The second key of a Ctrl+K chord, with Ctrl still held or already released. None means the chord has no such key: the
    /// key is then dropped, never handed to the editor (whose own Ctrl+D deletes the line).
    /// </summary>
    public static ScriptKeyAction ResolveChord(Key key, KeyModifiers modifiers) =>
        DigitOf(key, modifiers, KeyModifiers.Control) == 0 || DigitOf(key, modifiers, KeyModifiers.None) == 0 ? ScriptKeyAction.FoldAll
        : modifiers is not (KeyModifiers.Control or KeyModifiers.None) ? ScriptKeyAction.None : key switch
        {
            Key.D => ScriptKeyAction.FormatSql,
            Key.C => ScriptKeyAction.CommentLines,
            Key.U => ScriptKeyAction.UncommentLines,
            Key.J => ScriptKeyAction.UnfoldAll,
            Key.L => ScriptKeyAction.ToggleFold,
            _ => ScriptKeyAction.None,
        };

    /// <summary>
    /// An arrow pressed without modifiers while text is selected: the caret goes to the start (Left, Up) or the end (Right,
    /// Down) of the selection, and Up / Down then move one line from there. AvaloniaEdit alone would move from the caret,
    /// which Ctrl+A leaves at the end. Null for any other key.
    /// </summary>
    public static (bool ToStart, bool ThenMove)? CollapseSelection(Key key, KeyModifiers modifiers) =>
        modifiers != KeyModifiers.None ? null : key switch
        {
            Key.Left => (true, false),
            Key.Right => (false, false),
            Key.Up => (true, true),
            Key.Down => (false, true),
            _ => null,
        };

    /// <summary>A modifier key on its own: pressing it again between the two keys of a chord does not end the chord.</summary>
    public static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>The chords shown by the shortcuts flyout of the toolbar.</summary>
    public static IReadOnlyList<ScriptShortcut> Shortcuts { get; } =
    [
        new("Run the selection or the statement at the caret", "Ctrl+Enter"),
        new("Run the whole script", "F5"),
        new("Run the statement on the group", "Ctrl+Shift+Enter"),
        new("Run the whole script on the group", "Ctrl+Shift+F5"),
        new("Show the estimated execution plan (nothing runs)", "Ctrl+L"),
        new("Include the actual execution plan in the next runs", "Ctrl+M"),
        new("Zoom the execution plan (drag it to pan)", "Mouse wheel"),
        new("Stop the run", "Esc"),
        new("Save the script", "Ctrl+S"),
        new("Open a script file", "Ctrl+O"),
        new("Find in the script", "Ctrl+F"),
        new("Comment or uncomment the selected lines", "Ctrl+/"),
        new("Format the selection, or the whole script", "Ctrl+Shift+F"),
        new("Format the selection, or the whole script", "Ctrl+K, Ctrl+D"),
        new("Comment the selected lines", "Ctrl+K, Ctrl+C"),
        new("Uncomment the selected lines", "Ctrl+K, Ctrl+U"),
        new("Block comment /* */ on or off", "Shift+Alt+A"),
        new("Move the lines up / down", "Alt+Up / Down"),
        new("Duplicate the lines below / above", "Shift+Alt+Down / Up"),
        new("Delete the lines", "Ctrl+D"),
        new("Select the word, then add its next occurrence as a cursor", "Ctrl+F3"),
        new("Drop the last cursor added (one cursor: previous occurrence)", "Ctrl+Shift+F3"),
        new("A cursor on every occurrence of the word or selection", "Ctrl+Shift+L"),
        new("Add a cursor / remove it", "Alt+click / middle-click"),
        new("Add a cursor on the line above / below (taken by some graphics drivers: Alt+click or Alt+drag then)", "Ctrl+Alt+Up / Down"),
        new("A cursor at the end of every selected line", "Shift+Alt+I"),
        new("A cursor on every line (column selection)", "Alt+drag / middle-drag"),
        new("Back to one cursor", "Esc"),
        new("Fold / unfold the block at the caret", "Ctrl+Shift+[ / ]"),
        new("Fold / unfold the block at the caret (numpad)", "Ctrl+Shift+Num - / Num +"),
        new("Fold or unfold the block at the caret (any keyboard)", "Ctrl+K, Ctrl+L"),
        new("Fold all", "Ctrl+K, Ctrl+0"),
        new("Unfold all", "Ctrl+K, Ctrl+J"),
        new("Close the signature card of a call", "Esc"),
        new("Indent / outdent the selected lines", "Tab / Shift+Tab"),
        new("Larger / smaller editor font (numpad + / - too)", "Ctrl+= / Ctrl+-"),
        new("Default editor font size (Ctrl+wheel zooms too)", "Ctrl+0"),
        new("More editor commands", "Right-click"),
        new("Complete tables, columns and keywords (also while typing)", "Ctrl+Space"),
        new("Go to the definition of a name: table data, view source, ...", "F12"),
        new("Open the data of a table or view; else same as F12", "Ctrl+click"),
        new("Open result tab 1 to 9", "Ctrl+1 to 9"),
        new("Move between the editor and the results", "F6"),
        new("Results: copy / with column names", "Ctrl+C / Ctrl+Shift+C"),
        new("Results: advanced copy / export", "Ctrl+Alt+C / Ctrl+E"),
        new("Next or previous database of the group", "Ctrl+Alt+PageDown / PageUp"),
        new("Command palette: run any command", "Ctrl+Shift+K"),
    ];

    /// <summary>Ctrl+1 to Ctrl+9 select the 1st to 9th result tab: the 0-based index, or null for any other chord.</summary>
    public static int? ResultTabIndex(Key key, KeyModifiers modifiers) =>
        DigitOf(key, modifiers, KeyModifiers.Control) is >= 1 and var digit ? digit - 1 : null;

    /// <summary>
    /// The digit of a top-row or numpad digit key pressed with <paramref name="chord"/>, or null. The top-row key is also
    /// taken with Shift added: on French AZERTY its digit is the shifted character ("&amp;" / "1"), and either way works.
    /// </summary>
    public static int? DigitOf(Key key, KeyModifiers modifiers, KeyModifiers chord)
    {
        if (key is >= Key.D0 and <= Key.D9 && (modifiers == chord || modifiers == (chord | KeyModifiers.Shift))) return key - Key.D0;
        // Not with Alt alone: Alt+numpad digits type a character code on Windows.
        if (key is >= Key.NumPad0 and <= Key.NumPad9 && modifiers == chord && chord != KeyModifiers.Alt) return key - Key.NumPad0;
        return null;
    }
}
