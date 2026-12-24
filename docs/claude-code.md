# Claude Code

dbExplorer can work with [Claude Code](https://code.claude.com): Claude Code explores the databases you choose, reads
definitions, runs read-only queries, asks for estimated plans, and opens SQL it proposes in a dbExplorer script tab or as
buttons in an [action tab](#action-tabs). Claude Code itself can never write: SQL it proposes that writes runs only when you
run it, from an action button (which asks you to confirm) or from a script tab.

![Settings, Claude Code](ui/after/settings-claude-light.png)

## What leaves your machine

**Everything Claude Code reads through dbExplorer is sent to Anthropic**, as part of the conversation.

| Access | Sent to Anthropic when Claude asks |
| --- | --- |
| Schema only | connection name, engine, environment, database name; schema, table, view, routine and column names, types, keys and indexes; the source of views, procedures and functions (which can hold comments, literals or even credentials someone wrote there); estimated plans on SQL Server and SQLite; the SQL of the active script tab |
| Schema and data | the above, the rows returned by the queries it runs, estimated plans on PostgreSQL and MySQL, and the error of the active script tab's last run |

Estimated row counts in a plan come from the server's statistics, so they say something about the data even without data
access. Follow your organisation's rules about sharing names, source code and data with a third party.

## Turn it on

1. Tools > **Settings...** (`Ctrl+,`), page **Claude Code**.
2. Tick **Turn on the Claude Code integration** (off by default).
3. For each connection to share, choose **Schema only** or **Schema and data**. Every connection starts at **Not allowed**.
4. Tools > **Open in Claude Code** (also in the command palette, `Ctrl+Shift+K`).

Changes apply to the next request of a running session. Turning the integration off, or setting a connection to
**Not allowed**, cuts access at once.

A connection loses its choice when you point it at another server, database or login, or when you mark it as production:
choose again if that is still what you want. Imported and duplicated connections start at **Not allowed**.

**Production connections** ([Environments](environments.md)) are never available. There is no override.

### Open in Claude Code

Opens a PowerShell window running `claude` in your scripts repository: the Git repository that holds the
[dbupdate folder](database-upgrade.md) (that folder itself without Git), or the [script library](scripts.md#script-library)
when no dbupdate folder is set. The dbExplorer server is added for that session only, with
`--mcp-config <data folder>\claude\mcp.json`. Your own Claude Code configuration is not read or changed; your other MCP
servers stay available. The file holds the path of `DbExplorer.exe` and of the data folder, no secret.

If the `claude` command is not found (on `PATH` or in `%USERPROFILE%\.local\bin`), dbExplorer says so.

### In your own sessions

To have the tools in every Claude Code session, run the command shown on the settings page once:

```powershell
claude mcp add --scope user dbexplorer -- "<install folder>\DbExplorer.exe" --mcp --data-dir "<data folder>"
```

Remove it with `claude mcp remove dbexplorer`. dbExplorer never edits Claude Code's settings itself.

## Tools

| Tool | What it does | Needs |
| --- | --- | --- |
| `list_connections` | The allowed connections and their access level | integration on |
| `list_objects` | Tables, views, procedures and functions, with filters and paging | schema |
| `describe_object` | Columns, primary and foreign keys, indexes, referencing tables | schema |
| `get_definition` | Source of a view, procedure or function | schema |
| `explain` | Estimated execution plan of one `SELECT`; nothing runs | schema (SQL Server, SQLite), data (PostgreSQL, MySQL / MariaDB: they may evaluate parts of a statement while planning) |
| `query` | Runs one `SELECT` / `WITH` / `VALUES` and returns rows | data |
| `open_script_tab` | Opens proposed SQL in a new tab of the app, which is started when it is closed. Never executed | schema |
| `open_action_tab` | Opens a tab with one button per proposed action, up to 20; the app is started when it is closed. Nothing runs until you click | schema |
| `update_action_tab` | Changes an action tab that is already open: adds, fixes, reorders or removes buttons. Nothing runs, and you can undo it | schema on every connection of the tab, app running |
| `get_active_tab` | The tab in front: the SQL of a script tab and its last error, or the buttons of an action tab (never their results) | schema (error: data), app running |

The server is a process of its own, started by Claude Code: the first six tools work whether or not the app is open.
Only `open_script_tab`, `open_action_tab`, `update_action_tab` and `get_active_tab` talk to the app. When the app is closed, the two `open_` tools
start it (same data folder), wait up to 40 seconds for it to come up, then open the tab. Several calls in a row, or several Claude Code
sessions, start one app. `get_active_tab` and `update_action_tab` never start it: a freshly started app has no tab in front to read or change. The app is
only started for a connection that is allowed, with the integration on: a refused call opens no window.

Limits of `query`: 100 rows by default, 1,000 at most; values cut at 2,000 characters; about 40,000 characters per result;
30 seconds by default, 120 at most; SQLite values over 4 MB are refused by the engine.

### Action tabs

Asking for test scripts is enough: with something like "make me scripts to test <user story>", Claude Code can open a tab
with insert, check and clean-up buttons. The same goes for any request in several steps ("insert test data in these two
databases, check it, then delete it").

![An action tab](ui/after/action-tab-light.png)

The tab reads like a short runbook, in one column. At the top: its icon, title, introduction, the connections it uses
(colour, engine, name, environment, lock) and how far it was run ("2 of 5 run · 1 failed", with one bar segment per
step). Under it the steps, from top to bottom, on a timeline, grouped under a heading when Claude names phases. The marker
of a step shows its icon, then a spinner, a green check, a red cross or an amber warning once it ran or was verified (the
tooltip says it in words). Beside it the title, a **Writes** or **Destructive** mark when it changes data, **Run** (**Stop**
while it runs), the description and, when there is one, a note: what to do by hand before the step. Each step can use
another connection, among those Claude Code is allowed to use (never production, never DynamoDB); it is named on the step
when the tab has several. Query parameters are not supported: the SQL holds literal values.

Claude chooses the title, introduction, tab icon, sections, step icons and notes (see the tool `open_action_tab`); a step
without an icon takes one from what its SQL does. A status, a verdict, filters and results appear only once there is
something to show.

The small buttons of a step appear when the pointer or the keyboard is in it:

- **SQL** is folded: `< >` shows it, **Show all SQL** shows them all. **Open in script** opens it in a script tab, to edit it.
- **Enlarge** a step to read a large result (`Esc` goes back). A result can be folded or cleared under its status line.
- **Minimise** a step with the chevron, a double click on its title row or `Alt+M`: only the title row stays, with **Run** /
  **Stop** and how the last run went (verdict, status or **Failed**, with the error in its tooltip). It keeps its result
  and its height, and running it does not open it. **Minimise all** / **Restore all** on the toolbar (`Shift+Alt+M`) does
  every step.

![Minimised steps](ui/after/action-tab-minimised-light.png)

- **Move** a step by dragging its title row, or with `Alt+Up` / `Down` when it has the focus.
- **Change the height** of a step by dragging the bottom edge of its card (or `Shift+Alt+Up` / `Down`): the SQL and the
  result take the room and scroll inside. `Esc` cancels a resize in progress; a double click on the edge makes it
  automatic again.

- Nothing runs when the tab opens, or when a saved one is opened.
- **Run** on a step recognised as only reading runs at once; a function of your own that writes is not recognised. A step
  that may write asks first, with the connection, the environment and the whole SQL; `DROP`, `TRUNCATE`, `ALTER` and
  `DELETE` are counted, and an `UPDATE` or `DELETE` without `WHERE` is named. On production the confirmation lists the
  destructive statements first. A run that was not asked about is read-only, and so is a read-only connection: both refuse
  writes.
- Each run has its own connection, statements autocommit and the first error stops the step. A transaction the SQL leaves
  open is rolled back.
- The result shows in the step (at most 20 statements, errors and result sets first) and is not sent to Claude.
- The tab, with its order, step heights, unfolded SQL and minimised steps, can be [saved to a file](scripts.md#action-files) with **Save** or
  **Save as…**. Saved or not, it is still there after closing and reopening dbExplorer.

### Checks: green or red

A verification step can carry rules that dbExplorer evaluates on its result, on your machine; Claude Code adds them and
still receives no result. A rule compares a column with another column or a constant (`equals`, `not_equals`, `greater`,
`greater_or_equal`, `less`, `less_or_equal`, `is_null`, `not_null`); `expect_rows` says how many rows the result must
have. No expression, no code, at most 10 rules per action.

![Checks](ui/after/action-tab-checks-light.png)

- The rules apply to the **last** result set of the run. Compared cells are green with `✓` or red with `✗`; the tooltip
  gives the rule and the values. The step shows the verdict, and **All / Failures / OK** filters the rows (sort, copy and
  export act on what is shown).
- Numbers compare by value whatever their type (exactly; a floating point side compares as doubles). Two texts are equal
  only when identical, and are ordered as numbers when both are numbers. A text compared with a number, date or boolean is
  read as one. `NULL` equals `NULL` and nothing else, and has no order. What cannot be compared fails and says why.
- A rule on a column the result does not have, or has twice, is red. No rows is not green unless a row count expects it.
  A result cut at the row limit is never "all OK": the verdict says it is partial.
- A failed or cancelled run has no verdict. Rules are saved with the tab.

### Changing an open action tab

"Add a button that counts the orders", "change the delete script": Claude Code reads the tab in front (`get_active_tab`)
and changes it (`update_action_tab`) instead of opening another one. It can do so only when **every** connection of the
tab is allowed: with one button on a production, unshared or deleted connection, the tab is neither read nor changed.

![A tab changed by Claude](ui/after/action-tab-claude-light.png)

- Buttons whose content did not change keep their results, runs and unfolded SQL. The others are marked **New** or
  **Changed by Claude** until you run them or click the mark. A banner names the removed ones.
- **Undo Claude's changes** brings back the tab as it was before the last change (one step), with its results. **Keep**
  accepts the changes and clears the marks.
- A running button (or one waiting for your confirmation) is never changed or removed: the change is refused.
- A saved tab becomes unsaved; its file changes only when you save.

## Ask Claude from dbExplorer

With the integration on and a connection allowed, dbExplorer can also ask Claude itself, through `claude -p`. The answer
streams into a side panel. It uses your Claude Code sign-in and counts against your plan or API credit.

![Optimise a query](ui/after/claude-diff-light.png)

| Question | Where | What comes back |
| --- | --- | --- |
| Explain error | **Explain with Claude** on a failed statement, the **Claude** button of a script tab | Why it failed; a corrected text when a change fixes it |
| Optimise query | **Claude** button: the selection or the statement at the caret, with the plan and `STATISTICS IO` / `TIME` of the last run when it has them | A rewrite and index suggestions |
| Generate SQL | **Claude** button: describe what you want | SQL to insert at the caret or in place of the selection |
| Analyse plan | **Ask Claude** on an execution plan | The costly operators explained, index DDL as text |
| Review upgrade scripts | **Review with Claude** in the [Upgrade](database-upgrade.md) dialog, for the ticked scripts | Locks, long operations, statements that cannot run twice, data loss risks |

The same questions are in the command palette (`Ctrl+Shift+K`, "Claude:").

Proposed SQL is shown as a difference. **Apply** puts it in the editor as one undo step; **Reject** drops it. It is not
applied when the script or the database of the tab changed since the question. Nothing Claude writes is ever run, index
DDL included.

### What is sent

The first question of a connection shows the exact text, before anything is sent. It is shown again after you change the
access of that connection. Afterwards, **Show what was sent** unfolds it. Rows of tables are never part of a question.

| | Schema only | Schema and data |
| --- | --- | --- |
| SQL and upgrade scripts | string and number literals and comments replaced by placeholders (type sizes stay) | as written |
| Error message | only lines of a known shape, values replaced by `?`; the rest withheld | as shown |
| Execution plan | operators, objects, rows, costs, warning titles, missing index suggestions | also predicates and the other operator properties |
| Statistics | `STATISTICS IO` / `TIME` counters (other server messages never) | the same |
| Schema | names, columns, types, keys and indexes of the tables involved, when loaded | the same |
| Your description (Generate SQL) | as typed | as typed |

Placeholders are turned back into your values on your machine, in the proposed SQL. A proposal that holds a placeholder
that cannot be turned back cannot be applied. Stored secrets are masked. For several databases (an upgrade of a group), the
lowest access applies, and one database that is not allowed (production included) refuses the whole question.

### How Claude Code is run

`claude -p` with the question on standard input (never on the command line), in an empty folder of dbExplorer's data folder:

```text
--output-format stream-json --verbose --include-partial-messages
--safe-mode --tools "" --disallowedTools "*" --strict-mcp-config --disable-slash-commands
--no-session-persistence --no-chrome --permission-mode dontAsk --permission-prompts none --system-prompt <fixed text>
```

So it has no tool that could touch your machine, no MCP server, none of your hooks, plugins, skills or `CLAUDE.md`, and
saves no session. A run that announces a tool or an MCP server anyway (a managed policy) is stopped. **Stop**, closing the
panel, the tab or the window kills the whole process tree; a question is stopped after 5 minutes. A recent Claude Code is
needed (`claude update` when dbExplorer says it is too old). Questions are listed in the activity log (`ask:...`), without
their text.

## Safety

- **Off by default, connection by connection, schema only unless you say otherwise.** The server reads the settings again
  for every call; the app checks them again for the tab requests.
- **No SQL that may write runs by itself.** Only the `query` and `explain` tools run Claude's SQL without you, under the
  checks below. SQL it proposes runs when you run it: from a script tab, or with the **Run** button of an
  [action card](#action-tabs). Both use your own rights, not the checks below, and can write. Read the SQL first.
- **One `SELECT`, checked before it is sent.** Several statements, anything that may write, row locks, executable
  comments, control characters and functions that read server files, run SQL held in a string, take locks, signal other
  sessions or only wait are refused. A column that shares a refused word works when quoted.
- **Read-only at the engine too.** SQLite files are opened read-only with `query_only`; PostgreSQL and MySQL / MariaDB run
  in a read-only transaction (MySQL: read-only session); SQL Server has no read-only mode: the statement runs in a
  transaction that is always rolled back.
- **Object names are looked up, never pasted into SQL.**
- **Other databases of the server.** On SQL Server and MySQL / MariaDB, a query naming the database of a connection that
  may not give data (production included) is refused, as are four-part (linked server) names.
- **Secrets.** Passwords, client secrets, SSH passwords and passphrases and TLS key passphrases are never part of a tool;
  as a last check they are masked (`***`) in every reply and log line.
- **No silent prompts.** A connection that signs in interactively (Microsoft Entra with MFA) cannot be opened by Claude
  Code. An SSH server whose host key you have not accepted in the app is refused: connect to it once in dbExplorer.
- **Questions from the app** have their own rules: see [Ask Claude](#ask-claude-from-dbexplorer).
- **A proposed script is only shown.** The tab of `open_script_tab` starts with a comment saying so, is never run by
  dbExplorer, and comes to the front
  with the window (the taskbar button flashes when Windows keeps the focus where it is). In both kinds of tab, line breaks and invisible or text-reordering characters are normalised so
  that what you read is what would run. Running it is your own action, with your own rights: read it first.
- **Activity log.** Every call, with its connection, SQL or object name and outcome (never the returned data), is listed on
  the settings page (`claude-activity.jsonl` in the data folder, about 1 MB kept twice). A call that cannot be logged
  returns nothing.
- **The one window Claude Code can cause.** Starting the app is the only thing the server does besides answering: the
  same `DbExplorer.exe` you would start yourself, with your own account's rights and no extra argument. It is never started
  for a refused connection, and opening the tab runs nothing.
- **Local only.** The server talks to Claude Code over standard input and output. It reaches the running app through a
  named pipe that only your Windows account may open and that refuses network logons. Nothing listens on the network.

## What this does not protect against

- **The database login is the real boundary.** The checks read the text of a statement. A user-defined function, a view,
  a synonym, a foreign table or a trigger can reach more than the text shows (another database, a remote server, a side
  effect a rollback does not undo). Give Claude Code a connection whose login has only the rights you want to share.
- **Claude Code itself.** Its terminal can run commands as you do, subject to its own permission prompts, including
  reading files of your account. The settings above limit the dbExplorer tools, not the rest of the session.
- **Text from the database.** Names, comments, definitions and rows can hold instructions aimed at an AI. The server tells
  Claude to treat them as data; review what it proposes.
- **Two dbExplorer windows** each keep their own copy of the settings: one saving can restore a choice changed in the other.
  Only the first window answers the tab requests.

## How it is built

`DbExplorer.exe --mcp` is the server ([MCP](https://modelcontextprotocol.io), official C# SDK
`ModelContextProtocol.Core`). It is the same executable as the app, so releases and updates carry it, and nothing of it is
loaded when the app starts. An update goes through while a server is running; restart that Claude Code session
afterwards. Logic is in `src/DbExplorer.Core/Claude/`.
