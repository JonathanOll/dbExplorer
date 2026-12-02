# Amazon DynamoDB support (design)

## Intent and why
dbExplorer explores relational databases (PostgreSQL, SQL Server, SQLite, MySQL / MariaDB). The user also works with Amazon
DynamoDB and wants to look at its tables and items, and run PartiQL, in the same window, with the same calm UI. DynamoDB is
not relational: no schemas, no columns declared up front, no joins, no counts, no transactions across statements, pages
that are cut by a 1 MB limit and a cursor, and a bill that depends on how much a query reads. Adding it as a fifth
"driver" would make every relational path lie. This spec says how to add it as a **second family of engines** next to the
relational one, read-only first, without making start-up slower and without ever sending the user a surprise AWS bill.

A spike ran before this spec (`docs/superpowers/specs/2026-12-02-dynamodb-spike-report.md`, measured on DynamoDB Local
3.3.2 and the real SDK). Its numbers are cited below as "spike".

## Goals
- A new connection kind "Amazon DynamoDB": region, credentials source, optional endpoint (DynamoDB Local, LocalStack).
- Browse: connection -> Tables -> a table with its keys and indexes; a Structure panel with the table's settings.
- View items in the existing grid: Scan or Query, forward-only paging, typed JSON viewer for nested values.
- A PartiQL script tab (read-only guard, scan warning, "Load more").
- Safe by default: connections are read-only when created, a full Scan of a big table is confirmed first, nothing reads a
  table on its own (no auto-refresh, no re-run of a restored tab).
- Editing (put, update, delete one item) as a later, separate step, with the same production confirmation as today.
- No measurable start-up regression (the budget is the one `scripts/measure-startup.ps1` already enforces).
- Old config files load unchanged; a config with a DynamoDB connection written by this version is not read by an older one
  (accepted, see Persistence).

## Non-goals (v1)
- Editing in the first release (phase 4, after the read-only phases are in use).
- MCP / Claude Code access to DynamoDB: the MCP server stays relational. DynamoDB connections are marked unsupported there.
- DynamoDB Streams, PartiQL transactions and batches, global tables, backups and point-in-time recovery, capacity and billing
  management, import / export to S3, table creation and deletion, index creation.
- Every relational feature that has no DynamoDB meaning (below, "Disabled features").
- Automatic schema inference by scanning (an explicit, optional sample only).

## Anti-goals
- A feature that silently misbehaves on the new kind because a `switch (DbKind)` fell into its `_ =>` arm (inventory below).
- Reading a table without the user asking: a Scan costs money and time on a big table.
- Reaching for the AWS default credential chain: the spike measured ~865 ms on EC2 metadata (IMDS) probes before an error,
  and that failure repeats at ~1.5 s per call. Credentials and region are always explicit per connection.
- Showing a number as exact when it is not (item count refreshed by AWS about every 6 hours; a Scan total is unknown).
- Pretending the read-only guard is a security boundary: it is lexical. The real barrier is an IAM read-only role.
- Slower start-up: no AWS SDK type reachable from anything the first frame executes.

## Constraints
- Repo rules (`CLAUDE.md`): Core has no UI and no Avalonia; logic in view models or Core; database work off the UI thread and
  cancellable; write statements pass `ReadOnlyGuard` on read-only connections (below: a PartiQL variant of it); a new persisted
  setting goes in the config types **and** the explicit field copy in `ConfigStore.Load` (`Config/ConfigStore.cs:25-47`);
  engine differences live behind an interface in Core, not in view models; every behaviour change has a test; bug fixes start
  with a failing test; commit and push to `main` once `dotnet test` is green.
- Start-up (`docs/development.md:125`, `:136-138`): provider assemblies load on the first connection of that kind, and
  `scripts/measure-startup.ps1` fails when a heavy assembly loads before the first frame. Its regex is
  `scripts/measure-startup.ps1:134` (`$heavy`): add `|AWSSDK\.`.
- Config JSON is source-generated (`Config/StartupJsonContexts.cs:10-12`); a property with a default value in those types
  must be `set`, not `init`, or the generator drops the default of a missing property (`docs/development.md:152-153`,
  `StartupJsonTests`). New types are public/internal and AOT friendly.
- UI rules (`docs/ui/README.md`): `Dbx*` tokens only, monochrome icons from `Icons.axaml`, one primary button per toolbar or
  dialog, disabled means dimmed plus a tooltip that says why, icon-only buttons have a tooltip with shortcut and an
  `AutomationProperties.Name`, rebindable shortcuts come from the key bindings (`views:ShortcutText` ...), nothing heavy before
  first paint. A new icon for the engine and for the item viewer goes in `Styles/Icons.axaml`.
