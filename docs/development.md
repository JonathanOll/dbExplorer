# Development

Building, testing and publishing dbExplorer, and how its start-up time was measured. Rules for contributors and agents are
in [`CLAUDE.md`](../CLAUDE.md); UI conventions in [`ui/README.md`](ui/README.md).

## Build, test, publish

Requirements: Windows 10/11, the .NET 10 SDK, and PowerShell 7 (`pwsh`) to run `publish.ps1` and `scripts\measure-startup.ps1`
(they will not run in Windows PowerShell 5.1).

```powershell
dotnet build DbExplorer.sln -c Release
dotnet test  DbExplorer.sln                 # 980+ tests; DB integration tests are skipped unless configured, see below
dotnet run --project src/DbExplorer.App -c Release
```

Fastest-launching build, into `dist\`:

```powershell
.\publish.ps1                      # self-contained, ReadyToRun composite, ~160 MB, launches in ~0.26 s
.\publish.ps1 -FrameworkDependent  # ~57 MB, needs the .NET 10 runtime, launches in ~0.32 s
```

`publish.ps1` cleans `dist\` and the `obj\` folders, publishes `win-x64`, prints the exe path and size, then launches the
published exe 5 times against a throw-away data dir and prints the startup numbers (use `-Runs N` for more).
Do not enable trimming: Avalonia bindings and the database providers use reflection.

Script of the installer: `pwsh .\scripts\test-install.ps1 [-Engine pwsh]` runs the real `install.ps1` against throw-away
folders and a throw-away registry key (it needs network, downloads the latest release a few times, and checks that
nothing else was touched; the GitHub CLI is only needed for its `-UseGh` and fallback scenarios).

## UI screenshots

`dotnet run --project tools/UiShots -- <outDir> <scene>[,scene] [light|dark]` renders headless PNGs of the scenes defined in
[`tools/UiShots/Program.cs`](../tools/UiShots/Program.cs). The published ones are in [`ui/after/`](ui/after).

## Integration tests against real databases

The unit tests use fakes and SQLite. The PostgreSQL, SQL Server and MySQL / MariaDB driver tests also have integration variants that are
skipped unless an environment variable holds a connection string to a scratch database. They create uniquely named
throw-away schemas and drop them afterwards, but do not point them at a database you care about.

```powershell
$env:DBX_PG    = 'Host=localhost;Port=5432;Database=scratch;Username=postgres;Password=...'   # Npgsql connection string, PostgreSQL 11+
$env:DBX_MSSQL = 'Server=localhost;Database=scratch;User Id=sa;Password=...;TrustServerCertificate=True'   # ADO.NET connection string
$env:DBX_MYSQL = 'Server=127.0.0.1;Port=3306;User ID=root;Password=...'                               # MySqlConnector string, MySQL 8 or MariaDB 10.6+
dotnet test tests/DbExplorer.Core.Tests
```

`DBX_MYSQL` needs a user that may create and drop databases (each test uses a throw-away one); run it once per engine.
MySQL with binary logging also needs `log_bin_trust_function_creators = 1` (the tests create a function). Throw-away
servers: `docker run -d -e MYSQL_ROOT_PASSWORD=pw -p 127.0.0.1:33306:3306 mysql:8.4` (or `mariadb:11.4` with
`MARIADB_ROOT_PASSWORD`).

The read-only IAM policy a real DynamoDB connection needs (and a stricter one without full scans) is in
[dynamodb-iam.md](dynamodb-iam.md).

DynamoDB has its own opt-in tests against DynamoDB Local: `DBX_DYNAMODB = 'http://127.0.0.1:8000'`, with
`docker run -d -p 127.0.0.1:8000:8000 amazon/dynamodb-local`. Use `127.0.0.1`, not `localhost`: on Docker Desktop
`localhost` tries IPv6 first and makes every first call about 2 seconds slower. The `PartiQl_*` cases cover `ExecuteStatement`:
a keyed `SELECT` and a scan, paging by `Limit` and `NextToken` until no token, a syntax error starting with `PartiQL:`, `ORDER BY`
without `WHERE` refused by the server, a reserved word that works only quoted, a missing table named in the message. Item editing has its own cases: `PutItem` that refuses an existing key, `UpdateItem` with a stale expected value (the
failed condition returns the stored item), `DeleteItem` of a missing item, and the PartiQL `INSERT`, `UPDATE` and `DELETE`
shapes. LocalStack also works: `docker run -p 4566:4566 localstack/localstack`, `DBX_DYNAMODB = 'http://127.0.0.1:4566'`
(any credentials are accepted; LocalStack keeps tables per region, so use the region that created them, `us-east-1` for
the `Local` source). Its `*.localhost.localstack.cloud` host names count as loopback: no plain-http warning. The suite has
not been run against LocalStack yet (no Docker daemon was available): record failing cases here. The tests create uniquely named tables
(`dbx_<guid>_a`, ...) and delete them, and assert nothing that Local does differently from the service. The differences
seen in the spike: table names are case-insensitive, provisioned throughput is ignored, and `ExecuteStatement` honours
`Limit` since Local 3.3.2 (older versions ignored it). Local also writes a number such as `1E+125` out in full (126
digits), so the number test compares with what a raw `GetItem` returns. The read tests (`Describe_*`, `Scan_*`,
`Query_*`) create tables with a number sort key `sk`, a global index `gsi1` on `gk` and a local index `lsi1` on `lk`:
a new test table needs all three to be reusable by them. Credential resolution is tested without a server, on temp AWS files:
the test assembly points `AWS_CONFIG_FILE` and `AWS_SHARED_CREDENTIALS_FILE` at a sandbox before anything touches the SDK,
which reads both once per process, so no test reads your real `~/.aws`.
Assuming a role is covered without a server: `AwsArnTests` (the ARN form), `DynamoDbCredentialTests` (a profile with `role_arn` and
`source_profile`, an explicit Role ARN on keys or a profile, `mfa_serial` and web identity refused, `Local` plus a Role ARN
refused, the STS region explicit so no instance metadata probe) and `DynamoDbErrorsTests` (the role message). The real STS
call is a manual check, see the matrix in the [spike report](superpowers/specs/2026-12-02-dynamodb-spike-report.md). The
`AWSSDK.SecurityToken` assembly is loaded only when a role is assumed, never at start-up. TTL and stream details and the
attribute sample are covered by `DynamoDbTableMapperTests`, `DynamoDbClientTests` and `DocumentStructureTests`; the
integration suite does not exercise them.


The SSH tunnel has its own opt-in test, `DBX_SSH = 'user:password@sshHost:22|targetHost:5432'` (the target is resolved from
the SSH server). Without it the tests cover host key storage and refusal, the session / tunnel life cycle (a fake
`ISshTunnel`), the failures of the real tunnel that need no server, and the TLS server name sent through a tunnel (a
stand-in PostgreSQL server). The TLS modes, root CA and client certificate are tested the same way
(`PostgresTlsServer`: certificates generated by the test, handshake then a refused sign-in). Windows and Microsoft Entra sign-in are only tested down to the
connection string.

All connections are opened by `ConnectionLink` (driver plus optional tunnel), owned by the `Session`. A new engine supports
tunnels by implementing `IDbDriver.NetworkTarget` and `IDbDriver.CreateTunneledConnection`.

## Claude Code server

`DbExplorer.exe --mcp --data-dir <folder>` speaks MCP on stdin and stdout ([Claude Code](claude-code.md)); point it at a
throw-away data folder when trying it. Its tests (`ClaudeToolsTests`) use real SQLite files and drive the server through the
SDK's client; `ClaudeSqlServerTests` runs when `DBX_MSSQL` is set. When adding a tool, add it to `ClaudeToolCatalog` and
`ClaudeTools`, treat every argument as hostile, and go through `ClaudePolicy`.

## Startup performance

The pass/fail bar from the design is a usable window in under about 1 s. Measured on the dev machine (Windows 11,
Release, win-x64) with `scripts\measure-startup.ps1`: it launches the exe with a throw-away `--data-dir` holding a
synthetic 8-connection config, polls the process's own top-level windows until one is visible (no input is ever sent),
reads the working set 3 s later, kills the process. Times are process start to main window visible. A trace inside the
app showed the first painted frame lands about 55 ms after that moment. Median of 10 warm launches.

| Build | Warm median (min-max) | First launch of a fresh build ("cold") | Working set |
| --- | --- | --- | --- |
| Baseline: framework-dependent, JIT (the build before this work) | 716 ms (704-833) | 4 037 ms (2 315 for a fresh publish of the same code) | 89 MB |
| + ReadyToRun (app and all dependencies) | 430 ms (415-443) | 1 343 ms | 82 MB |
| + config load on a worker thread | ~385 ms | ~1 350 ms | 77-82 MB |
| + ReadyToRun composite, framework-dependent | ~325 ms (316-336) | 4 085-4 204 ms | 82 MB |
| **+ ReadyToRun composite, self-contained (published default)** | **260 ms (256-290)** | **3 747-8 730 ms** | **84 MB** |

Restoring open tabs costs nothing before the window is visible: the session file is read on the same worker thread as the
config, and the tabs are rebuilt after the window opened (as shells; only the active table tab connects and queries, in
the background). A/B on a plain Release build (`measure-startup.ps1 -SessionTabs 6`: six table tabs on unreachable servers
plus a script, 12 launches per series, two rounds, the machine was noisy): warm min 766 / 874 ms before, 754 / 863 ms with
the change and no session file, 766 / 768 ms with a six-tab session; medians moved by the machine's noise (785-1099 ms in
every series), not by the feature.

The warm column is the one that matters day to day. The "cold" column is the very first launch after a build or publish
(a new copy of the files); it is dominated by Windows Defender's one-time scan of the new files, not by our code, and
**the composite images make it worse** (about 4-9 s instead of 1.3 s with plain ReadyToRun: the composite image is one
large new file, 24 MB framework-dependent, ~100 MB self-contained). It happens once per publish, and `publish.ps1`'s own
measurement launch absorbs it, so the first launch you do yourself is already a warm one. A true cold start after a
reboot (file cache empty, Defender already done) could not be measured without administrator tools (RAMMap), so the
"under 1 s from a cold disk" bar is verified for warm launches only. If a slow first launch after each publish matters
more than 60 ms per launch, publish with plain ReadyToRun instead (remove `PublishReadyToRunComposite`).
What was tried, and what was kept:

- **ReadyToRun: kept.** The biggest win (716 to 430 ms): the app's own code is no longer JIT-ed (0 of the ~2600 JIT-ed
  methods were ours; they are Avalonia generics and P/Invoke stubs).
- **ReadyToRun composite: kept.** Putting app, Avalonia and the dependencies in one image lets the compiler precompile
  Avalonia's generic instantiations over its own types: JIT-ed methods 2609 to ~1200, about 385 to ~330 ms (A/B on the same
  build, measured before the worker-thread config load).
- **Self-contained (with the runtime in the composite): kept as the publish default.** A further ~65 ms (325 to 260 ms)
  for 160 MB of disk instead of 57 MB; `-FrameworkDependent` is the small alternative.
- **Config load on a worker thread: kept.** Overlaps the ~45 ms config read with Avalonia's ~90 ms platform setup
  (428 to 385 ms). Warming Avalonia control types on a worker thread was tried and rejected: their static constructors
  need platform services of the UI thread (`TypeInitializationException`, process crash).
- **Tiered compilation settings: no effect, left as is.** `TieredPGO=false` and `TieredCompilationQuickJitForLoops=true`
  (already in the csproj) are neutral at startup (PGO on: 430 ms, off: 430 ms); `TieredCompilation=0` is slower
  (589 ms), `TC_QuickJitForLoops=0` is slower (493 ms), `gcConcurrent=0` and a 64 MB gen0 budget do not help.
- **Rendering: software kept as the default.** GPU/ANGLE (`DBEXPLORER_RENDERING=gpu`) starts ~100 ms later (367 ms vs
  260 ms) and uses about 80 MB more RAM (164 MB vs 84 MB). Scrolling a 200 row x 20 column grid by script (360 frames,
  rows and columns) was the same in both: mean frame 17.0 ms software vs 17.7 ms GPU, p95 ~30 ms in both, so the frame
  time is UI-thread layout, not painting.
- **Avalonia/runtime options: rejected, no measurable gain.** `UseWin32().UseSkia()` instead of `UsePlatformDetect()`,
  an explicit default font, `RedirectionSurface` composition only, `InvariantGlobalization`, `UseNls`. There is no custom
  font or `WithInterFont` (the system font is used).
- **Provider assemblies:** Npgsql, Microsoft.Data.SqlClient, MySqlConnector and the AWS SDK (`AWSSDK.*`) are not loaded at
  startup (checked from the loaded-assembly list); they load on the first connection of that kind. For the AWS SDK this is
  also pinned by tests: `AwsSdkIsolationTests` (no type outside `DbExplorer.Core.Documents.DynamoDb` names an SDK type) and
  `StartupAssembliesTests` (launches the exe with a DynamoDB connection and reads the trace).
- **Linked groups, reopen-closed-tab and fuzzy search: nothing runs before the first paint.** Groups are a few lines of the
  small `config.json` read on the worker thread; the Groups section of the tree is built in memory from it (no I/O, no
  database), and the run, switch, schema-check, reopen and quick-open code only runs on a command. A/B of the published exe
  against the build before this work, interleaved on the same (noisier than above) machine: 316 / 318 ms vs 303 / 323 ms.
- **Trimming / single-file: not used** (Avalonia bindings and the providers use reflection, and it did not look necessary).

### Timing trace and later measurements

With env `DBEXPLORER_STARTUP_TRACE=<file>` the app writes, about half a second after it is idle, one line per milestone
(milliseconds since process start, JIT-ed method count) and the assemblies loaded at the first frame and at
"interactive" (restored tabs laid out, UI thread idle). `measure-startup.ps1` sets it, prints both medians and fails when
a database provider, SSH, Azure sign-in or AWS SDK assembly is loaded before the first frame (its synthetic config holds a
DynamoDB connection for that reason).

Windows 10, 8 logical processors, published self-contained exe, medians of 12 warm launches, interleaved, `--data-dir` on
synthetic data ("small": 8 connections; "large": 60 connections, 16 restored tabs, a 400-line script active):

| Milliseconds (small / large) | Before the features since 66b23bc | With them | With source-generated JSON |
| --- | --- | --- | --- |
| Window visible | 327 / 352 | 339 / 365 | 325 / 350 |
| First frame | 354 / 377 | 366 / 414 | 350 / 383 |
| Interactive | 355 / 534 | 368 / 566 | 351 / 543 |
| JIT-ed methods at the first frame | 1161 / 1283 | 1392 / 1511 | 557 / 558 |

- **Source-generated JSON for the config, the tab session and the unsaved scripts: kept.** Reflection metadata cost about
  75 ms on the worker thread, longer than Avalonia's platform setup, so the UI thread waited for it. A file read before
  the window is usable belongs in `Config/StartupJsonContexts.cs`. A property with a default value in those types must be
  `set`, not `init` (the generator drops the default of a missing `init` property; `StartupJsonTests` checks it).
- **Session file and downgrades.** New tab kinds are appended to `SavedTabKind` and written by name; a new build reads
  every older `session.json` unchanged. An older build does not: one that meets a kind it does not know (`"Document"`,
  the DynamoDB tabs) gets a `JsonException`, and `TabSessionStore.Load` moves the whole file aside as corrupt, so that run
  restores no tab at all, not only the document ones. Unsaved scripts are not lost (they live in their own store). Action
  tabs add no kind: one with a file is a `Script` entry with its `.dbxactions` path (plus `ActionId`), one without is in the
  separate `Actions` list, which older builds ignore (so they neither show it nor keep it in the file they write). Their
  autosaves are in `scripts\actions\`, which older builds do not read.
- **First launch after an update**: with only the app's own binaries new, about 3.0 s with the composite image against
  1.0 s with plain ReadyToRun (7 launches each), while a warm launch is about 165 ms faster with the composite (365 vs
  529 ms). Composite is kept. Taking SSH, Azure sign-in and crypto libraries out of the composite
  (`PublishReadyToRunCompositeExclusions`, 114 to 84 MB) changed neither number; taking only the app's two assemblies
  out gained 0.2 s on the first launch and lost 15 ms on warm ones. Neither was kept.
