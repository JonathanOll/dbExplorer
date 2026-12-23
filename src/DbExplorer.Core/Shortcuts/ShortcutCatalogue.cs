namespace DbExplorer.Core.Shortcuts;

/// <summary>
/// Every keyboard shortcut of the application, with its defaults: the commands a user can rebind, and the fixed ones (shown
/// in the F1 card and reserved, so no rebinding can take them). The defaults reproduce what MainShortcuts, ScriptTabKeys and
/// ZoomKeys do today; Section and Description are the wording of the F1 card and of the script shortcuts flyout. Plain
/// arrays built once at type initialisation: nothing here runs before first paint but a few hundred small parses.
/// </summary>
public static class ShortcutCatalogue
{
    public static IReadOnlyList<ShortcutCommand> All { get; } = Build();

    private static readonly ShortcutCommand[] RebindableCommands = [.. All.Where(c => c.Rebindable)];

    private static readonly ShortcutCommand[] FixedCommands = [.. All.Where(c => !c.Rebindable)];

    private static readonly Dictionary<string, ShortcutCommand> ById = Index(All);

    public static IEnumerable<ShortcutCommand> Rebindable => RebindableCommands;

    public static IEnumerable<ShortcutCommand> Fixed => FixedCommands;

    /// <summary>The command with exactly this id (case-sensitive), or null.</summary>
    public static ShortcutCommand? Find(string id) => ById.GetValueOrDefault(id);

    public static bool IsKnown(string id) => ById.ContainsKey(id);

    private static Dictionary<string, ShortcutCommand> Index(IReadOnlyList<ShortcutCommand> commands)
    {
        var index = new Dictionary<string, ShortcutCommand>(commands.Count, StringComparer.Ordinal);
        foreach (var command in commands) index.Add(command.Id, command);
        return index;
    }

    // A rebindable command: the first default is the one the F1 card shows.
    private static ShortcutCommand R(ShortcutScope scope, string section, string id, string title, string description, params string[] defaults) =>
        new(id, title, scope, section, Parse(defaults), Rebindable: true, Description: description);

    // A fixed command with one or more gestures (the editor's own keys, a control's keys): reserved, not rebindable.
    private static ShortcutCommand X(ShortcutScope scope, string section, string id, string title, string description, params string[] defaults) =>
        new(id, title, scope, section, Parse(defaults), Rebindable: false, Description: description);

    // A fixed entry that is not one gesture (a chord, a mouse gesture): shown as text, nothing to bind or to clash with.
    private static ShortcutCommand T(ShortcutScope scope, string section, string id, string title, string display, string description) =>
        new(id, title, scope, section, [], Rebindable: false, Display: display, Description: description);

    private static Gesture[] Parse(string[] defaults)
    {
        var gestures = new Gesture[defaults.Length];
        for (var i = 0; i < defaults.Length; i++) gestures[i] = Gesture.Parse(defaults[i]);
        return gestures;
    }

    // Fixed entries kept off the F1 card and the script flyout: they are listed so no binding can take them (and the settings page
    // shows them), but they are what every editor or menu bar does, not a cheat sheet. Everything the old card listed stays on it.
    private static string[] NotInCardIds() =>
    [
        "file.exit", "menu.file", "menu.connections", "menu.view", "menu.script", "menu.tools", "menu.help",
        "script.find", "script.copy", "script.cut", "script.paste", "script.undo", "script.redo", "script.select-all",
        "script.copy-insert", "script.delete-word-left", "script.delete-word-right", "script.document-start", "script.document-end",
        "script.word-move", "script.scroll-select-ends",
        "script.indent", "script.outdent", "script.chord-prefix",
        "table.filter-where", "table.filter-columns", "table.next-page", "table.previous-page", "table.delete-row", "table.insert-row",
        "grid.view-value",
    ];