- Shortcuts: this work adds none. If a DynamoDB-only command needs one later, it joins the three places that must agree
  (`MainShortcuts` / `ScriptTabKeys`, `ShortcutCatalog`, `docs/shortcuts.md`).
- Files are LF. Windows + Git Bash.

## Approaches considered

### 1. Provider
1. **AWS SDK directly (chosen)**: `AWSSDK.DynamoDBv2` v4 (Apache-2.0), low-level client: `ExecuteStatement`, `Scan`,
   `Query`, `DescribeTable`, `ListTables` (later `PutItem`, `UpdateItem`, `DeleteItem`). We own the mapping to the grid and
   every cost-relevant parameter (`Limit`, `ReturnConsumedCapacity`, `ExclusiveStartKey`).
2. An ADO.NET wrapper (a `DbConnection` / `DbCommand` over PartiQL): rejected. It would route DynamoDB through every relational
   path (`LoadSchemaAsync`, `TableQueryBuilder`, `EditPlanner`, `COUNT(*)`, OFFSET paging, transactions, the read-only context
   of `TableDataLoader`), and each of those would fail at run time, not at compile time. No open-source ADO.NET provider for
   DynamoDB was found; CData's is commercial: rejected.

### 2. Where it sits in Core
1. **A parallel abstraction (chosen)**: `Core/Documents/` with `IDocumentDriver` (stateless, one per engine family member, like
   `IDbDriver`) and `IDocumentSession`-style operations: list tables, describe a table, read a page of items by Scan / Query
   with a cursor, execute a PartiQL statement with a `NextToken`, later put / delete. A `DocumentSession` sits next to `Session`;
   `DbKind.DynamoDb` exists for naming, icon and persistence only, and the UI branches on **capability flags**, not on the kind.
2. Forcing DynamoDB into `IDbDriver`: rejected. `IDbDriver` is a relational contract: `DbConnection`-typed methods
   (`Drivers/IDbDriver.cs:67-69` `LoadSchemaAsync(DbConnection, ...)`, `CreateTunneledConnection`), `NetworkTarget`, SQL dialect
   members. Its capability flags (`HasSchemas` `:82`, `SupportsStatistics` `:85`, `SupportsActualPlan` `:88`, `HasRoutines` `:97`)
   have defaults for "an engine with schemas and no extras", not for "no SQL at all". We would stub half the interface and
   guard the other half.

### 3. The items grid
1. **A new document tab view model (chosen)**, reusing the grid view: `TableTabViewModel` is built around OFFSET paging
   (`ViewModels/TableTabViewModel.cs:540-541`, `page * PageSize`), an exact on-demand count (`:231-250`, last page implies the
   count at `:582`), server-side sort, raw WHERE, foreign-key navigation, edit planning through `EditPlanner`. Each of those is
   wrong or absent for DynamoDB. A separate view model with a cursor stack is less risky than adding `if (document)` to a large
   class, and a regression there would hit the four relational engines.
2. Extending `TableTabViewModel` with a mode: rejected for the reason above.

## Design

### Architecture
- **Layering unchanged**: App -> Core. `Core/Documents/` has no Avalonia. The AWS SDK is referenced only from Core.
- **Capabilities**: one Core record, `EngineCapabilities`, obtained from the kind (`Model/`), with at least `Family`
  (Relational / Document), `HasSqlScripts`, `HasPlans`, `HasStatistics`, `HasDiagrams`, `HasGroups`, `HasSqlExport`,
  `HasSchemaCompare`, `HasUpgrade`, `HasDataSearch`, `ExactCount`, `OffsetPaging`, `HasNetworkEndpoint`. The relational values
  are what the code does today. View models and views read these flags to hide or disable (with a tooltip that says why);
  they never test `Kind == DbKind.DynamoDb`.
- **Session routing**: `SessionManager` (`Sessions/SessionManager.cs:19`) remains the single owner of open / pending /
  closing sessions, its gate, its attempt and cancellation rules and its "superseded attempt never registers" guarantee
  (`:66-70`, `:312-345`). The document family opens through the same attempt machinery and produces a `DocumentSession`
  (config, document driver, the table-name list; no `IReadOnlyList<TableInfo>` schema, no `ConnectionLink`, no SSH).
  Relational callers keep receiving `Session`; asking `GetOrOpenAsync` (`:66`) for a document connection is a programming
  error and throws (it must not return a half-built `Session`). The exact shape (a second method, or a small common base) is
  the builder's call, under the rule that the lifecycle code is not duplicated.
