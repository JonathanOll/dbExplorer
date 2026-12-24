# Keyboard shortcuts

Every shortcut of the app, with its default key. The same list is in the app (`F1`, and Settings > Shortcuts, which has
a filter box and **Copy as markdown**), written with the keys in force: this page shows the defaults, and every binding
can be changed in Settings > Shortcuts.

The keys are written for the US layout. A shortcut is bound to a key, not to the character it types, so on another
layout a punctuation key keeps its place in the shortcut but prints another character: the app shows the character of
**your** keyboard (the F1 list, the settings page, the script shortcuts, the menus and the tooltips), see
[Other keyboard layouts](#other-keyboard-layouts).

| Shortcut | Where | Action |
| --- | --- | --- |
| `Ctrl+Shift+K` | anywhere | Command palette: every command of the app, searchable (View > Command palette...; press again to close) |
| `Up` / `Down`, `PageUp` / `PageDown`, `Home` / `End` | command palette | Move the selection |
| `Enter` / `Tab` | command palette | Run the command / open the choices of a command that asks for one |
| `Backspace` (empty search box) / `Shift+Tab` | command palette, second step | Back to the previous step |
| `Esc` | command palette | Close it |
| `Ctrl+Alt+F` | anywhere | Search in scripts (open tabs and library) and in the data of a connection |
| `Ctrl+T` | anywhere | Quick open a table, view, procedure, function or column of the active connection; words in any order, and naming another database searches the others too ([Quick open](features.md#quick-open)) |
| `Ctrl+Shift+P` | anywhere | Quick open the same across all connections (metadata cache) |
| `Alt+1` ... `Alt+5` | quick open overlay | Switch tables / views / procedures / functions / columns on or off (remembered) |
| `Shift+Tab` | quick open overlay | Move to the type chips (`Tab` / arrows between them, `Space` or `Enter` toggles) |
| `Ctrl+,` | anywhere | Open the Settings dialog (Tools > Settings...) |
| `F1` | anywhere | Open this list of shortcuts, written with the keys in force (Help > Keyboard shortcuts; `Esc` closes it) |
| `Ctrl+Shift+T` | anywhere | Reopen the last closed tab (like a browser; press again to go further back; up to 50 are remembered; a table keeps its filters, a script its text, an action tab its buttons) |
| `Ctrl+Shift+H` | anywhere | Query history: search, filter, re-open or re-run the statements you ran (View > Query history) |
| `Ctrl+L` | table tab | Fuzzy-search a column and scroll to it |
| `F5` | table tab | Reload the data |
| `Ctrl+Space` | WHERE box | Complete a column, keyword or function (the list also opens while typing; `Enter` or `Tab` accept, `Esc` closes) |
| `Ctrl+F` | table tab | Go to the WHERE box; on the Structure sub-tab, go to its filter box (narrows the columns, indexes and foreign keys; `Esc` clears) |
| `Ctrl+Shift+F` | table tab | Go to the first column filter |
| `Ctrl+L` | script tab | Show the estimated execution plan of the selection / the statement under the cursor (nothing runs) |
| `Ctrl+M` | script tab | Include the actual execution plan in the next runs (switch) |
| `Ctrl+Enter` | Claude panel, request box | Prepare the question typed (nothing runs; see [Ask Claude](claude-code.md#ask-claude-from-dbexplorer)) |
| `Esc` | Claude panel | Stop the question, then close the panel |
| `Mouse wheel` / `Ctrl+wheel` | execution plan | Zoom around the cursor |
| `Drag` / `Shift+wheel` | execution plan | Pan the plan / pan it sideways |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0` | execution plan, plan comparison | Zoom in / zoom out / fit the plan (both plans when comparing); `Ctrl++` and the numpad keys too |
| `Mouse wheel` / `Ctrl+wheel` | ER diagram | Zoom around the cursor |
| `Drag` / `Shift+wheel` | ER diagram | Pan the canvas (or move a table) / pan sideways; arrows pan too |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0` | ER diagram | Zoom in / zoom out / fit the whole diagram; `Ctrl++` and the numpad keys too |
| `Ctrl+F` | ER diagram | Find a table (`Enter` next match, `Shift+Enter` previous, `Esc` clears) |
| `Enter` / double-click | ER diagram | Open the data of the selected table |
| `F8` / `Shift+F8` | result comparison | Next / previous difference (see [Compare results](compare.md)) |
| `Ctrl+N` | anywhere | New script tab on the active (or selected) connection |
| `Ctrl+O` | anywhere | Open a script file in a script tab, or a `.dbxactions` file in an action tab |
| `Enter` | navigator, a table or view / a procedure or function | Open its data / its definition |
| `Ctrl+F` | navigator | Filter the navigator (while it has the focus) |
| `F5` | navigator | Refresh the schema (navigator focused) |
| `Enter` / `F2` / `Delete` | navigator, a script or script folder | Open / rename / delete it (see [Script library](scripts.md#script-library)) |
| `Ctrl+Enter` | script tab | Run the statement under the cursor (ends at `;`, a `GO` line or a blank line) or the selection. A PartiQL tab (DynamoDB) uses the same keys for run, run all, stop, complete, comments, switching panes, result tabs and the text edits; the plan, format, group and save keys do not apply to it |
| `F5` | script tab | Run the whole script; in a table tab: reload the data |
| `Ctrl+Shift+F` | script tab | Format the selection, or the whole script when nothing is selected (see [SQL formatting](scripts.md#sql-formatting)) |
| `Ctrl+K, Ctrl+D` | script tab | Same as `Ctrl+Shift+F` |
| `Ctrl+K, Ctrl+C` / `Ctrl+K, Ctrl+U` | script tab | Comment / uncomment the selected lines (after `Ctrl+K`, a key that completes no chord is ignored) |
| `Ctrl+/` | script tab | Comment or uncomment the selected lines (`-- `); `Ctrl+:` on AZERTY, the numpad `/` too |
| `Shift+Alt+A` | script tab | Put `/* */` around the selection (or the current line), or take it off |
| `Alt+Up` / `Alt+Down` | script tab | Move the selected lines up / down one line |
| `Shift+Alt+Down` / `Shift+Alt+Up` | script tab | Duplicate the selected lines below / above |
| `Ctrl+D` | script tab | Delete the selected lines |
| `Ctrl+F3` | script tab | Select the word at the cursor, then add the next place the selected text appears as one more cursor (ignores case, wraps around; a whole word is matched as a word, outside strings and comments) |
| `Ctrl+Shift+F3` | script tab | With several cursors: drop the last one added. With one: select the previous place the selected text appears |
| `Ctrl+Shift+L` | script tab | A cursor on every place the selected text (or the word at the cursor) appears |
| `Alt+click` / `middle-click` | script editor | Add a cursor, or remove the one clicked |
| `Ctrl+Alt+Up` / `Ctrl+Alt+Down` | script tab | Add a cursor on the line above / below (same column, tabs counted as they show). Some graphics drivers (Intel) take these keys to rotate the screen: `Alt+click` and `Alt+drag` do the same |
| `Shift+Alt+I` | script tab | A cursor at the end of every selected line |
| `Alt+drag` / `middle-drag` | script editor | Column selection: one cursor (or selection) per line (the middle button is the wheel click) |
| `Esc` / click | script tab, several cursors | Back to one cursor. While there are several, typing, `Backspace`, `Delete`, `Ctrl+Backspace` / `Ctrl+Delete`, `Enter`, `Tab` / `Shift+Tab`, the arrows, `Home` / `End` (with `Shift` and `Ctrl`), `Ctrl+C` / `Ctrl+X` / `Ctrl+V` (also from the right-click menu) act at every cursor (a paste with one line per cursor gives each its line). `Up` / `Down` keep each cursor's column across shorter lines. The line commands (`Alt+Up` / `Alt+Down`, `Shift+Alt+Up` / `Shift+Alt+Down`, `Ctrl+D`, `Ctrl+/`, `Ctrl+K Ctrl+C` / `Ctrl+K Ctrl+U`, `Shift+Alt+A`) act on the lines of every cursor, lines that follow each other as one block. `Ctrl+Space` completes when every cursor has typed the same word, and the item goes in at each. Each is one undo step: `Ctrl+Z` and `Ctrl+Y` / `Ctrl+Shift+Z` bring the cursors back with the text. `Ctrl+A`, `PageUp` / `PageDown` and `Ctrl+Home` / `Ctrl+End` go back to one cursor |
| `Ctrl+Shift+[` / `Ctrl+Shift+]` | script tab | Fold / unfold the block at the cursor: a statement over several lines, `BEGIN ... END`, `CASE ... END`, a sub-query, a comment, a `$$` body, a `-- region` (or click the chevron in the gutter; a click on the `… N lines` pill unfolds it). On AZERTY: `Ctrl+Shift+)` / `Ctrl+Shift+^` |
| `Ctrl+Shift+Num -` / `Ctrl+Shift+Num +` | script tab | Fold / unfold the block at the cursor with the numpad (any layout) |
| `Ctrl+K, Ctrl+L` | script tab | Unfold the folded block at the cursor, or fold it (letters only: the same keys on any layout) |
| `Ctrl+K, Ctrl+0` / `Ctrl+K, Ctrl+J` | script tab | Fold all / unfold all (also in the right-click menu) |
| `Esc` | script tab, signature card | Close the card that shows the signature of the call under the cursor (it opens after `(`, follows `,`, closes on `)`) |
| `Tab` / `Shift+Tab` | script tab, lines selected | Indent / outdent the selected lines |
| `Ctrl+=` / `Ctrl+-` / `Ctrl+0`, `Ctrl+wheel` | script editor | Larger / smaller / default editor font (10 to 24 px; the same setting as Settings > Editor > Font size). `Ctrl++` and the numpad `+` / `-` / `0` work too |
| `Ctrl+1` ... `Ctrl+9` | script tab | Open result tab 1 to 9 (top-row digits with or without `Shift`, or the numpad) |
| `F6` | script tab | Move between the editor and the results |
| `F12` | script editor | Go to the definition of the name: a table opens its data, a column its table, a view or a routine its source, an alias or a CTE puts the cursor on its declaration. Resting the pointer on a name shows a card (columns and keys of a table, type of a column, signature of a function) |
| `Ctrl+click` | script editor | Open the data of a table or view; any other name goes where `F12` goes. While `Ctrl` is held, a name that can be gone to is underlined |
| right-click | script editor | Editor menu: run, run all, explain plan, go to definition, format, comment, cut / copy / paste, select all |
| `Esc` / `Enter` | script tab, "no WHERE" band | Do not run the UPDATE / DELETE without WHERE (the focused, safe choice) |
| `Ctrl+Shift+Enter` | script tab on a connection in a group | Run the statement under the cursor / the selection on **every database of the group** (read-only, see [Linked database groups](groups.md)); in a script tab that is not in a group the status bar only says so (no ordinary run) |
| `Ctrl+Shift+F5` | script tab on a connection in a group | Run the whole script on every database of the group (read-only) |
| `Ctrl+S` | script tab / action tab / table tab | Save the script or the action tab (the first time: name and library folder) / review the SQL and apply staged edits |
| `Ctrl+W` | anywhere | Close the active tab |
| `Alt+Up` / `Alt+Left`, `Alt+Down` / `Alt+Right` | action tab, a step focused | Move the step one place up / down |
| `Shift+Alt+Up` / `Shift+Alt+Down` | action tab, a step focused | Make the step shorter / taller |
| `Shift+Alt+Left` / `Shift+Alt+Right` | action tab, a step focused | Make every step narrower / wider |
| `Alt+M` | action tab, a step focused | Minimise the step to its title row, or restore it |
| `Shift+Alt+M` | action tab | Minimise every step, or restore them all |
| `Esc` | action tab | Cancel a step drag or resize, or leave the enlarged step |
| `Ctrl+Tab` | anywhere | The tab used before this one (back and forth between two tabs); keep Ctrl held and press Tab again for the one before that, and so on, like Visual Studio / VS Code. The tabs passed through do not count as used |
| `Ctrl+Shift+Tab` | anywhere | The least recently used tab; with Ctrl held, each further press goes back towards the most recent one |
| `Ctrl+Alt+PageDown` | table / script tab on a connection in a group | Switch the tab to the next database of the group (wraps around) |
| `Ctrl+Alt+PageUp` | table / script tab on a connection in a group | Switch the tab to the previous database of the group (wraps around; with several groups, the group picked in the selector) |
| `Ctrl+B` | anywhere | Hide or show the navigator (View > Navigator) |
| `Alt+F4` | anywhere | Close the window |
| `Alt+F` / `Alt+C` / `Alt+V` / `Alt+S` / `Alt+T` / `Alt+H` | anywhere | Open the File / Connections / View / Script / Tools / Help menu |
| `Alt+Right` / `Alt+Left` | table tab | Next / previous page |
| `Delete` | table grid | Delete the selected rows |
| `Insert` | table grid | Add a row and edit it |
| `Alt+Enter` | result and table grids | View the value of the cell |
| `Ctrl+F` | script editor | Find in the script |
| `Ctrl+Space` | script tab | Complete tables, columns and keywords |
| `Ctrl+C` / `Ctrl+X` / `Ctrl+V` | script editor | Copy / cut / paste |
| `Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z` | script editor | Undo / redo / redo |
| `Ctrl+A` | script editor | Select the whole script |
| `Ctrl+Backspace` / `Ctrl+Delete` | script editor | Delete the word before / after the caret |
| `Ctrl+Home` / `Ctrl+End` | script editor | Go to the start / to the end of the script |
| `Ctrl+Left` / `Ctrl+Right` | script editor | Move the caret by word (with `Shift`: select by word) |
| `Ctrl+Up` / `Ctrl+Down` | script editor | Scroll the script by a line |
| `Ctrl+Shift+Home` / `Ctrl+Shift+End` | script editor | Select to the start / to the end of the script |
| `Ctrl+K` | script editor | First key of the two-key chords above (it cannot be given to another command) |
| `Ctrl+Insert` | script editor | Copy the selection (same as `Ctrl+C`) |
| `Esc` | quick open overlay | Close the overlay |
| `Esc` | table tab | Discard staged edits: specified in the design, **not wired yet** (use the Revert button; in a cell editor Esc cancels that edit) |
| `Ctrl+0` | table grid, cell selected | Set the cell to NULL (staged); with a cell or column selection, every selected cell |
| `Ctrl+Break` | script tab | Cancel the running query, or the running group run (all databases) |
| `F2` | table grid | Edit the cell |
| `Ctrl+C` / `Ctrl+Shift+C` | result and table grids | Copy the cell or the selection / with the column names (tab separated) |
| `Ctrl+Alt+C` | result and table grids | [Advanced copy](export.md#advanced-copy) |
| `Ctrl+E` | result and table grids | [Export to a file](export.md#export-to-a-file) |
| `Shift+arrows` / `Alt+click` / drag | result and table grids | Select a rectangle of cells |
| `Ctrl+Space` / `Ctrl+click` on a header | result and table grids | Select (or unselect) whole columns |
| `Esc` | result and table grids | Drop the cell or column selection |

## Changing a shortcut

Settings > **Shortcuts** (`Ctrl+,`) lists every command with its keys. Click the **+** key box of a row (or focus it and
press `Enter` / `Space`): it says *Press keys...*; press the combination. Modifier keys alone wait, `Esc` cancels, clicking
elsewhere cancels. The key is added to the row (a row can have several keys; the cross of a key removes it), and every menu,
tooltip and key hint of the app follows at once.

- A key needs `Ctrl` or `Alt` unless it is a function key (`F1`-`F24`), so typing is never stolen. A refused key leaves a red
  line under the row that says why; click the box again to try another.
- A key already used by another command asks before it is taken from it. A fixed key (the greyed rows: editor keys, chords,
  grid keys) cannot be taken: the row says which command keeps it.
- `Ctrl+Alt` with a character key is applied with an amber warning: on AZERTY and other layouts `AltGr` is `Ctrl+Alt`, so
  that combination also types a character.
- The undo button of a row puts back its default keys; **Reset to defaults** in the page header puts back all of them.
- **Preset** (under the filter box): Visual Studio, VS Code or Rider. Pick one and press **Apply**: it replaces *all* your
  custom shortcuts, after a confirmation that counts the shortcuts that go and names the commands left without a key. A
  preset is an action, not a mode: nothing remembers which one you applied, and every row stays editable afterwards.

The defaults are the table above; in the code they live in `ShortcutCatalogue` (`src/DbExplorer.Core/Shortcuts/`). Only the
changes are saved, in `config.json` (section `Settings`, `KeyBindings.Overrides`: command id -> its keys, an empty list for a
command left without a key), so a new default reaches every command you did not change.

## Other keyboard layouts

The shortcuts follow the key, as in VS Code on Windows. Letters, `Enter`, `F` keys, arrows and the numpad are the same
everywhere; the keys below change. With French AZERTY nothing needs `AltGr`:

| US QWERTY | French AZERTY | Action |
| --- | --- | --- |
| `Ctrl+/` | `Ctrl+:` (or numpad `/`) | Comment or uncomment the lines; `Ctrl+K, Ctrl+C` / `Ctrl+K, Ctrl+U` on any layout |
| `Ctrl+Shift+[` / `Ctrl+Shift+]` | `Ctrl+Shift+)` / `Ctrl+Shift+^` | Fold / unfold; `Ctrl+Shift+Num -` / `Ctrl+Shift+Num +` or `Ctrl+K, Ctrl+L` on any layout |
| `Ctrl+=` / `Ctrl++` | `Ctrl+=` / `Ctrl++` | Larger editor font, zoom a plan or a diagram in (numpad `+` too) |
| `Ctrl+-` | `Ctrl+Num -` | Smaller editor font, zoom out: AZERTY has no key of its own for `-` (`Ctrl+6` is result tab 6) |
| `Ctrl+0` | `Ctrl+0` (the `à` key, with or without `Shift`, or numpad `0`) | Default font size, fit a plan or a diagram, set a cell to NULL; `Ctrl+K, Ctrl+0` folds all |
| `Ctrl+1` ... `Ctrl+9` | `Ctrl+1` ... `Ctrl+9` (top-row keys, with or without `Shift`, or the numpad) | Result tab 1 to 9 |
| `Alt+1` ... `Alt+5` | `Alt+1` ... `Alt+5` (same) | Quick open type chips |
| `Ctrl+,` | `Ctrl+,` | Settings |
