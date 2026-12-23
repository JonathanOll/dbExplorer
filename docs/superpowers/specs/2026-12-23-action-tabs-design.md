# Action tabs: run Claude's queries from buttons

## Intent

The user asks Claude for scripts ("insert test data in these databases"). Claude opens one tab with a button per step
(insert, check, delete). Each button may target another database. The tab can be saved to a file and reopened like a script.

## Approaches

- **A. A new tab kind, one card per action (chosen by the user).** Several databases per tab come naturally.
- **B. A script tab with a button per block.** Editable and saveable for free, but a tab has one connection.
- **C. Several script tabs.** Almost no code, no buttons.

## The tab

One card per action, top to bottom: label, optional description, connection chip + name + environment badge, the SQL
(always visible, read-only, selectable), **Run** / **Stop**, **Open in script**, and below them the result of the last run
(status line, errors, result grids of bounded height).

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

New MCP tool `open_action_tab(title?, actions[1..20])`, each action `{label, connection, sql, description?}`
(label ≤ 80, description ≤ 500, sql ≤ 100,000 each, the whole call must fit the pipe message). Same rules as
`open_script_tab`: connection allowed (production never), no document engine, app started when closed, the 20 proposed
tabs cap, text normalised with `Visible`, logged in the activity log. Claude does not receive the results.
`get_active_tab` keeps answering for script tabs only.

The promise in `docs/claude-code.md` changes: nothing runs by itself, but a button runs Claude's SQL when the user
clicks it.

## Files

- Extension `.dbxactions`, UTF-8 JSON: `{ "version": 1, "title", "actions": [{ "label", "description",
  "connectionId", "connectionName", "sql" }] }`. No secrets, no results.
- A connection is found by id, else by name when exactly one saved connection has that name (files shared by Git).
- `Ctrl+S` saves (first time: the library "Save script" dialog), **Save as** works too. A tab from Claude is unsaved
  until then: closing it or quitting asks Save / Discard. A saved tab is never dirty (cards are not editable).
- The script library lists `.dbxactions` files; **Open script file…**, the tree, recent files, reopen closed tab and
  session restore open them as action tabs. Session restore stores them as a `Script` entry with that file path, so an
  older build still reads `session.json`. Unsaved action tabs are not restored.
- A file that cannot be read, or whose connections are all unknown, opens nothing and says why in the status bar.