- **Schema loading**: today `SessionManager` loads the whole schema at connection (`:325`, and on refresh `:152`). For
  DynamoDB the connection loads **only** `ListTables` (with paging over `LastEvaluatedTableName`). `DescribeTable` runs when
  a table node is expanded or a tab opens, and is cached on the session until refresh. The metadata cache that feeds the
  search (`TrySaveCache`) stores table names only.
- **Lazy SDK**: the driver and the session hold no `AWSSDK` type in a field, constructor, static initialiser or method
  signature the first frame can execute. The client is created inside a method on first use (spike: `new AmazonDynamoDBClient`
  with explicit credentials and region is 29 ms with ReadyToRun, `ListTables` ~75 ms, ~105 ms in all, then 2-8 ms per call on
  loopback). `DriverFactory` (`Drivers/DriverFactory.cs:15-22`) keeps static readonly driver fields: the document factory
  must not instantiate anything that loads the SDK. `scripts/measure-startup.ps1` gets `AWSSDK\.` in `$heavy`; a test (below)
  asserts the same on the loaded assemblies.
- **Document driver surface (phase 1-3)**: `ListTablesAsync`, `DescribeTableAsync`, `ReadPageAsync(table, index?, key
  condition?, filter?, cursor, limit)` returning items, a cursor (`LastEvaluatedKey`) and consumed capacity,
  `ExecutePartiQlAsync(statement, nextToken, limit)`, `TestAsync` (`ListTables` with `Limit=1`). Items cross the boundary as a
  Core type (`DocumentValue`: string, number-as-text, binary, bool, null, list, map, string / number / binary set), never as
  `AttributeValue`, so App and its tests do not reference the SDK.
- **Exhaustiveness of the existing kind switches**: adding `DbKind.DynamoDb` must not silently inherit a relational default.
  Every `switch` on `DbKind` is made exhaustive (the new kind throws, or is handled), and the builder runs this inventory
  first as its own commit. Found while writing this spec (checked in the code):

  | Where | Today for an unknown kind | Required |
  | --- | --- | --- |
  | `Model/ConnectionAuth.cs:43` `AuthModes.For` `_ => [AuthMode.Password]` | password | `AuthModes` is not used for DynamoDB (it has `AwsAuthKind`); make the dialog not call it |
  | `Model/DbKindNames.cs:14` `Display` `_ => kind.ToString()` | "DynamoDb" | "Amazon DynamoDB" |
  | `App/ConnectionDialogViewModel.cs:152` `IsNetwork => Kind != Sqlite` | true: asks Host, Port, SSH | false for DynamoDB; use the capability |
  | `App/ConnectionDialogViewModel.cs:210-213` Host required / Database required | "Host is required." | not required / region required |
  | `App/ConnectionDialogViewModel.cs:13-19, :158` `DefaultPorts[Kind]` | `KeyNotFoundException` | no port for the kind |
  | `App/ConnectionDialogViewModel.Auth.cs:48` `AuthOptions` `_ => PostgresAuth` | Postgres modes | none |
  | `Config/ConfigStore.cs:45` `c.Database is null` -> "The config contains null entries." | rejects a null | keep `Database` non-null (region or "") |
  | `Scripting/ReadOnlyGuard.cs:98` `AllKinds` (used by `IsWrite(sql)` `:105`) | not included | decide: PartiQL has its own guard; keep `AllKinds` relational |
  | `Claude/ClaudeSqlPolicy.cs:73-75` `RefuseOtherDatabase` `kind is not (SqlServer or MySql)` -> null | allows | unreachable (MCP excludes the kind) but add a throw |
  | `Claude/ClaudeTools.cs:133-142` `list_connections` (`engine = c.Kind.ToString()`, `database = c.Database`) | would list it | mark unsupported (below) |
  | `Scripting/SqlLexer.cs:46` `_ =>` (SQLite rules), `SqlHighlightVocabulary.cs:148-167`, `SqlFunctionDocs.cs:124`, `SqlCompletion.cs:333`, `Claude/Assist/ClaudePayload.cs:94-99` `_ => "SQLite"` | SQLite behaviour | exhaustive; the PartiQL tab uses its own lexer and vocabulary |
  | `Scripting/ScriptRunner.cs:277` `KindOf` `_ => null`, `ScriptConnection.cs:115-135` transaction probe `default` | null / default | unreachable for documents; assert |
  | `Sessions/ConnectionLink.cs:27` `config.Ssh is null \|\| Kind == Sqlite` | would open a tunnel | documents never go through `ConnectionLink` |

  `DriverFactory.For` (`Drivers/DriverFactory.cs:20`) already throws `NotSupportedException` for an unknown kind: that is the
  model to follow. A test enumerates `Enum.GetValues<DbKind>()` and calls each switch-like entry point so a future kind fails
  loudly.