    private static ShortcutCommand[] Build()
    {
        var all = BuildAll();
        var hidden = new HashSet<string>(NotInCardIds(), StringComparer.Ordinal);
        var named = all.Where(c => hidden.Contains(c.Id)).ToList();
        if (named.Count != hidden.Count || named.Any(c => c.Rebindable)) throw new InvalidOperationException("NotInCard names an unknown or a rebindable shortcut.");
        return [.. all.Select(c => hidden.Contains(c.Id) ? c with { InCard = false } : c)];
    }

    private static ShortcutCommand[] BuildAll() =>
    [
        .. GlobalCommands(),
        .. TableTabCommands(),
        .. ScriptEditorCommands(),
        .. ResultTabCommands(),
        .. FixedGlobal(),
        .. FixedScriptEditor(),
        .. FixedTableTab(),
        .. FixedGrid(),
        .. FixedNavigator(),
        .. FixedDiagram(),
        .. FixedPlan(),
        .. FixedCompare(),
        .. FixedClaudePanel(),
        .. FixedPopup(),
        .. FixedActionTab(),
    ];

    // ---- rebindable ----

    private static ShortcutCommand[] GlobalCommands() =>
    [
        R(ShortcutScope.Global, "Navigate", "app.command-palette", "Command palette", "Command palette: run any command", "Ctrl+Shift+K"),
        R(ShortcutScope.Global, "Navigate", "go.table", "Go to table", "Go to a table or object of the selected connection", "Ctrl+T"),
        R(ShortcutScope.Global, "Navigate", "go.table-anywhere", "Go to table in all connections", "Go to a table or object in any connection", "Ctrl+Shift+P"),
        R(ShortcutScope.Global, "Navigate", "go.search", "Search in scripts and data", "Search in scripts and in the data of a database", "Ctrl+Alt+F"),
        R(ShortcutScope.Global, "Navigate", "view.navigator", "Show or hide the navigator", "Hide or show the navigator", "Ctrl+B"),
        R(ShortcutScope.Global, "Tabs", "file.new-script", "New SQL script", "New SQL script", "Ctrl+N"),
        R(ShortcutScope.Global, "Tabs", "file.open-script", "Open script file", "Open a script file", "Ctrl+O"),
        R(ShortcutScope.Global, "Tabs", "tab.close", "Close tab", "Close the tab", "Ctrl+W"),
        R(ShortcutScope.Global, "Tabs", "tab.next", "Next tab (most recent first)", "Next tab (most recent first)", "Ctrl+Tab"),
        R(ShortcutScope.Global, "Tabs", "tab.previous", "Previous tab (oldest first)", "Previous tab (oldest first)", "Ctrl+Shift+Tab"),
        R(ShortcutScope.Global, "Tabs", "tab.reopen", "Reopen closed tab", "Reopen the last closed tab", "Ctrl+Shift+T"),
        R(ShortcutScope.Global, "Tabs", "go.history", "Query history", "Query history: search, re-open or re-run past statements", "Ctrl+Shift+H"),
        R(ShortcutScope.Global, "Help", "app.settings", "Settings", "Open the settings", "Ctrl+OemComma"),
        R(ShortcutScope.Global, "Help", "app.shortcuts", "Keyboard shortcuts", "This list", "F1"),
        R(ShortcutScope.Global, "Linked databases", "tab.next-database", "Next database of the group", "Next database of the group", "Ctrl+Alt+PageDown"),
        R(ShortcutScope.Global, "Linked databases", "tab.previous-database", "Previous database of the group", "Previous database of the group", "Ctrl+Alt+PageUp"),
    ];

    private static ShortcutCommand[] TableTabCommands() =>
    [
        R(ShortcutScope.TableTab, "Table", "table.reload", "Reload table", "Reload", "F5"),
        R(ShortcutScope.TableTab, "Table", "table.jump-column", "Jump to column", "Jump to a column", "Ctrl+L"),
    ];

