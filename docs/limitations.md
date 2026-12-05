# Known limitations

What dbExplorer does not do, and the edges of what it does. Linked groups and the database upgrade have their own limits in
[their pages](groups.md).

- Large object columns (text, binary) are fully materialised for each 200-row page.
- Linked groups: same-engine only, read-only fan-out, no automatic statement timeout, whole-script runs compare only the last
  row-returning statement (details in [Linked database groups](groups.md)).
- A lexical guard that does not know functions with side effects: the read-only guard (ordinary read-only connections, the raw
  WHERE box and group runs) looks at tokens, not at what a function does. It refuses a fixed deny-list, matched by exact name
  when followed by `(` (schema-qualified, double-quoted and comment-separated forms included): PostgreSQL server control
  (`pg_terminate_backend`, `pg_cancel_backend`, `pg_reload_conf`, `pg_switch_wal`, ...), statistics resets (`pg_stat_reset*`),
  session-level advisory locks (`pg_advisory_lock*`, `pg_try_advisory_lock*`), `dblink*`, server-side files (`lo_export`,
  `pg_file_*`), replication slot functions, and on SQL Server `OPENQUERY` / `OPENROWSET` / `OPENDATASOURCE` and `NEXT VALUE FOR`.
  Any other function with side effects (a user-defined function that writes, `nextval` / `setval`, ...) is not detected; on
  PostgreSQL and SQLite the database's own read-only context still refuses most of them, on SQL Server nothing but the
  rolled-back transaction does. Obfuscated forms (dynamic SQL built inside a function, aliases, a function reached through a
  view) are an accepted gap.
- No background schema refresh: the schema and the metadata cache behind `Ctrl+Shift+P` are reloaded when a connection is
  (re)opened or on the tree's Refresh action, never while a connection just stays open.
- Names from the cache: a script tab whose connection is not open completes, hovers and goes to definition on the table, view
  and column names cached at the last connect (no types, keys or comments, no routines, no join suggestions). The cache can lag
  behind changes made elsewhere: Ctrl+click / F12 connects first and says when the table or column is gone. A connection edited
  to another server or database, or never opened since the cache got its fingerprint, offers no cached names until it connects.
- SQL Server read-only mode is a statement guard plus a rolled-back transaction, not a database-enforced read-only session.
  PostgreSQL uses a `READ ONLY` transaction, MySQL and MariaDB a read-only session and transaction. SQLite read-only is enforced by the database: the file is opened read-only
  (SQLite is not pooled, so toggling the flag applies to the next connection opened, and a script tab reconnects at its
  next run) and scripts also set `PRAGMA query_only`.
- One connection per script tab: a transaction left open (`BEGIN TRAN` without `COMMIT`/`ROLLBACK`) keeps its locks until
  you finish it or close the tab, which rolls it back (an explicit rollback is sent on SQL Server, PostgreSQL, MySQL and MariaDB). Table
  tabs, the tree and edits use other connections: they do not see an uncommitted change, and on SQL Server (default READ
  COMMITTED) a table tab reading rows that the open transaction has locked may wait until you `COMMIT` or `ROLLBACK`. There
  is no "transaction open" indicator (it cannot be detected reliably across the three engines). After a cancelled statement
  the next run waits for it to stop first.
- `Ctrl+Enter` ends a statement at `;`, a `GO` line or a blank line: a statement with a blank line inside it (a long
  `CREATE PROCEDURE`) is cut there; select it and press `Ctrl+Enter`, or use `F5`. One exception: an `UPDATE` / `DELETE`
  with no `WHERE` of its own followed, after a blank line, by a segment starting with `WHERE` runs as one statement.
- Toggling **Read-only** on a connection only takes effect on a script tab's connection at its next run, so a user
  transaction left open there keeps its locks until then (or until the tab closes).
- A result cut at the row limit cancels its command; on PostgreSQL that can abort an open transaction. The run then
  reports "connection was reset ... any open transaction was aborted and rolled back" at once (a probe runs at the end of a
  cancelled or truncated run) instead of a later `COMMIT` silently doing nothing.