### Connection model and credentials
- `DbKind.DynamoDb`, persisted by name like the others (`UseStringEnumConverter`, `Config/StartupJsonContexts.cs:10`).
- A new sub-record on `ConnectionConfig` (`Model/ConnectionConfig.cs`), alongside `Ssh` and `Tls`:
  `AwsConfig? Aws { get; init; }` with `Region`, `Endpoint?` (DynamoDB Local, LocalStack), `AwsAuthKind` {`Profile`,
  `AccessKeys`, `Local`}, `Profile?`, `RoleArn?`. It follows the `Ssh` / `Tls` pattern: an `init` property that is null in old
  files. If the record has properties with a non-null default, they are `set` (the `init` + default trap above).
- `AuthMode` is **not** extended: it is persisted by name and switched on in several places (`ConnectionAuth.cs`,
  `ConnectionDialogViewModel.Auth.cs`, `ClaudePolicy.CannotConnectUnattended` `Claude/ClaudePolicy.cs:35`).
- Secrets: the access key id is stored in `User`, the secret access key in `ProtectedPassword` (DPAPI, as the password is
  today); a session token for temporary keys is out of v1. `Database` holds the region (or "" for a custom endpoint) only to
  satisfy `ConfigStore.Load` (`:45`); the real value is `Aws.Region`.