    private static ShortcutCommand[] ScriptEditorCommands()
    {
        const ShortcutScope S = ShortcutScope.ScriptEditor;
        const string Cursors = " (some graphics drivers take these keys: use Alt+click or Alt+drag)";
        return
        [
            R(S, "Script", "script.run-statement", "Run statement", "Run the statement", "Ctrl+Enter"),
            R(S, "Script", "script.run-all", "Run whole script", "Run the script", "F5"),
            R(S, "Script", "script.run-statement-group", "Run statement on the group", "Run the statement on the whole group", "Ctrl+Shift+Enter"),
            R(S, "Script", "script.run-all-group", "Run script on the group", "Run the script on the group", "Ctrl+Shift+F5"),
            R(S, "Script", "script.complete", "Complete", "Complete tables, columns and keywords", "Ctrl+Space"),
            R(S, "Script", "script.go-to-definition", "Go to definition", "Go to the definition of the name: table data, view source, column, routine, alias or CTE declaration", "F12"),
            R(S, "Script", "script.estimated-plan", "Show estimated execution plan", "Show the estimated execution plan (nothing runs)", "Ctrl+L"),
            R(S, "Script", "script.actual-plan", "Include actual execution plan", "Include the actual execution plan in the runs", "Ctrl+M"),
            R(S, "Script", "script.format", "Format SQL", "Format the selection, or the whole script", "Ctrl+Shift+F"),
            R(S, "Script", "script.toggle-comment", "Comment or uncomment lines", "Comment or uncomment the selected lines", "Ctrl+OemQuestion", "Ctrl+Divide"),
            R(S, "Script", "script.block-comment", "Block comment", "Block comment /* */ on or off", "Shift+Alt+A"),
            R(S, "Script", "script.move-up", "Move lines up", "Move the lines up", "Alt+Up"),
            R(S, "Script", "script.move-down", "Move lines down", "Move the lines down", "Alt+Down"),
            R(S, "Script", "script.duplicate-down", "Duplicate lines down", "Duplicate the lines below", "Shift+Alt+Down"),
            R(S, "Script", "script.duplicate-up", "Duplicate lines up", "Duplicate the lines above", "Shift+Alt+Up"),
            R(S, "Script", "script.delete-lines", "Delete lines", "Delete the lines", "Ctrl+D"),
            R(S, "Script", "script.next-occurrence", "Add next occurrence as a cursor", "Select the word, then add its next occurrence as one more cursor", "Ctrl+F3"),
            R(S, "Script", "script.previous-occurrence", "Drop the last cursor", "Drop the last cursor added (with one cursor: the previous occurrence)", "Ctrl+Shift+F3"),
            R(S, "Script", "script.all-occurrences", "Cursor on every occurrence", "A cursor on every occurrence of the word or the selection", "Ctrl+Shift+L"),
            R(S, "Script", "script.cursor-above", "Add cursor above", "Add a cursor on the line above" + Cursors, "Ctrl+Alt+Up"),
            R(S, "Script", "script.cursor-below", "Add cursor below", "Add a cursor on the line below" + Cursors, "Ctrl+Alt+Down"),
            R(S, "Script", "script.cursors-at-line-ends", "Cursors at line ends", "A cursor at the end of every selected line", "Shift+Alt+I"),
            R(S, "Script", "script.fold", "Fold block", "Fold the block at the caret (or click the chevron in the gutter)", "Ctrl+Shift+OemOpenBrackets", "Ctrl+Shift+Subtract"),
            R(S, "Script", "script.unfold", "Unfold block", "Unfold the block at the caret", "Ctrl+Shift+OemCloseBrackets", "Ctrl+Shift+Add"),
            R(S, "Script", "script.zoom-in", "Larger editor font", "Larger editor font (Ctrl+wheel and the numpad + too)", "Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus"),
            R(S, "Script", "script.zoom-out", "Smaller editor font", "Smaller editor font (Ctrl+wheel and the numpad - too)", "Ctrl+OemMinus", "Ctrl+Subtract"),
            R(S, "Script", "script.zoom-reset", "Default editor font size", "Default editor font size", "Ctrl+D0", "Ctrl+NumPad0", "Ctrl+Shift+D0"),
            R(S, "Script", "file.save-script", "Save script", "Save the script or the action tab", "Ctrl+S"),
            R(S, "Script", "script.stop", "Stop the run", "Stop the run (Esc too, while it runs)", "Ctrl+Pause", "Ctrl+Cancel"),
            R(S, "Script", "script.switch-pane", "Switch between editor and results", "Move between the editor and the results", "F6"),
        ];
    }