- Date/time parameters are bound with the exact column type (SQL Server `datetime2(n)`, PostgreSQL `timestamptz` as UTC);
  this is covered by unit tests on the parameter objects only, not yet confirmed against real servers (see the [integration
  tests](development.md#integration-tests-against-real-databases)).
- The PostgreSQL and SQL Server code paths are only validated by unit tests with fakes unless the [integration tests](development.md#integration-tests-against-real-databases)
  are run against real servers.
- No Oracle, no DDL editing or export wizards.
- MySQL / MariaDB: one database per connection (other databases are reachable in scripts, not in the tree or completion).
  No execution statistics (SQL Server only) and no database upgrade (its scripts are T-SQL; the dialog says so). The
  read-only guard also refuses `get_lock`, `release_lock`, `nextval` / `setval`, `sys_exec`, Spider and server component
  functions; the server's read-only session refuses writes of other stored functions, but not what a user-defined function
  does outside the database. The guard is strict: a string holding `\\'` followed by a word such as `delete`, or any
  executable comment, is refused on a read-only connection and confirmed on production.
- MySQL / MariaDB: an estimated plan on a writable connection releases `LOCK TABLES` locks; non-transactional tables
  written by a function the optimizer evaluates are not rolled back. Edits of non-transactional tables (MyISAM) cannot be
  rolled back when a save fails. `DECIMAL` values beyond .NET's `decimal` range cannot be shown (cast them to text).
  Triggers and events are not listed. The formatter leaves scripts with `DELIMITER` lines or executable comments as they
  are. An encrypted PEM client key is not supported (use `.pfx`).
- MySQL / MariaDB were checked against MySQL 8.4 and MariaDB 11.4 containers (integration tests, TLS modes with a direct
  connection). Client certificates, Windows (GSSAPI) sign-in and SSH tunnels have not been tried against real servers.
- Sign-in: Windows and Microsoft Entra modes and SSH tunnels have not been tried against real servers. Not offered: Entra
  device code and workload identity, a custom Entra application ID, client certificates (SQL Server), access tokens.
- PostgreSQL TLS: tested against a stand-in server only. The default mode (Prefer) does not verify the server certificate.
  No direct TLS negotiation (PostgreSQL 17), no revocation check, and the TLS stage is named by **Test connection** only
  (opening a connection shows the driver's message).
- SSH tunnels: one jump server (no `ProxyJump` chain), password or private key only (no SSH agent, no `~/.ssh/config`, no
  interactive one-time codes), `known_hosts` of OpenSSH is not read. The forwarded port listens on `127.0.0.1`, so other
  programs of this machine can reach it while the connection is open (the database sign-in still applies). A drop is noticed
  when the connection is next used or by the 30 s keep-alive; running statements fail and are not replayed.
- Through a tunnel: PostgreSQL Windows authentication does not work; a SQL Server named instance needs an explicit port;
  Azure SQL (server redirection, and a gateway that routes by server name) may refuse a tunneled connection.
- ER diagrams are read only (no schema editing). They show tables and declared foreign keys: no views, no virtual keys, no
  relation guessed from column names; a key to a table outside the shown schemas is not drawn. Diagram tabs and the places
  of dragged tables are not saved, and changing columns, schemas or depth lays the diagram out again. Lines are not routed
  around cards, so a long one can pass behind a table. A very large diagram is exported at a reduced resolution (at most
  48 megapixels, 16,000 pixels a side). PostgreSQL and SQL Server diagrams have not been tried against real servers.
- Views, procedures and functions: triggers are not listed. PostgreSQL aggregates and the functions installed by extensions
  are left out. A PostgreSQL view definition is rebuilt from the catalog (`pg_get_viewdef` plus a `CREATE` line): original
  comments and layout, view options and the indexes of a materialized view are not in it. A definition opened in a script tab
  is plain text: running it is subject to the usual statement splitting (a SQL Server body is cut at `;`, see above).
- Export: "All rows" of a script result runs the statement again, so the data can differ from what the grid shows, and
  temporary tables or an open transaction of the tab are not seen. A cell or column selection covers loaded rows only.
  Excel files were not checked in Excel itself (the tests read the package back). See [Copy and export](export.md).
- Quick open: columns are matched without typo tolerance. Across connections, procedures and functions are found for the
  connections opened since this feature exists (the cache is written after connecting). Objects of other connections come
  from that cache, so they can be older than the database. A word found only in a folder or group name is not highlighted
  (the row does not show it).

## DynamoDB

- Export is JSON, CSV, TSV or Markdown; SQL `INSERT` and Excel are not offered for documents. A PartiQL result exports its
  loaded items only. "All rows" of a document tab reads the table again, so items changed meanwhile can be missing or duplicated.
- Streams: the Structure panel shows the stream's view type, label and ARN, never its records.
- The attribute sample is 50 items of one Scan page: it is not a schema, and an attribute that none of them has is missing
  from it. It is not merged into the grid's columns.
- Assuming a role: a role that needs an MFA code (`mfa_serial`) is refused, and so is a web identity role
  (`web_identity_token_file`). There is no prompt for a token code.

## DynamoDB editing

- A key attribute cannot be changed: create a new item, then delete the old one.
- Items read through an index cannot be edited; open the table.
- One item at a time: no batch edit, no multi-row delete. PartiQL `UPDATE` and `DELETE` take one full key.
- An edit changes top-level attributes (a nested change replaces the whole top-level attribute) and is checked against the
  values read for the changed attributes only; there is no "overwrite anyway".
- PartiQL parameters (`?`) and `RETURNING` are not supported.
