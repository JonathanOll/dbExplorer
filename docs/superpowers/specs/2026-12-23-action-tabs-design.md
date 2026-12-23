# Action tabs: run Claude's queries from buttons

## Intent

The user asks Claude for scripts ("insert test data in these databases"). Claude opens one tab with a button per step
(insert, check, delete). Each button may target another database. The tab can be saved to a file and reopened like a script.

## Approaches

- **A. A new tab kind, one card per action (chosen by the user).** Several databases per tab come naturally.
- **B. A script tab with a button per block.** Editable and saveable for free, but a tab has one connection.
- **C. Several script tabs.** Almost no code, no buttons.

## The tab

A grid of tiles, one per action, in a 12-column flow (order = position). A tile's width is a third, half, two thirds or
full; Claude picks it, else it follows the number of actions (1: full; 2 or 4: half; else third). A tile that would get
narrower than 270 px takes the next width up, and the rows of such a narrow layout fill the whole width. The tiles of a row
that show neither SQL nor result share their height, so their buttons line up.

A tile, top to bottom: drag grip, label and a **Writes** / **Destructive** badge; colour chip, engine, connection,
environment badge and read-only lock; the description (two lines, full text as tooltip); the SQL when unfolded; **Run**
(green, amber when it writes, red when it deletes or drops) / **Stop** and the icons SQL, width, **Open in script** and
enlarge; the status line (with collapse and clear); errors and result grids of bounded height.

- Tiles are resized with their right edge, bottom edge and corner (in the tile's padding, clear of the grid and the
  text). Width snaps to any count of 3 to 12 columns, never one the panel would widen by itself; the height is free, never
  under what the buttons and lines need; SQL and result share it and scroll. Live; `Esc` puts the size back, a double
  click is automatic again. Keyboard: `Shift+Alt+arrows`.
- The SQL is folded by default, per tile; **Show all SQL** / **Hide all SQL** on the toolbar.
- A tile is moved by dragging its header (insertion line, the list scrolls near the edges, `Esc` cancels) or with
  `Alt+arrows`; `Shift+Alt+Left` / `Right` change its width. Moving keeps results and runs.
- A tile is minimised to its header (chevron, double click on the header, `Alt+M`; all of them from the toolbar or
  `Shift+Alt+M`): grip, label, badge, connection, Run / Stop, then the verdict, the status or **Failed** (error as
  tooltip), and the change mark. It keeps its width, size, result and run; running it does not restore it. No height
  resize while minimised. Saved in the file, a layout change like the others.
- An enlarged tile takes the whole tab to read its result (`Esc` returns); it is not saved.

- Nothing runs when the tab opens or when a file is opened.
- One run per card at a time; cards are independent. Each run uses its own connection, statements autocommit, the first
  error stops the card. `BEGIN` / `COMMIT` inside one card works.
- A card whose SQL only reads runs at once. A card that may write (`ProductionWrites.MayWrite`, unknown counts as write)
  asks first: connection, environment, the whole SQL (scrolling); `DROP` / `TRUNCATE` / `ALTER` / `DELETE` are counted and
  `UPDATE` / `DELETE` without `WHERE` is named. A production connection goes through `ProductionGuard`, destructive
  statements listed first. A run that was not confirmed is read-only; a read-only connection refuses writes (runner).
- A card shows at most 20 result blocks (errors and result sets first), then "and N more statements".
- The connection is read from the saved configuration at click time. A deleted or unknown connection, or a document
  database, disables the card and says why.
- Runs are recorded in the query history like script runs. A run that changes the schema reloads it.
- No "run all", no card editing, no query parameters. Editing goes through **Open in script**.
- The tab's own colour and badge are those of the card with the highest environment.

## Claude

New MCP tool `open_action_tab(title?, actions[1..20])`, each action `{label, connection, sql, description?, width?}` (`width`: `third`, `half`, `two_thirds`, `full`)
(label ≤ 80, description ≤ 500, sql ≤ 100,000 each, the whole call must fit the pipe message). Same rules as
`open_script_tab`: connection allowed (production never), no document engine, app started when closed, the 20 proposed
tabs cap, text normalised with `Visible`, logged in the activity log. Claude does not receive the results.
`get_active_tab` also answers for an action tab in front: tab id, title and, per action, id, label, description,
connection name, SQL and width. Never results, statuses or errors. SQL too long for the reply is cut and marked
`sql_cut`. `open_action_tab` answers with the tab and action ids.