    // Ctrl+1 to Ctrl+9: the top-row key also with Shift (AZERTY digits are shifted) and the numpad key.
    private static ShortcutCommand[] ResultTabCommands()
    {
        var tabs = new ShortcutCommand[9];
        for (var n = 1; n <= 9; n++)
            tabs[n - 1] = R(ShortcutScope.ScriptEditor, "Script", $"script.result-tab-{n}", $"Open result tab {n}", $"Open result tab {n}",
                $"Ctrl+D{n}", $"Ctrl+Shift+D{n}", $"Ctrl+NumPad{n}");
        return tabs;
    }

    // ---- fixed ----

    // The menu bar of MainWindow.axaml: Alt+letter opens a menu (mnemonics _File, _Connections, _View, _Script, _Tools, _Help).
    private static ShortcutCommand[] FixedGlobal() =>
    [
        X(ShortcutScope.Global, "Menus", "file.exit", "Exit", "Close the window", "Alt+F4"),
        X(ShortcutScope.Global, "Menus", "menu.file", "File menu", "Open the File menu", "Alt+F"),
        X(ShortcutScope.Global, "Menus", "menu.connections", "Connections menu", "Open the Connections menu", "Alt+C"),
        X(ShortcutScope.Global, "Menus", "menu.view", "View menu", "Open the View menu", "Alt+V"),
        X(ShortcutScope.Global, "Menus", "menu.script", "Script menu", "Open the Script menu", "Alt+S"),
        X(ShortcutScope.Global, "Menus", "menu.tools", "Tools menu", "Open the Tools menu", "Alt+T"),
        X(ShortcutScope.Global, "Menus", "menu.help", "Help menu", "Open the Help menu", "Alt+H"),
        X(ShortcutScope.Global, "Help", "app.close-shortcuts", "Close the shortcuts list", "Close this list", "Escape"),
    ];

