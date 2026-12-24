# Scripts

Scripts are plain `.sql` files. This page covers keeping them (the library), action files and test sets, finding what you ran (the history), query
parameters, laying them out (the formatter) and searching them. Running them, one connection per tab and restoring tabs are in
[Features](features.md#script-runner).

## Script library

![Script library in the navigator, dark](ui/after/script-library-dark.png)

Scripts you keep live in a **library**: plain `.sql` files in `%APPDATA%\dbExplorer\library\`, organised in real
sub-folders (any depth). Nothing is stored twice: a script tab simply points at its file, so saving, autosave and "open in
Explorer" work like for any file. The **Scripts** section of the navigator (View > Show scripts) lists it, folders first,
names in natural order (`q2` before `q10`).

- **Open**: double-click or `Enter` on a script. It opens on the active (or last selected) connection; a script that is
  already open just gets its tab back.
- **Save**: `Ctrl+S` on a script that was never saved asks for a **name and a library folder** (with **New folder...**); a
  name that exists is never overwritten (`name (2).sql`). **Choose another location...** uses the system file dialog, as does
  File > **Save script as...** at any time. A script that already has a file keeps saving silently to it.
- **Organise** (right-click, `F2` rename, `Delete`): rename, duplicate, move to a folder (or drag it onto a folder), delete (asks;
  a folder says how many scripts it holds; files are deleted for good), new script / new folder here, copy path, show in
  Explorer, refresh, open the library folder. Names cannot contain `\ / : * ? " < > |` or `..`; nothing leaves the library
  folder and a move or rename never overwrites. An open tab follows its file when it is renamed or moved.
- **Recent scripts**: File > **Recent scripts** lists the last 20 scripts opened or saved (library or not), most recent
  first, the full path as tooltip; files that are gone are dropped. Kept in `recent-scripts.json`.
- The navigator filter box also matches script names.

## Action files

![Test sets in the navigator, dark](ui/after/test-sets-dark.png)

An [action tab](claude-code.md#action-tabs) (buttons proposed by Claude, each with its SQL and connection) is saved as a
`.dbxactions` file: UTF-8 JSON with the title, introduction and icon and, per button, the label, description, connection (id and name), SQL, and
its section, icon and note, its height, whether its SQL is shown or it is minimised, and the
checks on its result when it has any. The order of the buttons is the order of the steps; the width of older files is ignored.
It holds no connection password and no result, so it can be shared through Git; what is written in the SQL itself is in the
file as is.

- **Save** or `Ctrl+S` saves it (the first time with the **Save test set** dialog: a name and a test set folder), **Save as…** always uses
  the file dialog. A tab never saved, or whose steps were moved, resized or unfolded since, asks **Save** or **Discard**
  (or cancel) when you close it. Quitting asks nothing: like an unsaved script, the tab has an autosave copy (in
  `scripts\actions\`) and comes back at the next start, still unsaved, without its results. It asks at quit only when
  that copy cannot be written.
- They are kept apart from the scripts, in the **Test sets** section of the navigator (View > Show test sets), stored in
  `%APPDATA%\dbExplorer\testsets\`. Folders work as for scripts: new folder, rename, move (or drag), delete; a file is never
  dragged from one section to the other. Action files an earlier version saved among the scripts are moved there at start,
  with their sub-folders; nothing is overwritten. **Open script file...**, recent files, reopen closed tab and session
  restore open them as action tabs. Opening one runs nothing.
- A connection is found by its id, else by its name when exactly one saved connection has that name. A card whose
  connection is unknown is disabled and says why.
- A file that cannot be read, or whose connections are all unknown, opens nothing and the status bar says why.
- A file from someone else holds SQL and can name any of your connections, production included (writes there ask for the
  [production confirmation](environments.md)): read it before you click **Run**.

## Query history

Every statement you run from a script tab is recorded (when it ran: the failed or read-only-refused one is recorded with its
error, an estimated plan is marked as such). `Ctrl+Shift+H` or View > Query history opens the window:

- a search box that filters live on the SQL and the connection name, and the chips **All**, **Errors** and **This connection**
  (the connection of the active tab);
- the list, newest first: connection colour chip, two-line SQL preview, time ago (exact time in the tooltip), duration, rows, a
  *Failed* badge, an *Estimated / Actual plan* badge;
- the full statement and the error on the right, with **Copy SQL** and **Delete**; **Open in new tab** (`Enter`, double click)
  opens it on its connection (on the active one when that connection was deleted), **Run again** opens it and runs it;
  **Clear all…** asks before deleting everything. `Down` goes from the search box to the list, `Delete` removes the entry, `Esc` closes.

The history is a plain JSON-lines file (`history.jsonl` in the data folder), read only when the window opens, capped at the latest
5,000 statements; a statement longer than 20,000 characters is cut with a marker. A damaged line is skipped, an unwritable file only
means nothing is remembered. Tools > Settings > **Query history** switches the recording off (`RecordHistory` in `config.json`) and has a "Clear history" button
(asks for a second click; shows the number of entries and the file size).
Group runs (one statement on every database) are not recorded.

## Typing in the editor

- **Arrows on a selection** (without `Shift` or `Ctrl`): `Left` puts the caret at the start of the selection, `Right` at its
  end; `Up` and `Down` move one line from the start and from the end. After `Ctrl+A`, `Left` goes back to the top of the script.
- **Surround**: with text selected, typing `(`, `[`, `{`, `'` or `"` puts the pair around it. The text stays selected, so a
  second character wraps it again. One `Ctrl+Z` undoes it. A rectangular selection is replaced as usual.
- **Auto-close**: the same characters, typed without a selection, also add the closing one, with the caret between the two.
  Not before a word, a string or an opening bracket; for quotes, not after a word (except the `N'...'`, `E'...'` and `X'...'`
  prefixes), inside a string, a comment or a quoted identifier. `[` is not closed on PostgreSQL. On
  MySQL and MariaDB the backtick is paired too.
- Typing the closing character over one the editor added steps over it; `Backspace` in a still empty pair added by the
  editor removes both. Characters you typed yourself are never skipped or removed.
- **Tools > Settings > Editor > Close brackets and quotes** switches the auto-close off. Surrounding a selection stays.

## PartiQL on DynamoDB

A DynamoDB connection has **New PartiQL script** instead of "New SQL script". Its tab (`PartiQL 1`, `PartiQL 2`, ...) works
like a script tab: Run the statement at the cursor, Run all, Stop, completion, comments, result tabs, with the same keys
([shortcuts](shortcuts.md)). The text of an open tab is restored with the session, but nothing runs on open or restore.

- **Statements**: split on `;` and on blank lines, outside strings, quoted names, comments and brackets. One statement per run
  unit; two statements in one unit are refused ("run one statement at a time").
- **What runs**: `SELECT`, and `EXISTS(SELECT ...)`; on a connection that is **not read-only**, also these write shapes:
  `INSERT INTO "table" VALUE {...}`, `UPDATE "table" SET a = ... [REMOVE b] WHERE <full key>` and
  `DELETE FROM "table" WHERE <full key>`. The check is lexical, on tokens: any other statement with a write word (`REPLACE`,
  `UPSERT`, ...) is refused, so quote an attribute that has such a name (`"value"`). It is a safety net, not a security
  boundary: use an IAM role that allows only what you want ([DynamoDB IAM policy](dynamodb-iam.md)).
- **Writes**: `UPDATE` and `DELETE` need the **full primary key** in `WHERE` (`pk = ... AND sk = ...`; both parts when the
  table has a sort key), so they touch one item. The table is described first; if that fails the statement is refused. An
  `UPDATE` cannot assign a key attribute. `RETURNING` is refused. A key that matches no item changes nothing ("no item matches
  this key"); an `INSERT` of an existing key changes nothing ("an item with this key already exists"). On a **read-only**
  connection every write is refused ("this connection is read-only, only SELECT and EXISTS statements run."); the flag is read
  again at each run.
- **Production**: on a Production connection a run that contains writes asks first, once for the whole run (Cancel is the
  default; "Don't ask again in this tab for 5 min" applies as for scripts). Declined: "Not run: the write was not confirmed."
  ([environments](environments.md)).
- **Parameters**: `?` is refused ("parameters (?) are not supported yet"). Write the value in the statement.
- **Scan warning**: a `SELECT` with no condition on the partition key (an `OR`, a `NOT`, `<>`, `begins_with` on the key, a
  condition on the sort key only all count) reads the whole table. The editor then shows "This SELECT has no condition on the
  partition key: it scans the whole table." once the table's description is known; deciding never connects or reads items.
  Running such a statement on a table over the scan threshold (**Settings > Data**) asks first.
- **Pages**: a run reads one page of at most 100 items evaluated. The result says `n items · x ms · r RCU`, plus `· more
  available` when the server returned a continuation token. A page can be short or empty while more is available: **Load more**
  reads the next page, one call per click, never a loop.
- **Engine limits** (DynamoDB, not dbExplorer): no aggregates (`COUNT`, `SUM`, ...), no `JOIN`, no `LIMIT` clause (the tab sets
  the page size), and `ORDER BY` needs a `WHERE` on the partition key. Reserved words used as attribute names must be quoted. An
  engine error is shown as `PartiQL: ...` in the result.
- **Not in this version**: `.partiql` files (open, save), formatting, plans, history, query groups.

## Query parameters

![The parameters band over the editor, light](ui/after/script-parameters-light.png)

A statement can keep its values apart: write a parameter where a value goes and the run asks for it. The values are sent
as real command parameters, never pasted into the SQL (no quoting to get right, no injection). What counts as a parameter
depends on the database; strings, comments, quoted identifiers and PostgreSQL dollar-quoted bodies are never looked into.

| Database | Parameters | Not parameters |
| --- | --- | --- |
| SQL Server | `@name` | variables `DECLARE`d in the script, `@@ROWCOUNT` and other `@@` functions, the argument names of an `EXEC p @arg = ...`, anything in a `CREATE` / `ALTER` of a procedure, function or trigger |
| PostgreSQL | `:name` (psql style) and `$1`, `$2`... | `::type` casts, `:=`, array slices `a[1:n]`, the `$n` of a function body or of a `PREPARE` |
| MySQL / MariaDB | `?` and `:name` (sent as `?`) | `@name` and `@@name`: user and system variables |
| SQLite | `?`, `?NNN`, `:name`, `@name`, `$name` | |

- **The band**: before the run, a band over the editor lists each parameter once (by name; an anonymous `?` is named after
  its position: `?1`, `?2`), with a value box, a type and a **NULL** check box. `Enter` runs, `Esc` runs nothing. The
  no-WHERE question comes first, and the read-only guard still refuses writes on a read-only connection.
- **Types**: **Auto** reads the text (an integer, a decimal with a dot, `true` / `false`, an ISO date `yyyy-mm-dd [hh:mm[:ss]]`,
  else text; `007` stays text, and SQLite keeps dates as text), or force **Text**, **Integer**, **Decimal**, **Boolean**,
  **Date/time**. A value that does not fit its type is flagged under its row and nothing runs. On PostgreSQL a text value
  is sent untyped, like a quoted literal, so `id = :id` with `42` works on an integer column.
- **Remembered per tab**: the band is pre-filled with the values given last in the tab. Right-click > **Parameters…** edits
  them without running (Save keeps them). They are kept while the tab is open, not saved with the tab.
- **Completion**: typing `@` (SQL Server, SQLite) or `:` (PostgreSQL, MySQL, SQLite) offers the parameters already written in
  the script (on SQL Server the declared variables too).
- Limits: a group run (one statement on several databases) does not ask and sends the text as written. On SQLite a `?` is
  numbered inside its own statement, so `?1` of two statements shares one value.

## Folding and the overview ruler

- **Folding**: a chevron in the gutter, right before the text, folds a statement written on several lines, a `BEGIN ... END`,
  `CASE ... END`, `IF` / `LOOP` / `WHILE` block, parentheses over several lines (a sub-query, a CTE body), a block comment or
  three line comments or more in a row, a PostgreSQL `$$` body, and the lines between `-- region` and `-- endregion`. The
  chevrons of open ranges show while the pointer is over the editor; folded ones always show. A folded range reads
  `… N lines`; a click on it unfolds it. `Ctrl+Shift+[` / `Ctrl+Shift+]` fold / unfold at the cursor, `Ctrl+K, Ctrl+0` /
  `Ctrl+K, Ctrl+J` fold / unfold everything (also in the right-click menu). Folds stay folded while you edit elsewhere, and
  when you come back to the tab. The ranges come from the engine's own lexer, a short pause after typing, off the UI thread.
- **Overview ruler**: the thin strip beside the vertical scrollbar shows the whole script at once: the statements of the last
  run (green, red when they failed), the error position, the statement `Ctrl+Enter` would run (accent), and, dimmer, the
  other occurrences of the word at the cursor, the matches of the find panel (`Ctrl+F`) and the cursors. A click scrolls there.

## SQL formatting

`Ctrl+Shift+F` (or `Ctrl+K, Ctrl+D`), the toolbar button next to Save and **Script > Format SQL** format the selection, or the whole script when
nothing is selected. It is one edit of the editor: `Ctrl+Z` brings the old text back in a single step, and the caret stays on
the token it was on. The formatter is our own (no dependency) and built to be safe:

- it only moves whitespace and, optionally, changes the case of keywords. Strings, quoted identifiers (`"x"`, `` `x` ``, `[x]`),
  comments (a trailing `-- note` stays at the end of its line), `$$ ... $$` bodies, `GO` lines, `;`, variables (`@x`, `:x`,
  `$1`), operators and numbers are never rewritten. Function names and identifiers keep their case (SQLite names an
  unaliased column after its text);
- every statement is re-read after formatting and compared token by token with the original. A difference, or a character the
  lexer cannot classify, leaves that statement as it was; statements it does not lay out (`DECLARE`, `ALTER`, procedures,
  anything unknown) only get their runs of spaces collapsed and keywords cased, line breaks and indentation stay;
- formatting twice gives the same text.

Layout: one clause per line (`SELECT`, `FROM`, `WHERE`, `GROUP BY`, `HAVING`, `ORDER BY`, `LIMIT`, `UNION`...), the select
list one item per line when there are several, `JOIN ... ON` with the condition on an indented line, `AND` / `OR` at the start of
a line, subqueries and CTEs as indented blocks, `CASE WHEN ... THEN ... END` on separate lines, `INSERT ... VALUES`, `UPDATE ... SET`,
`DELETE`, `MERGE` and `CREATE TABLE` (one column per line) laid out the same way, short lists (`IN (1, 2, 3)`, function calls)
kept on one line and long ones wrapped at 100 columns. The rules follow the tab's engine (`TOP` on SQL Server, `RETURNING`
and `::` on PostgreSQL, `GO` lines on SQL Server).

**Tools > Settings > SQL formatting** sets the keyword case (upper, lower, as typed), the indent (2, 4, 8 spaces or a tab) and
the comma position (end or start of the line) and the maximum line width, with a live preview. They are saved in `config.json` (`Format`).

## Search in scripts and data

`Ctrl+Alt+F` (or View > Search in scripts and data…) opens one search overlay with two scopes. Enter searches, the arrow keys
select a result, Enter opens it, Esc closes (the last results are shown again the next time).

- **Scripts**: full-text search in the open script tabs (their current, possibly unsaved text, marked *unsaved*) and in every
  `.sql` file of the script library. Options: match case (`Aa`), whole word (`ab`), regular expression (`.*`; an invalid pattern
  is explained under the box, and a pattern that backtracks for more than a second on a line gives up on that line). Files over
  5 MB, binary and unreadable files are skipped and counted in the status line. Results stream in, grouped by script, at most
  2,000 matches (then a "more results are not shown" notice). A result opens the script at that line with the match selected.
- **Data**: finds a value in the data of a connection (connected on demand): match mode *Contains* / *Is exactly* / *Starts with*,
  an optional schema and an optional table-name filter. Each table is read once with a bounded, read-only, parameterised query
  (text columns, and number, GUID and date columns the text can match, compared as text; binary columns are never read; views
  are skipped), up to 4 tables at a time, 20 rows per table, a table that takes more than 2 minutes is abandoned and listed.
  The status line shows the progress ("table 12 of 140") and Stop ends the search keeping what was found. A result shows the row
  (key and leading columns, the matching cell in bold); it opens the table filtered on that column and value. Searching a large
  database can take a while: the overlay says so.