## Changing an open tab

`update_action_tab(tab, title?, actions)`: `actions` is the new list in display order, the fields of `open_action_tab`
plus `id` for an action that stays. For such an action a left-out `sql`, `description` or `width` stays as it is.

- Access: the integration on and **every** connection of the tab allowed (same for reading); one neutral refusal for a
  missing tab and a tab that may not be seen. New connections are checked like `open_action_tab`. Files count the same.
  The app is not started.
- Unchanged actions keep their tile (results, run, SQL fold). New and changed ones are marked until run or dismissed;
  left-out ones are removed and named in the banner. A running action (confirmation open included) is never changed or
  removed: the whole update is refused and names it. Nothing runs.
- One step back: **Undo Claude's changes** restores order, widths, title and the previous tiles; refused while a tile it
  would drop runs. **Keep** accepts. Marks and undo are not saved; ids are random and do not survive a restart.
- A saved tab whose content differs from its file is dirty, like a changed layout.

The promise in `docs/claude-code.md` changes: nothing runs by itself, but a button runs Claude's SQL when the user
clicks it.

## Checks

`checks` (at most 10 of `{column, operator, other_column | value, label?}`) and `expect_rows` (`{operator, value}`) on an
action, in `open_action_tab`, `update_action_tab` and the file (`checks` with `otherColumn`, `expectRows`). Declarative,
parsed by one strict parser (`ActionChecks.Parse`), evaluated in Core (`CheckEvaluator`, comparison rules in its summary)
on the last result set of a completed run. Verdicts: passed, failed, partial (cut result), nothing (no rows); a missing or
ambiguous column, or no result set, is failed. Rows are filtered in place (All / Failures / OK). Left out of an update for
an existing action (both), they stay; `checks: []` removes them. A change of rules marks the tile. Claude reads the rules
back, never a verdict or a result.

## Files

- Extension `.dbxactions`, UTF-8 JSON: `{ "version": 1, "title", "actions": [{ "label", "description",
  "connectionId", "connectionName", "sql", "width", "columns", "height", "showSql", "minimised" }] }`. No secrets, no results. `width`, `showSql` and `minimised` are
  optional (files without them still load, the version stays 1); a width that is no preset is written as `columns`,
  which an older build ignores, as `height`; the order of `actions` is the order of the tiles.
- A connection is found by id, else by name when exactly one saved connection has that name (files shared by Git).
- `Ctrl+S` saves (first time: the library "Save script" dialog), **Save as** works too. A tab from Claude is unsaved
  until then: closing it asks Save / Discard. A saved tab is dirty while its layout (order, widths, unfolded SQL, minimised) differs
  from the file, and asks the same way; putting the layout back makes it clean.
- The script library lists `.dbxactions` files; **Open script file…**, the tree, recent files, reopen closed tab and
  session restore open them as action tabs.
- A file that cannot be read, or whose connections are all unknown, opens nothing and says why in the status bar.

## Restart

Action tabs behave like script tabs.

- A tab with unsaved work (no file, or a layout that differs from it) has an autosave in `scripts/actions/<id>.json`
  (buttons, layout, "from Claude", the connection each button is tied to, file path; never results). Written when the tab
  opens, a second after a layout change, on tab change and at exit; deleted when the tab is saved, closed or discarded.
- Quitting does not ask while the autosave works; else it asks Save / Discard like a close.
- The tab comes back in its place with its dirty state; nothing runs. A copy written after `session.json` (crash) is
  brought back too. A copy is read like a hostile file; an unreadable one is kept and reported.
- A restored button keeps its connection: deleted, the card is off (a namesake does not take over). The tab stays even
  when none of its connections is left.
- `session.json`: no new tab kind. With a file: a `Script` entry with the path and `ActionId`. Without: the `Actions`
  list (id, position), which an older build ignores.