    // The editor's own keys (AvaloniaEdit, and ScriptTabView.MultiCursor which repeats them at every cursor), and the Ctrl+K chords.
    private static ShortcutCommand[] FixedScriptEditor()
    {
        const ShortcutScope S = ShortcutScope.ScriptEditor;
        return
        [
            X(S, "Script", "script.find", "Find in the script", "Find in the script", "Ctrl+F"),
            X(S, "Script", "script.copy", "Copy", "Copy the selection", "Ctrl+C"),
            X(S, "Script", "script.cut", "Cut", "Cut the selection", "Ctrl+X"),
            X(S, "Script", "script.paste", "Paste", "Paste", "Ctrl+V"),
            X(S, "Script", "script.undo", "Undo", "Undo", "Ctrl+Z"),
            X(S, "Script", "script.redo", "Redo", "Redo", "Ctrl+Y", "Ctrl+Shift+Z"),
            X(S, "Script", "script.select-all", "Select all", "Select the whole script", "Ctrl+A"),
            X(S, "Script", "script.copy-insert", "Copy", "Copy the selection", "Ctrl+Insert"),
            X(S, "Script", "script.delete-word-left", "Delete word left", "Delete the word before the caret", "Ctrl+Back"),
            X(S, "Script", "script.delete-word-right", "Delete word right", "Delete the word after the caret", "Ctrl+Delete"),
            X(S, "Script", "script.document-start", "Go to the start", "Go to the start of the script", "Ctrl+Home"),
            X(S, "Script", "script.document-end", "Go to the end", "Go to the end of the script", "Ctrl+End"),
            // AvaloniaEdit's arrows and word movement: reserved too, or a global key on Ctrl+Right would kill word-right everywhere.
            X(S, "Script", "script.word-move", "Move or select by word", "Move the caret by word (with Shift: select)", "Ctrl+Left", "Ctrl+Right", "Ctrl+Shift+Left", "Ctrl+Shift+Right"),
            X(S, "Script", "script.scroll-select-ends", "Scroll, or select to the ends", "Scroll the script by a line (Ctrl+Up, Ctrl+Down), or select to its start or end", "Ctrl+Up", "Ctrl+Down", "Ctrl+Shift+Home", "Ctrl+Shift+End"),
            X(S, "Script", "script.indent", "Indent", "Indent the selected lines", "Tab"),
            X(S, "Script", "script.outdent", "Outdent", "Outdent the selected lines", "Shift+Tab"),
            T(S, "Script", "script.indent-outdent", "Indent or outdent", "Tab / Shift+Tab", "Indent or outdent the selected lines"),
            X(S, "Script", "script.escape", "Escape", "Stop the run, go back to one cursor, or close the signature card of a call", "Escape"),
            // The first key of the chords below: no user gesture may take it, or the chords could not start.
            X(S, "Script", "script.chord-prefix", "Chord prefix", "First key of the two-key chords (Ctrl+K, then Ctrl+D, C, U, L, 0 or J)", "Ctrl+K"),
            T(S, "Script", "script.chord-format", "Format SQL", "Ctrl+K, Ctrl+D", "Format the selection, or the whole script"),
            T(S, "Script", "script.chord-comment", "Comment lines", "Ctrl+K, Ctrl+C", "Comment the selected lines"),
            T(S, "Script", "script.chord-uncomment", "Uncomment lines", "Ctrl+K, Ctrl+U", "Uncomment the selected lines"),
            T(S, "Script", "script.chord-toggle-fold", "Fold or unfold block", "Ctrl+K, Ctrl+L", "Fold or unfold the block at the caret (the same keys on any keyboard)"),
            T(S, "Script", "script.chord-fold-all", "Fold all", "Ctrl+K, Ctrl+0", "Fold all"),
            T(S, "Script", "script.chord-unfold-all", "Unfold all", "Ctrl+K, Ctrl+J", "Unfold all"),
            T(S, "Script", "script.cursor-click", "Add or remove a cursor", "Alt+click / middle-click", "Add a cursor, or remove the one clicked"),
            T(S, "Script", "script.cursor-drag", "Cursor on every line of a column", "Alt+drag / middle-drag", "A cursor on every line of a column selection"),
            T(S, "Script", "script.ctrl-click", "Open the data of a table or view", "Ctrl+click", "Open the data of a table or view; else same as F12"),
            T(S, "Script", "script.right-click", "Editor menu", "Right-click", "Editor commands: run, plan, format, comment, clipboard"),
        ];
    }

    // The keys of TableTabView.OnKeyDown, and the editing keys of the table's grid (ResultGrid only has an editing session in a table tab).
    private static ShortcutCommand[] FixedTableTab()
    {
        const ShortcutScope S = ShortcutScope.TableTab;
        return
        [
            X(S, "Table", "table.edit-cell", "Edit cell", "Edit the cell", "F2"),
            // Ctrl+Shift+0 and the numpad 0 too, as the grid accepts them (ScriptTabKeys.DigitOf).
            X(S, "Table", "table.set-null", "Set the cell to NULL", "Set the cell to NULL", "Ctrl+D0", "Ctrl+Shift+D0", "Ctrl+NumPad0"),
            X(S, "Table", "table.review-save", "Save", "Save, or review the changes", "Ctrl+S"),
            X(S, "Table", "table.filter-where", "Filter with a WHERE clause", "Go to the WHERE box (on the Structure sub-tab: the filter box)", "Ctrl+F"),
            X(S, "Table", "table.filter-columns", "Filter by column", "Go to the first column filter", "Ctrl+Shift+F"),
            X(S, "Table", "table.next-page", "Next page", "Next page", "Alt+Right"),
            X(S, "Table", "table.previous-page", "Previous page", "Previous page", "Alt+Left"),
            X(S, "Table", "table.delete-row", "Delete the selected rows", "Delete the selected rows", "Delete"),
            X(S, "Table", "table.insert-row", "Add a row", "Add a row and edit it", "Insert"),
        ];
    }