- Credentials are never resolved through the default chain. `Profile`: our own resolution (`CredentialProfileStoreChain`, the
  profile's region as fallback if `Aws.Region` is empty). `AccessKeys`: `BasicAWSCredentials` built from `User` and the
  unprotected secret. `Local`: fixed dummy credentials (`local` / `local`) and a required `Endpoint`. `RoleArn`: assume-role
  through `AWSSDK.SecurityToken` (phase 5, or earlier if the user's profile needs it). The region is always set on the client
  config, so no region probe happens (spike: without it, ~865 ms and then an error).
- Extra packages: `AWSSDK.SSO` + `AWSSDK.SSOOIDC` (profiles that use SSO) and `AWSSDK.SecurityToken` (assume-role). Without
  them the failure is a run-time exception, so a profile that needs one gives a clear message. About 435 KB of IL in all
  (spike). An expired SSO token gives exactly: "Your AWS sign-in has expired. Run `aws sso login --profile <name>` in a
  terminal, then retry." The SDK does not open a browser; it reads the token cache that `aws sso login` leaves.
- Endpoint: a typed `localhost` is normalised to `127.0.0.1` with a note under the field: "`localhost` made every first call
  about 2 seconds slower on Docker Desktop (IPv6); using 127.0.0.1." (spike: 2.04 s through `[::1]`, 0.6 ms through IPv4).
  The endpoint must be `http` or `https`; `http` to a non-loopback host shows a warning.
- Test connection: `ListTables` with `Limit=1`; the failure text names the stage (credentials, region / endpoint, permission
  `dynamodb:ListTables`), as `ConnectionStageException` does for SSH.

### UX

**Connection dialog** (`ConnectionDialogViewModel` and its view): the engine list gains "Amazon DynamoDB". For that kind the
dialog hides Host, Port, Database, the SSH and TLS sections and shows: Region (a drop-down of AWS regions, editable for new
ones), Credentials source (AWS profile / Access keys / Local emulator), a Profile drop-down read from the user's AWS config
files (names only), the key fields for Access keys, and under "Advanced": Endpoint, Role ARN. **Read-only is checked by
default** for this kind (the relational default is unchanged). The environment (Development ... Production) is kept: it is
what drives the production confirmation. One primary button (Save); Test connection is secondary. Texts: region label
"_Region", credentials "_Credentials", endpoint placeholder `http://127.0.0.1:8000`.

**Tree** (`ConnectionTreeViewModel`): connection -> "Tables (N)" -> one node per table. The table name list loads with the
connection; a table node's children are lazy: "Keys" (partition key and sort key with their types, e.g. `pk (S)`,
`sk (N)`) and "Indexes" (each GSI / LSI with its keys and projection). No schemas level (`HasSchemas` is false for the family).
Searching the tree and quick open work on table names.

**Structure panel**: for a table, the information `DescribeTable` returns: keys, indexes, billing mode (on-demand or
provisioned with RCU / WCU), item count shown as "about 1,234,000 (refreshed by AWS about every 6 hours)", table size,
TTL attribute, stream status. No editing.

**Items grid** (new document tab view model, existing grid view):
- Mode is derived from the filter bar: when the user enters an equality on the partition key (of the table, or of a chosen
  index), the tab runs a **Query**: `PK = value`, plus optionally a sort-key condition (`=`, `<`, `<=`, `>`, `>=`, `between`,
  `begins_with`). Otherwise it runs a **Scan**. The active mode is shown in the status bar ("Query on pk" / "Scan").
- Other attribute filters are a `FilterExpression`: their tooltip says "Applied after reading: the read is still billed and a
  page can come back short or empty." The grid says so too when a page is short but a cursor remains.
- Paging is forward-only with a **cursor stack** (each page's `LastEvaluatedKey`; Previous pops; no "go to last page", no page
  number jump). Default page 100 items (`Limit` is items evaluated, not returned: the status shows both when a filter is on).
- Total: shown as "about N (AWS estimate)" from `DescribeTable` item count, labelled so; never counted by scanning. A Query
  shows "N items so far". `OffsetPaging` and `ExactCount` are false, so those controls are hidden, not disabled.
- Columns: the union of the attributes of the loaded page, key attributes first (partition key, then sort key), then the others
  in first-seen order; the sets grow as pages load. A missing attribute is an empty cell, distinct from `NULL` (shown as
  `NULL`).
- Cells: scalar types as text; **Map and List** cells show a summary (`{3 fields}`, `[5]`); sets show `{a, b, c}` truncated;
  binary shows `<binary 12 bytes>`. A cell opens a **typed JSON viewer** in a side panel (type labels per value, copy as
  JSON). Number cells are text (see Data and types).
- **Cost guard**: before a Scan **without a partition-key condition** on a table whose `TableSizeBytes` exceeds a threshold
  (default 100 MB, a setting in Settings > Data), a confirmation: "Scan the whole table `orders`? It is about 4.2 GB, a full
  Scan reads about 540,000 read capacity units (RCU) and is billed on provisioned or on-demand tables. A Query on a key is
  cheaper." Buttons: "Scan" and "Cancel" (the safer one is the default). The RCU estimate is `size / 4 KB` for eventually
  consistent reads, stated as an estimate. A small table scans without asking. The first page only is read; the guard asks once
  per tab per Scan, not per page.
- **A restored tab never reloads a Scan at start-up**: a saved DynamoDB tab restores its table, mode and filters, shows
  "Not loaded. Press F5 to read." and does nothing else. This also keeps "no connection before first paint" true. A saved Query
  with a full key may reload only when the user opts in (a setting, off by default).
- No auto-refresh anywhere for this family.

**Script tab (PartiQL)**:
- The same tab shell and result tabs (`IResultTab`), with a PartiQL mode: statements are split on `;` and blank lines (no `GO`,
  no `DELIMITER`); a dedicated lexer for strings (`'...'`), quoted identifiers (`"Table"."Index"`), comments, and `?`
  parameters; highlighting and completion for PartiQL keywords, table and index names (`"Table"."Index"`), and the key
  attributes of the table named in `FROM`.
- Read-only guard, PartiQL variant: only `SELECT` and `EXISTS` are allowed; `INSERT`, `UPDATE`, `DELETE`, `REPLACE` and anything
  unknown are refused on read-only connections, and the text must be exactly one statement per run unit. Lexical: it is not
  a security boundary. The docs recommend a **read-only IAM role** for a connection that must not write (and the IAM policy
  that denies full table scans, see Open decisions).
- Scan detection: a `SELECT` with no equality or `IN` condition on the partition key shows an inline warning above the
  editor: "This SELECT has no condition on the partition key: it scans the whole table." A confirmation on a big table reuses
  the cost guard.
- Results: `ExecuteStatement` with a page limit; a `NextToken` means more: the result tab has "Load more" (appends). A page
  may be empty or short with a `NextToken` present (spike); the end is an absent `NextToken`.
- No manual transactions (the transaction controls are hidden). Editing statements run only on a non-read-only connection and
  only in phase 4; `UPDATE` and `DELETE` need the full primary key (spike), and the guard reminds the user.
- PartiQL facts the UI and docs must not contradict (spike, Local 3.3.2 plus AWS docs): no aggregates (`COUNT(*)`, `SUM`,
  `GROUP BY`, `DISTINCT`), no `JOIN`, no text `LIMIT` clause (the limit is the request's `Limit` parameter), `ORDER BY` needs a
  `WHERE` and works only on a key attribute with the partition key by equality, a `SELECT` without a partition-key condition
  scans.

**Disabled features** (dimmed with a tooltip, per the UI rules; the tooltip is the exact text):

| Feature | Tooltip |
| --- | --- |
| Plans (estimated / actual) | "DynamoDB provides no execution plan." |
| Statistics | "DynamoDB provides no execution plan." |
| Diagram | "No foreign keys in DynamoDB." |
| Export as SQL INSERT | "Not available for DynamoDB. Export as JSON or CSV." (JSON / CSV: phase 5) |
| Schema compare, groups, upgrade | "Not available for DynamoDB." |
| Data search | "Would require a full Scan of every table." |
| Edit grid cells (phases 1-3) | "Editing DynamoDB items is not available yet." |

**MCP**: DynamoDB is excluded at the MVP. `list_connections` (`Claude/ClaudeTools.cs:130-145`) marks it with an
`unavailable` text through the existing `ClaudePolicy.CannotConnectUnattended` hook
(`Claude/ClaudePolicy.cs:35`): "DynamoDB is not supported by Claude Code access yet." Every other tool refuses it. The
Settings > Claude Code page does not offer it.

### Data and types
- `N` (number) is shown **as the string AWS sent**. Spike: `decimal.TryParse` fails at 38 integer digits and silently rounds
  37 decimals to 28 digits; `BigInteger` passes; `1E+125` fails for `decimal`. Never convert numbers to `decimal` or `double`
  for display; an edit round-trips the text.
- SDK v4: collections (`SS`, `NS`, `BS`, `L`, `M`) are `null` by default and an `{ ... }` initialiser breaks the SDK analyser
  (AWSSDK2000). The conversion tests `IsLSet`, `IsMSet`, `IsBOOLSet` or `!= null`, never `Count`.
- `B` is a stream; shown as a size, copied as base64. `NULL` and `BOOL` are nullable in the SDK; `NULL` is a distinct display
  from a missing attribute. `Document.FromAttributeMap(item).ToJson()` works for the JSON viewer (sets as arrays, `B` as
  base64, big numbers kept as unquoted literals) and costs ~3 ms on first use (spike); the builder may instead write the
  conversion on `DocumentValue` to keep type labels.
- Attribute names are free text: the grid column key is the attribute name, case sensitive, and a name that contains `.` or
  spaces is quoted in generated PartiQL and expression attribute names.
- Item size limit (400 KB) and page limit (1 MB) are the server's; the grid only displays what came back.

### Persistence and compatibility
- `ConnectionConfig` gains `Aws` (an `init` property, null when absent). `ConfigStore.Load` copies it explicitly (the record is
  rebuilt field by field, `Config/ConfigStore.cs:25-47`): a forgotten line silently loses the setting. The null check at `:45`
  keeps `Database` non-null.
- Saved tabs (`SavedTabs`, `SessionJsonContext`): a DynamoDB tab stores connection id, table, index, mode, key condition and
  filters, **not** items, **not** a cursor. Old session files load unchanged; a DynamoDB tab in a file read by an older
  version is dropped by that version (the kind is unknown): accepted, as for the MySQL addition.
- A config written with a DynamoDB connection read by an **older** build: `DbKind` is an enum persisted by name, so the load
  fails on the unknown name and `LoadOrRecover` moves the file aside (`ConfigStore.cs:57-70`). That is the existing behaviour
  for any new kind; the What's new entry says it. No downgrade support.
- New settings (scan-confirmation threshold, reload restored Query tabs) go in `AppSettings` with `Normalized()` tolerating
  null, following the shortcuts spec.
- `StartupJsonContexts.cs`: `AwsConfig` and the new enum are reachable from `AppConfig`; add a `StartupJsonTests` case that an
  old file (no `Aws`) loads and a new one round-trips, including the enum written by name.

## Phasing
Each phase ships green and is useful alone. Sizes: S about a day, M a few days, L a week or more. Reference cost: the MySQL
addition (`git show --stat aefa45c`) was 79 files, +2693 lines, on top of an existing relational abstraction. This work builds
a **new** abstraction, so phases 1-2 are heavier per file than MySQL; it is cheaper in dialect work (no SQL splitting for the
first two phases).

| Phase | Scope | Areas touched | Tests | Size |
| --- | --- | --- | --- | --- |
| 0 Inventory (before 1, own commit) | `DbKind.DynamoDb` added with every `switch` on `DbKind` made exhaustive, the table above | `Model/`, `Scripting/`, `Claude/`, `App/ViewModels/ConnectionDialog*` | the enumerate-all-kinds test | S |
| 1 Foundation | `EngineCapabilities`, `AwsConfig` and persistence, dialog, `Core/Documents/` driver (list tables, describe, test), `DocumentSession` and routing in `SessionManager`, lazy client, start-up check (`measure-startup.ps1` regex), packages | `Core/Documents/`, `Core/Model/`, `Core/Config/`, `Core/Sessions/`, `App/ViewModels/ConnectionDialog*`, dialog view, `scripts/` | config round-trip and old files, dialog VM, capability table, assemblies not loaded at start-up, credentials never use the default chain, localhost normalisation | M |
| 2 Read-only navigation | tree (Tables, Keys, Indexes), Structure panel, document tab view model, Scan / Query, cursor stack, item viewer, cost confirmation, restored-tab rule, disabled-feature tooltips | `App/ViewModels/`, `App/Views/`, `Styles/`, `tools/UiShots` scene | `AttributeValue` -> display, cursor stack, cost logic, mode derivation, restored tab does not load, view model with a fake document driver | L |
| 3 PartiQL tab | lexer, splitter, PartiQL guard, scan detection, completion and highlighting, `NextToken` execution and "Load more", result tab | `Core/Scripting/` (new PartiQL files), `Core/Documents/`, `App/ViewModels/ScriptTab*` | lexer and guard hostile cases (below), splitter, scan detection, paging with a fake driver | M / L |
| 4 Editing | `PutItem` / `UpdateItem` with `ConditionExpression`, `DeleteItem` by full key, typed JSON editor, production confirmation (reuse `ProductionWrites` ideas), read-only enforcement | `Core/Documents/`, `App/ViewModels/`, editor view | condition-failed paths, full key required, production confirmation, read-only refusal | M |
| 5 Extras | JSON / CSV export, MCP read (if the user wants it), attribute sample (explicit, `Scan Limit 50-100`), TTL and Streams details, LocalStack notes, assume-role | each area | per item | S each |

Steps 1-3 first (read-only). Editing waits until they have been used.

## Test strategy
- **Unit (no network)**: `AttributeValue` -> `DocumentValue` -> display text for every type (numbers at 38 digits, `1E+125`,
  37 decimals, binary, sets, empty and null collections as SDK v4 gives them, `NULL` vs missing); the cursor stack (forward,
  back, filter change resets, empty page with a cursor); the cost-confirmation logic (threshold, size unknown, Query vs Scan,
  once per Scan); mode derivation from the filter bar; the PartiQL lexer and guard on hostile input (`SELECT` hidden after a
  comment, a string containing `; DELETE`, `INSERT` after a blank line, lowercase and mixed case, `EXISTS(... )` wrapping a
  write, quoted identifiers named like keywords, an unterminated string); scan detection; the splitter on `;` and blank lines;
  JSON round trip of `AwsConfig` and old config files (no `Aws`, no new kind); the dialog view model (visible fields per
  credentials source, required fields, localhost normalisation, read-only default); a start-up test that the loaded
  assemblies at first frame hold no `AWSSDK`; capability flags per kind; the enumerate-all-kinds test.
- **App tests**: view models are tested without a window against a fake `IDocumentDriver`; the grid and viewer with
  `[AvaloniaFact]` as for other views; UiShots scenes (`tools/UiShots/Program.cs`) for the dialog, the tree, the grid with
  a nested cell, the viewer and the cost confirmation, light and dark, final shots in `docs/ui/after/`.
- **Opt-in integration** against DynamoDB Local, like `DBX_MSSQL` (`docs/development.md:45`): environment variable
  `DBX_DYNAMODB=http://127.0.0.1:8000`, started with `docker run -p 8000:8000 amazon/dynamodb-local`; tests create
  uniquely named throw-away tables and delete them; skipped when the variable is absent. Use `127.0.0.1`, not `localhost`.
  Document it in `docs/development.md`. Local differs from the service (spike): case-insensitive table names, throughput
  ignored, sequential scans, no PITR, no `TransactionConflictException`, and version 3.3.2 honours `ExecuteStatement` `Limit`
  although the docs say it does not; tests do not assume any of these, and anything about real throttling or the 1 MB
  limit stays a manual check.

## Spike results (`docs/superpowers/specs/2026-12-02-dynamodb-spike-report.md`)
- Size: +6.98 MB published (226,250,494 -> 233,233,280 bytes); the composite image `DbExplorer.r2r.dll` +4.55 MB (+3.5 %);
  `AWSSDK.Core` +1.11 MB, `AWSSDK.DynamoDBv2` +1.20 MB.
- Start-up (12 runs, 3 interleaved series): window visible 341 -> 346 ms (+5), first frame 380 -> 384 ms (+4), interactive
  402 -> 399 ms. Noise between series of the same build is about +-25 ms: the change is not measurable. Under the 15 ms
  blocking threshold; **no AWSSDK assembly loaded at the first frame** (41 assemblies, none AWSSDK).
- First call (R2R, non-composite harness): client 29 ms, first `ListTables` 75 ms (~450 methods JIT-ed), ~105 ms in all; then
  2 to 8 ms per call on loopback. Real network latency is not measured.
- Credentials: `new AmazonDynamoDBClient()` without region ~865 ms then an error; a client without credentials ~840 ms on
  the first call and ~1.54 s on **every** later call (failures are not cached); with `AWS_EC2_METADATA_DISABLED` 18 ms;
  explicit credentials and region never reach IMDS. `localhost` as endpoint +2.1 s via IPv6 on Docker Desktop.
- PartiQL and number facts: recorded in the Design sections above.
- Not verified in the spike: the SSO / assume-role flow (needs the user's profile), real DynamoDB behaviour, the composite
  image with a real call, thousands of items.

## Risks
| Risk | Mitigation |
| --- | --- |
| AWS SDK weight at start-up | Measured fine; lazy client; the `$heavy` regex and a test keep it fine. Re-measure at the end of phase 1 on the real app (composite image, first launch after an update) |
| SSO / MFA / assume-role complexity | Explicit credential sources, clear messages, `aws sso login` hint; flow verified with the user's real profile before shipping phase 1 (Open decisions) |
| The read-only guard is lexical | Documented plainly; the IAM read-only role is the real barrier; the read-only checkbox defaults to on |
| Unintended AWS cost (scans, auto-refresh, restored tabs) | Cost guard, no auto-refresh, restored tabs never read, page limit 100, consumed capacity shown in the status bar |
| DynamoDB Local differs from the service | Integration tests avoid fidelity-dependent assertions; manual check on a real account before each release that touches paging or PartiQL |
| A relational path silently serves the new kind | Phase 0 exhaustiveness inventory, the enumerate-all-kinds test, capability flags instead of kind checks |
| Large or deeply nested items hurt the grid | Summaries in cells, full value only in the viewer; truncate display, not data; test with large items (not covered by the spike) |

## Decisions (2026-12-02: the user approved all five proposals below)
1. **SSO and assume-role verification (decided: done before phase 1).** Status: (a) and (d) verified, (b) partial (missing
   token only), (c) not applicable (no profile with `role_arn`), (e) not verified; see the "Test SSO reel" section of the
   spike report. Remaining to verify during phase 1: an expired (present) token, in-process credential refresh, `aws login`.
   Original plan: the spike could not. Test with the user's
   real profile: (a) `aws sso login --profile x`, then `ListTables` through `CredentialProfileStoreChain` with `AWSSDK.SSO` and
   `AWSSDK.SSOOIDC` referenced; (b) an expired token: the error text and the latency; (c) a profile with `role_arn` and
   `source_profile` with `AWSSDK.SecurityToken`; (d) a profile without a region; (e) behaviour next to `aws login` (console
   credentials, `AWSSDK.Signin`). Record the results in the spike report.
2. **Ship a read-only IAM policy snippet in the docs (proposal: yes)**: a short policy allowing `dynamodb:ListTables`,
   `DescribeTable`, `GetItem`, `BatchGetItem`, `Query`, `Scan`, `PartiQLSelect`, and, as an optional stricter variant, one that
   uses the `dynamodb:FullTableScan` condition key to deny full table scans. Check the exact action and condition names against
   the AWS docs when writing it; this spec does not assert them.
3. **Scan-confirmation threshold default (proposal: 100 MB, configurable)**: about 25,000 RCU of eventually consistent reads at
   most, small enough to protect, large enough not to nag on development tables.
4. **First release: item viewing only (proposal: yes)**: ship phases 1-3, then phase 4 after some real use. The alternative
   (ship editing with the first release) trades a longer first delivery for one release note.
5. **Reload of a restored Query tab (proposal: off)**: Query on a full key is cheap but still a read at start-up.

## Left to the builder
The exact shape of the document session and of its routing in `SessionManager` (second method vs a common base) and the names
in `Core/Documents/`; the full list of capability flags (the minimum is above); the layout and icons of the dialog, the tree
nodes and the item viewer, following `docs/ui/README.md`; the AWS region list and its source; the PartiQL vocabulary and the
completion contexts; how summaries are truncated; the wording of messages not given above; the UiShots scenes; the setting
names and where they sit in Settings; whether the JSON viewer uses `Document.ToJson` or its own writer. The builder runs
phase 0 first and reports every `switch` it found beyond the table above.