    // ResultGrid: found in script results as in table tabs.
    private static ShortcutCommand[] FixedGrid()
    {
        const ShortcutScope S = ShortcutScope.Grid;
        const string Section = "Result and data grids";
        return
        [
            T(S, Section, "grid.select-rectangle", "Select a rectangle of cells", "Drag / Alt+click / Shift+arrows", "Select a rectangle of cells"),
            X(S, Section, "grid.select-columns", "Select whole columns", "Select whole columns", "Ctrl+Space"),
            X(S, Section, "grid.copy", "Copy", "Copy the cell or the selection", "Ctrl+C"),
            X(S, Section, "grid.copy-headers", "Copy with column names", "Copy with the column names", "Ctrl+Shift+C"),
            X(S, Section, "grid.advanced-copy", "Advanced copy", "Advanced copy: delimiter, quotes, NULL, dates", "Ctrl+Alt+C"),
            X(S, Section, "grid.export", "Export", "Export to a file", "Ctrl+E"),
            X(S, Section, "grid.view-value", "View value", "View the value of the cell", "Alt+Enter"),
        ];
    }

    // MainWindow.OnTreeKeyDown and OnWindowKeyDown (F5 with the navigator focused).
    private static ShortcutCommand[] FixedNavigator()
    {
        const ShortcutScope S = ShortcutScope.Navigator;
        return
        [
            X(S, "Navigate", "navigator.filter", "Filter the navigator", "Filter the navigator (while it has the focus)", "Ctrl+F"),
            X(S, "Navigate", "navigator.open", "Open the node", "Connect, open the selected table, or the definition of a routine", "Enter"),
            X(S, "Navigate", "navigator.edit", "Edit or rename the node", "Edit or rename the selected node", "F2"),
            X(S, "Navigate", "navigator.delete", "Delete the node", "Delete the selected node", "Delete"),
            X(S, "Navigate", "navigator.refresh", "Refresh schema", "Refresh schema (navigator focused)", "F5"),
        ];
    }

    // DiagramView, with the zoom keys of ZoomKeys.
    private static ShortcutCommand[] FixedDiagram()
    {
        const ShortcutScope S = ShortcutScope.Diagram;
        const string Section = "ER diagram";
        return
        [
            T(S, Section, "diagram.wheel-zoom", "Zoom with the wheel", "Mouse wheel", "Zoom around the cursor (with or without Ctrl)"),
            T(S, Section, "diagram.drag", "Pan the canvas", "Drag", "Pan the canvas, or move a table (Shift+wheel pans sideways)"),
            X(S, Section, "diagram.zoom-in", "Zoom in", "Zoom in (the numpad + too)", "Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus"),
            X(S, Section, "diagram.zoom-out", "Zoom out", "Zoom out (the numpad - too)", "Ctrl+OemMinus", "Ctrl+Subtract"),
            X(S, Section, "diagram.zoom-fit", "Fit the diagram", "Fit the whole diagram in the window", "Ctrl+D0", "Ctrl+NumPad0", "Ctrl+Shift+D0"),
            X(S, Section, "diagram.find", "Find a table", "Find a table (Enter: next match)", "Ctrl+F"),
            X(S, Section, "diagram.open-table", "Open the table", "Open the data of the selected table", "Enter"),
        ];
    }

    // PlanView and PlanCompareView, with the zoom keys of ZoomKeys.
    private static ShortcutCommand[] FixedPlan()
    {
        const ShortcutScope S = ShortcutScope.Plan;
        const string Section = "Execution plan";
        return
        [
            T(S, Section, "plan.wheel-zoom", "Zoom with the wheel", "Mouse wheel", "Zoom around the cursor (with or without Ctrl)"),
            T(S, Section, "plan.drag", "Pan the plan", "Drag", "Pan the plan (Shift+wheel pans sideways)"),
            X(S, Section, "plan.zoom-in", "Zoom in", "Zoom in (the numpad + too)", "Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus"),
            X(S, Section, "plan.zoom-out", "Zoom out", "Zoom out (the numpad - too)", "Ctrl+OemMinus", "Ctrl+Subtract"),
            X(S, Section, "plan.zoom-reset", "Fit the plan", "Fit the plan (or both compared plans) in the window", "Ctrl+D0", "Ctrl+NumPad0", "Ctrl+Shift+D0"),
        ];
    }

    private static ShortcutCommand[] FixedCompare() =>
    [
        X(ShortcutScope.Compare, "Result comparison", "compare.next-difference", "Next difference", "Next difference", "F8"),
        X(ShortcutScope.Compare, "Result comparison", "compare.previous-difference", "Previous difference", "Previous difference", "Shift+F8"),
    ];

    // ClaudePanelView: its own keys, the script tab ignores keys typed there.
    private static ShortcutCommand[] FixedClaudePanel() =>
    [
        X(ShortcutScope.ClaudePanel, "Claude panel", "claude.prepare", "Prepare the question", "Prepare the question typed (nothing is sent before you see it the first time)", "Ctrl+Enter"),
        X(ShortcutScope.ClaudePanel, "Claude panel", "claude.stop-or-close", "Stop or close", "Stop the question, then close the panel", "Escape"),
    ];

    // ActionTabView: the keys of a focused tile.
    private static ShortcutCommand[] FixedActionTab() =>
    [
        X(ShortcutScope.ActionTab, "Action tab", "action.move-earlier", "Move tile back", "Move the focused tile one place back", "Alt+Left", "Alt+Up"),
        X(ShortcutScope.ActionTab, "Action tab", "action.move-later", "Move tile forward", "Move the focused tile one place forward", "Alt+Right", "Alt+Down"),
        X(ShortcutScope.ActionTab, "Action tab", "action.narrower", "Narrower tile", "Make the focused tile narrower", "Shift+Alt+Left"),
        X(ShortcutScope.ActionTab, "Action tab", "action.wider", "Wider tile", "Make the focused tile wider", "Shift+Alt+Right"),
        X(ShortcutScope.ActionTab, "Action tab", "action.shorter", "Shorter tile", "Make the focused tile shorter", "Shift+Alt+Up"),
        X(ShortcutScope.ActionTab, "Action tab", "action.taller", "Taller tile", "Make the focused tile taller", "Shift+Alt+Down"),
        X(ShortcutScope.ActionTab, "Action tab", "action.minimise", "Minimise tile", "Minimise or restore the focused tile", "Alt+M"),
        X(ShortcutScope.ActionTab, "Action tab", "action.minimise-all", "Minimise all tiles", "Minimise or restore every tile", "Shift+Alt+M"),
        T(ShortcutScope.ActionTab, "Action tab", "action.restore", "Back to all tiles", "Esc (tile)", "Cancel a drag, or leave the enlarged tile"),
    ];

    // The overlays: quick open, command palette, search.
    private static ShortcutCommand[] FixedPopup() =>
    [
        X(ShortcutScope.Popup, "Navigate", "popup.toggle-type", "Toggle an object type", "In the quick open: search tables, views, procedures, functions, columns (on / off)",
            "Alt+D1", "Alt+D2", "Alt+D3", "Alt+D4", "Alt+D5"),
        X(ShortcutScope.Popup, "Command palette", "popup.confirm", "Confirm", "Run the command, or open its choices", "Enter"),
        X(ShortcutScope.Popup, "Help", "popup.close", "Close", "Close the search, the quick open or the command palette", "Escape"),
        X(ShortcutScope.Popup, "Search box", "popup.switch-scope", "Switch scope", "Switch between this connection and all connections", "Tab"),
        X(ShortcutScope.Popup, "Command palette", "popup.back", "Back", "Back from the choices (empty search box)", "Back"),
        X(ShortcutScope.Popup, "Command palette", "popup.first", "First command", "First command", "Home"),
        X(ShortcutScope.Popup, "Command palette", "popup.last", "Last command", "Last command", "End"),
    ];
}
