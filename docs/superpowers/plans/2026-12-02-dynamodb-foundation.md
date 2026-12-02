# DynamoDB Foundation (phases 0-1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A user can add an "Amazon DynamoDB" connection (region, credentials source, optional endpoint, read-only by default), test it, save it, connect it and see its table names in the navigator. No AWS SDK assembly loads before the first frame, and no relational path can quietly serve the new kind.

**Architecture:** Phase 0 adds `DbKind.DynamoDb` and makes every `switch` on `DbKind` name the relational engines it serves and throw for any other kind. Phase 1 adds `EngineCapabilities` (what a kind can do, read by the UI instead of the kind) and `AwsConfig` on `ConnectionConfig`. It adds a document abstraction in `Core/Documents/`: a stateless `IDocumentDriver` makes an `IDocumentClient`, and a `DocumentSession` owns that client. `SessionManager` opens a document session through the same attempt, gate and cancellation code as a relational one, using a small common base `OpenSession`. All AWS SDK code lives in one namespace, `DbExplorer.Core.Documents.DynamoDb`, and runs only inside methods called on connect or test.

**Tech Stack:** .NET 10, Avalonia 11, CommunityToolkit.Mvvm, xUnit (+ `Xunit.SkippableFact` in Core tests, `Avalonia.Headless.XUnit` in App tests), System.Text.Json source generation, `AWSSDK.DynamoDBv2` 4.1.0.4, `AWSSDK.SSO` 4.1.0.4, `AWSSDK.SSOOIDC` 4.1.0.4.

**Spec:** `docs/superpowers/specs/2026-12-02-dynamodb-support-design.md` (with the measurements in `docs/superpowers/specs/2026-12-02-dynamodb-spike-report.md`)

**Out of scope (separate plans):**
- Phase 2: `DescribeTable`, Keys / Indexes nodes, Structure panel, the document tab with Scan / Query and the cursor stack, the item viewer, the cost guard, restored tabs, the disabled-feature tooltips table, the metadata cache and quick open for document tables.
- Phase 3: PartiQL.
- Phase 4: editing.
- Phase 5: export, MCP read, assume-role / `RoleArn`, LocalStack notes.

**Seams phase 2 consumes:**
- `IDocumentClient`: phase 2 adds `DescribeTableAsync`, `ReadPageAsync`, `ExecutePartiQlAsync` and the `DocumentValue` type.
- `DocumentSession.Client` and `DocumentSession.Tables`.
- `SessionManager.GetOrOpenDocumentAsync`, `FindDocument` and `RefreshDocumentTablesAsync`.
- `ConnectionTreeViewModel.ApplyDocumentTables` and `DocumentTableNodeViewModel`: phase 2 gives table nodes lazy Keys / Indexes children and an open action.
- `EngineCapabilities` and `DbKindNames.ShortName`.

## Global Constraints

- `CLAUDE.md`:
  - Core has no UI and no Avalonia types. Logic goes in view models or Core, never in code-behind.
  - Database work runs off the UI thread and honours cancellation.
  - Files are LF. Comments say why.
  - Conventional Commits, one topic per commit (`feat(dynamodb): ...`, `refactor(kinds): ...`).
  - `dotnet build` then `dotnet test` green before each commit, then commit and push to `main` (no branch, no PR).
  - Commit messages end with the session attribution lines. A user-facing sentence goes in a `Release-note:` trailer (Task 8 only).
- `QuickOpenTests.Rank_FiveThousandItems_StaysFast` is timing-sensitive: if it fails only in the full run, rerun it alone.
- Start-up: "no AWS SDK type reachable from anything the first frame executes".
  - No `AWSSDK` type in a field, property, constructor, static initialiser or method signature of any type outside `DbExplorer.Core.Documents.DynamoDb`.
  - The SDK client is created inside a method on first use.
  - `DocumentDriverFactory` instantiates nothing that loads the SDK.
- Credentials are never resolved through the AWS default chain. Never call `new AmazonDynamoDBClient()` without arguments, `FallbackCredentialsFactory` or `DefaultAWSCredentialsIdentityResolver`.
  - The region is always set on the client config: `RegionEndpoint`, or `ServiceURL` plus `AuthenticationRegion`.
  - Keep the `AWSCredentials` instance for the life of the session: an SSO exchange costs about 0.6 s on each resolution and is not cached between processes.
- Endpoint: a typed `localhost` becomes `127.0.0.1` with the note `"localhost" made every first call about 2 seconds slower on Docker Desktop (IPv6); using 127.0.0.1.` (the spec's backticks rendered as double quotes, as every UI text here). The endpoint must be `http` or `https`; `http` to a non-loopback host warns. Integration tests use `127.0.0.1`, never `localhost`.
- Read-only is checked by default for a new DynamoDB connection. The relational default is unchanged.
- Persistence:
  - Old config files load unchanged.
  - `DbKind` and `AwsAuthKind` are written by name (`UseStringEnumConverter`).
  - `Database` stays non-null: the region, or "" for a custom endpoint.
  - Config JSON is source-generated (`Config/StartupJsonContexts.cs:10-12`). A property with a default value in those types must be `set`, not `init`, or the generator drops the default when the property is missing (`docs/development.md:152-153`, `StartupJsonTests`). `AwsConfig` is a positional record with constructor defaults like `TlsConfig`, which `StartupJsonTests` already proves loads.
- `AuthMode` is not extended. A DynamoDB connection keeps `Auth = AuthMode.Password`, because `SessionManager.cs:316`, `Session.PlainPassword` and `ClaudePolicy.cs:35` read it.
- Secrets: the access key id goes in `User`, the secret access key in `ProtectedPassword` (DPAPI). No session token in v1.
- MCP: DynamoDB is excluded through the `ClaudePolicy.CannotConnectUnattended` hook with "DynamoDB is not supported by Claude Code access yet." The Settings > Claude Code page does not offer it.
- The UI branches on `EngineCapabilities`, never on `Kind == DbKind.DynamoDb`.
- UI rules (`docs/ui/README.md`):
  - `{DynamicResource Dbx...}` tokens only, no hex colour.
  - Monochrome icons from `Styles/Icons.axaml`.
  - One primary button per dialog.
  - Disabled means dimmed plus a tooltip that says why (`ToolTip.ShowOnDisabled="True"`).
  - Every icon-only button has a tooltip and an `AutomationProperties.Name`.
  - Keyboard focus stays visible.
  - This work adds no shortcut.
- DynamoDB integration tests are opt-in: env `DBX_DYNAMODB=http://127.0.0.1:8000` (`docker run -p 8000:8000 amazon/dynamodb-local`). They are skipped without it, create uniquely named tables and delete them. They are never required, and they assert nothing that DynamoDB Local does differently from the service.

## Review Focus

- **A relational command run on a document connection.** The cases are:
  - New SQL script (Ctrl+N, context menu, palette), Go to table (Ctrl+T, which receives a null `Session`), ER diagram, Add to group (menu and drag onto a group).
  - F5 refresh, `EnsureConnectedAsync` callers (search, compare, group runs), routine loading, and the metadata cache feeding quick open.

  Each must refuse with a status message or do the document thing, never throw, open a dead tab or silently do nothing. Pinned in Task 7 by `RelationalEntryPoints_OnADocumentConnection_Refuse` and `Connect_DocumentConnection_LoadsNoRoutines_AndWritesNoMetadataCache`.
- **Editing a connection across families.**
  - A PostgreSQL connection with saved table tabs edited into DynamoDB would restore relational tabs on a document connection. The reverse loses `Aws`.
  - The edit dialog offers only kinds of the connection's own family. Pinned in Task 8 by `Edit_OffersOnlyKindsOfTheSameFamily`.
- **Endpoint text as people type it.** Covers:
  - `http://LOCALHOST:8000/`, `http://localhost` and `https://localhost:4566/path`.
  - `localhost:8000` (no scheme, which `Uri` parses with scheme `localhost`), `ftp://x` and whitespace.
  - `http://localhost.example.com` (must not be rewritten), `http://[::1]:8000` (loopback, no warning) and `http://10.0.0.5:8000` (warns).

  Pinned in Task 4 by `Check_Endpoints` and in Task 8 by `Endpoint_IsNormalisedOnSave_WithTheNote`.
- **No region anywhere.** An empty Region field with a profile that has no `region`, or Local with an empty region, must fail before any client is built. It must never let the SDK probe IMDS (the spike measured about 865 ms, then an error). Local still signs with an explicit region. Pinned in Task 6 by `Resolve_ProfileWithoutRegion_AndNoRegionField_FailsAtTheEndpointStage_WithoutAClient` and `Resolve_Local_EmptyRegion_SignsWithUsEast1`, and in Task 8 by `Region_IsRequired_UnlessAnEndpointIsSet`.
- **Credential-stage failures.** Covers:
  - An unknown profile.
  - The generic `AmazonClientException` "No valid SSO Token could be found." (missing or expired token).
  - A profile needing an assembly we do not ship (`AWSSDK.SecurityToken` for `role_arn`, `AWSSDK.Signin` for `aws login`). `TryGetAWSCredentials` throws `InvalidOperationException` instead of returning false.
  - The SSO packages missing from the output.

  Each gives a stage-named message, never `ConnectionStageException.Database(e)`, which pattern-matches Npgsql and SqlClient types. Pinned in Task 6 by `Errors_Classify`, `Resolve_UnknownProfile_SaysSo`, `Resolve_ProfileNeedingAnUnshippedAssembly_SaysWhich` and `SsoPackages_AreShippedWithCore`.

---

## Task graph

| Step | Tasks | Order |
| --- | --- | --- |
| Phase 0 | T1 | first, alone (its own commits) |
| Phase 1 model | T2 -> (T3 ‖ T4 ‖ T9) | T3, T4, T9 touch disjoint files, parallel after T2 |
| Phase 1 sessions | T5 | after T2 and T3 |
| Phase 1 SDK | T6 | after T4 and T5 |
| Phase 1 UI | T7 -> T8 | T7 after T6. T8 after T7: it makes the engine selectable, so the tree must already work |

## File structure

**Core, new:**
- `Model/DbKinds.cs` (T1).
- `Model/EngineCapabilities.cs`, holding `EngineFamily` and `EngineCapabilities` (T2).
- `Model/AwsConfig.cs`, holding `AwsAuthKind` and `AwsConfig` (T3).
- `Documents/AwsEndpoint.cs`, `Documents/AwsRegions.cs`, `Documents/AwsProfileFiles.cs`, all SDK-free (T4).
- `Documents/IDocumentDriver.cs`, `Documents/IDocumentClient.cs`, `Documents/DocumentDriverFactory.cs`, `Sessions/OpenSession.cs`, `Sessions/DocumentSession.cs` (T5).
- `Documents/DynamoDbDriver.cs`, which mentions no SDK type (T6).
- `Documents/DynamoDb/DynamoDbClient.cs`, `Documents/DynamoDb/AwsCredentialSource.cs`, `Documents/DynamoDb/DynamoDbErrors.cs`: the only SDK code (T6).

**Core, modified:**
- `Model/DbKind.cs`, `Model/DbKindNames.cs`, `Model/ConnectionAuth.cs` and the switch files listed in T1.
- `Model/ConnectionConfig.cs` and `Config/ConfigStore.cs` (T3).
- `Sessions/Session.cs`, `Sessions/SessionManager.cs` (T5).
- `Sessions/ConnectionStageException.cs` and `DbExplorer.Core.csproj` (T6).
- `Claude/ClaudePolicy.cs` (T9).

**App, new:**
- `ViewModels/ConnectionDialogViewModel.Aws.cs` (T8).
- `ViewModels/DocumentNodes.cs`, holding `DocumentTablesNodeViewModel` and `DocumentTableNodeViewModel` (T7).

**App, modified:**
- T1: `ViewModels/ConnectionDialogViewModel.cs`, `.Auth.cs`.
- T7:
  - `ViewModels/TreeNodes.cs`, `ConnectionTreeViewModel.cs`, `ConnectionTreeViewModel.Diagrams.cs`, `MainViewModel.cs`, `GroupEditorViewModel.cs`.
  - `Views/MainWindow.axaml`, `Views/EngineIcon.cs`, `Styles/Icons.axaml`.
- T8: `ViewModels/ConnectionDialogViewModel*.cs`, `Views/ConnectionDialog.axaml`.
- T9: `ViewModels/Settings/Pages/ClaudeSettingsPage.cs`.

**Tools, scripts, docs:**
- `tools/UiShots/AuthScenes.cs` (T8) and `tools/UiShots/ObjectScenes.cs` (T7).
- `scripts/measure-startup.ps1` and `docs/development.md` (T6).
- `docs/ui/README.md` (T7, T8).

**Tests, Core:**
- New: `DbKindExhaustivenessTests.cs` (T1), `EngineCapabilitiesTests.cs` (T2), `AwsSettingsTests.cs` (T4), `DocumentSessionManagerTests.cs` (T5), `DynamoDbCredentialTests.cs`, `DynamoDbErrorsTests.cs`, `DynamoDbIntegrationTests.cs` (T6).
- Modified: `SqlFoldingTests.cs` (T1), `StartupJsonTests.cs`, `ConfigStoreTests.cs` (T3), `ClaudePolicyTests.cs`, `ClaudeToolsTests.cs` (T9).

**Tests, App:**
- New: `DbKindDialogTests.cs` (T1), `AwsSdkIsolationTests.cs`, `StartupAssembliesTests.cs` (T6), `DynamoDbTreeTests.cs` (T7), `DynamoDbConnectionDialogTests.cs` (T8).
- Fakes: `FakeDocumentDriver` / `FakeDocumentClient` in `TestSupport.cs` (T7).
- Modified: `DialogViewTests.cs` (T8), `Settings/` Claude page tests (T9).

## Phase 0

### Task 1: `DbKind.DynamoDb` and exhaustive kind switches

**Files:**
- Create: `src/DbExplorer.Core/Model/DbKinds.cs`
- Modify (`Core/` = `src/DbExplorer.Core/`; line = the `_ =>` / `default:` arm, verified):

  | Where | Today's default serves | Becomes |
  | --- | --- | --- |
  | `Core/Model/DbKind.cs:10` | - | add `DynamoDb` last (value 4) |
  | `Core/Model/DbKindNames.cs:13` `Display` | unknown -> `ToString()` | `DbKind.DynamoDb => "Amazon DynamoDB"`, `_ => throw` |
  | `Core/Model/ConnectionAuth.cs:44` `AuthModes.For` | SQLite | `DbKind.Sqlite => [Password]`, `DbKind.DynamoDb => []` (no database sign-in: its credentials are `AwsConfig`), `_ => throw` |
  | `Core/Scripting/SqlLexer.cs:47` `SqlLexOptions.For` | SQLite | `DbKind.Sqlite => ...`, `_ => throw` (most SQL code passes through here first) |
  | `Core/Scripting/SqlHighlighter.cs:74,87` | static table over **all** enum values, indexed by `(int)kind` | build over `DbKinds.Relational` only, and `For` throws for a non-relational kind. Otherwise one throwing `For` kills the type initialiser for every engine |
  | `Core/Scripting/SqlHighlightVocabulary.cs:153,167` | SQLite | `DbKind.Sqlite`, `_ => throw` |
  | `Core/Scripting/SqlCompletionVocabulary.cs:118,126,134` | SQLite | `DbKind.Sqlite`, `_ => throw` |
  | `Core/Scripting/SqlFunctionDocs.cs:124` | SQLite | `DbKind.Sqlite => Sqlite`, `_ => throw` |
  | `Core/Scripting/SqlCompletion.cs:333` `DefaultSchema` | SQLite, MySQL (`""`) | `DbKind.Sqlite or DbKind.MySql => ""`, `_ => throw` |
  | `Core/Scripting/SqlCompletion.cs:543` `Fmt` | PostgreSQL, SQLite (`"..."`) | explicit `DbKind.Postgres or DbKind.Sqlite`, `_ => throw` |
  | `Core/Scripting/SqlCompletion.Routines.cs:18` `IsProcedureCall` | SQLite (false) | `DbKind.Sqlite => false`, `_ => throw` |
  | `Core/Scripting/ScriptParameters.cs:54` | SQLite | `DbKind.Sqlite`, `_ => throw` |
  | `Core/Scripting/ScriptConnection.cs:135` probe `default:` | SQLite (`BEGIN`) | `case DbKind.Sqlite:`, `default: throw` |
  | `Core/Scripting/ScriptConnection.cs:333` rollback | SQLite (null) | `DbKind.Sqlite => null`, `_ => throw` |
  | `Core/Scripting/ReadOnlyGuard.cs:98` `AllKinds` | the four engines, listed by hand | `DbKinds.Relational`. PartiQL gets its own guard in phase 3 |
  | `Core/Export/SqlLiterals.cs:35` `TimeSpan` | SQL Server, SQLite | explicit `DbKind.SqlServer or DbKind.Sqlite`, `_ => throw` |
  | `Core/Export/SqlLiterals.cs:43` bytes | SQLite, MySQL (`X'..'`) | explicit, `_ => throw` |
  | `Core/Export/SqlLiterals.cs:67` NUL `default:` | PostgreSQL (refusal) | `case DbKind.Postgres or DbKind.MySql:` keeps the refusal, `default: throw DbKinds.NotRelational`. MySQL never reaches it today (hex form at `:56`) |
  | `Core/Export/SqlLiterals.cs:108` `NotFinite` | SQL Server, MySQL (`NULL`) | explicit, `_ => throw` |
  | `Core/Querying/EditPlanner.cs:205` bytes | SQLite, MySQL | explicit, `_ => throw` |
  | `Core/Querying/KeyResolver.cs:60` `IsKeyable` | SQLite (true) | `DbKind.Sqlite => true`, `_ => throw` |
  | `Core/Querying/TableDataLoader.cs:145` `BeginReadOnlyContextAsync` `default:` | SQL Server | `case DbKind.SqlServer:`, `default: throw` before touching the connection |
  | `Core/Plans/PlanCapture.cs:215` `default:` | SQLite | `case DbKind.Sqlite:`, `default: throw`, plus `if (!kind.IsRelational()) throw DbKinds.NotRelational(kind);` as the first line of `Extract` (`:192`), before the `try`, which would otherwise turn the throw into "no plan" |
  | `Core/Plans/QueryPlan.cs:205,213` | SQLite and non-JSON MySQL (`.txt`) | `DbKind.Sqlite or DbKind.MySql => ".txt"` / `"Query plan (text)"`, `_ => throw` |
  | `Core/Claude/Assist/ClaudePayload.cs:98` `Engine` | SQLite | `DbKind.Sqlite => "SQLite"`, `_ => throw` |
  | `Core/Claude/Assist/ClaudeRedactor.cs:166` `IsString` | SQL Server, SQLite | explicit, `_ => throw`. The constructor (`:28`) throws `DbKinds.NotRelational` for a non-relational kind |
  | `Core/Claude/ClaudeSqlPolicy.cs:75` `RefuseOtherDatabase` | every kind but SQL Server / MySQL returns null | `DbKind.Postgres or DbKind.Sqlite` return null, a non-relational kind throws |
  | `Core/Sessions/ConnectionLink.cs:26` `For` | non-SQLite opens a tunnel | first line: `if (!config.Kind.IsRelational()) throw DbKinds.NotRelational(config.Kind);` |
  | `App/ViewModels/ConnectionDialogViewModel.cs:13-19` `DefaultPorts` | `KeyNotFoundException` | add `[DbKind.DynamoDb] = null` (Task 2 replaces the dictionary with `EngineCapabilities.DefaultPort`) |
  | `App/ViewModels/ConnectionDialogViewModel.Auth.cs:52` `AuthOptions` | PostgreSQL, SQLite | `DbKind.Postgres or DbKind.Sqlite => PostgresAuth`, `_ => []`. A bound property must not throw; Task 8 hides the drop-down |
  | `tests/DbExplorer.Core.Tests/SqlFoldingTests.cs:178` | iterates every `DbKind` | iterate `DbKinds.Relational` |

  Not changed, on purpose:
  - `DriverFactory.For` already throws (the model).
  - `ScriptRunner.KindOf` (`:277`) switches on `DbConnection` types, which a document session never produces.
  - `==` / `is` tests on one kind (`SqlFolding`, `AutoPairs`, `RowLimitRewrite`, `ScriptSplitter`, `ErrorLocation`, ...) are dialect quirks reached only after `SqlLexOptions.For`, which now throws.
  - App targets that test `Kind == DbKind.Sqlite` for text are listed in Task 7.
- Test:
  - Create `tests/DbExplorer.Core.Tests/DbKindExhaustivenessTests.cs` and `tests/DbExplorer.App.Tests/DbKindDialogTests.cs`.
  - Existing tests stay unchanged and green, private arms included: `SqlCompletionTests`, `EditTests`, `ClaudeAssistTests`, `ScriptConnectionTests`, `QueryBuilderTests`, `SqlHighlighterTests`, `PlanTests`, `ExportFormatTests`, `ClaudeToolsTests`.

**Interfaces:**
- Produces, in namespace `DbExplorer.Core.Model`, `public static class DbKinds`:
  - `IReadOnlyList<DbKind> Relational` = `[Postgres, SqlServer, Sqlite, MySql]`.
  - `bool IsRelational(this DbKind kind)`.
  - `NotSupportedException NotRelational(DbKind kind)`, message `$"{kind} is not a relational engine: it has no SQL dialect."`. Every throwing arm above uses it, so it never calls `Display`.

- [ ] **Step 1: Write the characterization tests first, on the unchanged code.**

  In `DbKindExhaustivenessTests`, theories over the four relational kinds that pin today's output:
  - `SqlLiterals.Format(kind, new byte[] { 0xAB })`: SqlServer `"0xAB"`, Postgres `"'\\xAB'"`, Sqlite `"X'AB'"`, MySql `"X'AB'"`.
  - `SqlLiterals.Format(kind, double.NaN)`: Postgres `"'NaN'"`, Sqlite `"NULL"`, SqlServer `"NULL"`, MySql `"NULL"`.
  - `SqlLiterals.Format(kind, new TimeSpan(1, 2, 3))`: SqlServer and Sqlite `"'01:02:03'"`; Postgres and MySql the value the unchanged code returns, captured by running once.
  - `SqlLiterals.Format(DbKind.Postgres, "a\0b")` throws `ExportException`.
  - `QueryPlan` `FileExtension` / `FileKindName`: SqlServer `.sqlplan`, Postgres `.json`, Sqlite `.txt` / "Query plan (text)", MySql with `Raw = "{}"` -> `.json`, MySql with `Raw = "-> x"` -> `.txt`.
  - `KeyResolver.IsKeyable` of a `float` column: SqlServer true, Postgres true, MySql false, Sqlite true.
  - `AuthModes.For`: Sqlite `[Password]`, Postgres and MySql `[Password, Integrated]`, SqlServer the seven modes.
  - `SqlLexOptions.For(Sqlite)` equals `new SqlLexOptions(BracketIdentifiers: true, LineCommentsEndAtLineFeed: true)`.
  - `SqlCompletionVocabulary.Keywords(Sqlite)` contains the first entry of `SqliteKeywords`.
  - `SqlHighlighter.For(kind).Kind == kind`.
  - `ScriptParameters.Find("select :a, @b, $1, ?", kind)` names as returned today.
  - `ClaudeSqlPolicy.RefuseOtherDatabase("select * from other.dbo.t", Postgres, ["other"])` is null.

  Run `dotnet test tests/DbExplorer.Core.Tests --filter DbKindExhaustivenessTests`. Expected: PASS. Commit `test(kinds): pin the per-engine output of the DbKind switches`.
- [ ] **Step 2: Write the failing tests.**

  In `DbKindExhaustivenessTests`:
  - `EveryNonRelationalKind_IsRefusedByEverySqlEntryPoint`: theory over `Enum.GetValues<DbKind>().Where(k => !k.IsRelational())`. Each entry point throws `NotSupportedException`: `SqlLexOptions.For`, `SqlLexOptions.Readings`, `SqlHighlightVocabulary.For`, `SqlHighlighter.For`, the three `SqlCompletionVocabulary` methods, `SqlFunctionDocs.Describe("abs", k)`, `SqlLiterals.Format(k, new byte[1])`, `KeyResolver.IsKeyable`, `ScriptParameters.Find("x", k)`, `new QueryPlan { Engine = k, ... }.FileExtension`, `ClaudeSqlPolicy.RefuseOtherDatabase("x", k, [])`, `new ClaudeRedactor(k)`, `ReadOnlyGuard.IsWrite("select 1", k)`, `TableDataLoader.BeginReadOnlyContextAsync(null!, k, default)` (awaited), `ConnectionLink.For(config with Kind k, ...)`, `DriverFactory.For(k)`, `PlanCapture.Extract(result, k, PlanMode.Estimated)`.
  - `RelationalKinds_StillHighlight_AfterANonRelationalKindWasRefused`: call `SqlHighlighter.For(DbKind.DynamoDb)` and catch, then `SqlHighlighter.For(kind)` for each relational kind works.
  - `Display_DynamoDb` is `"Amazon DynamoDB"`.
  - `AuthModes_DynamoDb_IsEmpty`.
  - `Relational_IsTheFourEngines`: `DbKinds.Relational` equals `[Postgres, SqlServer, Sqlite, MySql]`, `IsRelational(DynamoDb)` false.
  - `ReadOnlyGuard_IsWrite_KindAgnostic_IgnoresDynamoDb`: `IsWrite("delete from t")` true, `IsWrite("select 1")` false.

  In `DbKindDialogTests` (App), `EveryKind_CanBeSetOnTheDialog_WithoutThrowing`: theory over `Enum.GetValues<DbKind>()`. Set `Kind`, then read `PortWatermark`, `AuthOptions` and `SelectedAuthOption`. DynamoDb gives `""` and an empty list.
- [ ] **Step 3: Run** `dotnet test tests/DbExplorer.Core.Tests --filter DbKindExhaustivenessTests` and `dotnet test tests/DbExplorer.App.Tests --filter DbKindDialogTests`. Expected: FAIL to compile (`DbKind.DynamoDb`, `DbKinds` missing).
- [ ] **Step 4: Implement** `DbKinds` and every row of the table above.
- [ ] **Step 5: Run** both filters, then `dotnet build` and `dotnet test`. Expected: PASS, and the Step 1 characterization tests still PASS unchanged.
- [ ] **Step 6: Commit** `refactor(kinds): add DbKind.DynamoDb and make every kind switch exhaustive`. The body lists the switches found beyond the spec's table (the spec asks the builder to report them): `SqlHighlighter.cs:74`, `SqlLiterals.cs:35,43,67,108`, `EditPlanner.cs:205`, `KeyResolver.cs:60`, `TableDataLoader.cs:145`, `PlanCapture.cs:215`, `QueryPlan.cs:205,213`, `ScriptParameters.cs:54`, `SqlCompletion.cs:543`, `SqlCompletion.Routines.cs:18`, `SqlCompletionVocabulary.cs:118,126,134`, `ClaudeRedactor.cs:166`, `ScriptConnection.cs:333`, `SqlFoldingTests.cs:178`.

## Phase 1

### Task 2: Engine capabilities

**Files:**
- Create: `src/DbExplorer.Core/Model/EngineCapabilities.cs`
- Modify:
  - `src/DbExplorer.Core/Model/DbKindNames.cs`: add `ShortName`.
  - `src/DbExplorer.App/ViewModels/ConnectionDialogViewModel.cs:13-19,158,169-175`: `DefaultPorts` becomes `EngineCapabilities.For(kind).DefaultPort`.
- Test: `tests/DbExplorer.Core.Tests/EngineCapabilitiesTests.cs`

**Interfaces:**
- Consumes: `DbKinds` (T1).
- Produces:
  - `public enum EngineFamily { Relational, Document }`.
  - `public sealed record EngineCapabilities(EngineFamily Family, bool HasSqlScripts, bool HasPlans, bool HasStatistics, bool HasDiagrams, bool HasGroups, bool HasSqlExport, bool HasSchemaCompare, bool HasUpgrade, bool HasDataSearch, bool ExactCount, bool OffsetPaging, bool HasNetworkEndpoint, int? DefaultPort, bool ReadOnlyByDefault)`:
    - `bool IsDocument => Family == EngineFamily.Document`.
    - `static EngineCapabilities For(DbKind kind)`: an exhaustive switch over cached instances, `_ => throw new NotSupportedException(...)`.
    - For a relational kind a `true` flag means the feature exists. `IDbDriver` flags (`HasSchemas`, `SupportsStatistics`, `SupportsActualPlan`) still refine it.
  - `DbKindNames.ShortName(this DbKind kind)`: "PostgreSQL", "SQL Server", "SQLite", "MySQL", "DynamoDB". Exhaustive, `_ => throw`. It is the engine name inside sentences ("Not available for DynamoDB.").
- Values:
  - Every relational kind: `Relational`, scripts, plans, diagrams, groups, SQL export, schema compare, data search, exact count and offset paging all true, `ReadOnlyByDefault` false.
  - Per relational kind:

    | Kind | `HasStatistics` | `HasUpgrade` | `HasNetworkEndpoint` | `DefaultPort` |
    | --- | --- | --- | --- | --- |
    | Postgres | false | false | true | 5432 |
    | SqlServer | true | true | true | 1433 |
    | Sqlite | false | false | false | null |
    | MySql | false | false | true | 3306 |

  - `HasStatistics` and `HasUpgrade` are SQL Server only, as today (`SupportsStatistics`, `UpgradeRules.cs:31`).
  - DynamoDb: `Document`, every flag false, `DefaultPort` null, `ReadOnlyByDefault` true.

- [ ] **Step 1: Write failing tests** in `EngineCapabilitiesTests`:
  - `EveryKind_HasCapabilities`: no throw over `Enum.GetValues<DbKind>()`, and `Family == Relational` exactly when `IsRelational()`.
  - `Relational_MatchesTodaysCode`: theory over the table above, and `HasStatistics == DriverFactory.For(k).SupportsStatistics` for each relational kind.
  - `DynamoDb_IsADocumentEngine_WithNoRelationalFeature`: asserts every bool false except `ReadOnlyByDefault`, and `DefaultPort` null.
  - `ShortName_EveryKind` with the five texts.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter EngineCapabilitiesTests`. Expected: FAIL (type missing).
- [ ] **Step 3: Implement** the record, `ShortName`, and the dialog's port lookup (`PortWatermark`, `OnKindChanging`) through `EngineCapabilities.For(...).DefaultPort`. Delete `DefaultPorts`.
- [ ] **Step 4: Run** the filter, then `dotnet test` (the existing dialog port tests and `DbKindDialogTests` stay green). Expected: PASS.
- [ ] **Step 5: Commit** `feat(kinds): engine capabilities per kind`.

### Task 3: `AwsConfig` and its persistence (parallel with T4, T9)

**Files:**
- Create: `src/DbExplorer.Core/Model/AwsConfig.cs`
- Modify:
  - `src/DbExplorer.Core/Model/ConnectionConfig.cs:25`: after `Tls`, add `Aws`.
  - `src/DbExplorer.Core/Config/ConfigStore.cs:45-46`: the null check.
- Test: `tests/DbExplorer.Core.Tests/StartupJsonTests.cs`, `tests/DbExplorer.Core.Tests/ConfigStoreTests.cs`

**Interfaces:**
- Produces:
  - `public enum AwsAuthKind { Profile, AccessKeys, Local }`, persisted by name.
  - `public sealed record AwsConfig(string Region = "", AwsAuthKind Auth = AwsAuthKind.Profile, string? Profile = null, string? Endpoint = null, string? RoleArn = null)`. `Region` "" means "take the profile's region" (Profile) or "use the signing default" (Local / endpoint). `RoleArn` is kept on load and save but unused until phase 5.
  - `ConnectionConfig.Aws`: `public AwsConfig? Aws { get; init; }`, with the summary "The DynamoDB settings; null on every other kind and in old configs."
- Decisions:
  - No line in the `ConfigStore.Load` rebuild. **Decision:** `Load` rebuilds `AppConfig` only (`ConfigStore.cs:25-42`); connections pass through as deserialized, so `Aws` survives like `Ssh` and `Tls`. The spec's "copies it explicitly" does not apply.
  - The only `Load` changes are in the corrupt-entry check at `:45`:
    - `|| c.Aws is { } aws && aws.Region is null` (an explicit `"Region": null`).
    - `|| !Enum.IsDefined(c.Kind)`. The string-enum converter accepts integers, and `Display`, `EngineCapabilities.For` and `ShortName` now throw from tree bindings, so a hand-edited `"Kind": 9` must move the file aside rather than crash at start-up.
  - A `DynamoDb` connection whose `Aws` is null is **not** corrupt. Treating it so would move the whole config aside (`:57-70`). It loads, and connecting fails with a stage message (T6).
  - `SessionManager.SameTarget` compares `Aws` through record equality: a region, endpoint or profile change opens a new session. No edit needed; T5 tests it.

- [ ] **Step 1: Write failing tests.**

  `StartupJsonTests`:
  - Two `InlineData` for `Config_LoadsLikeTheReflectionSerializer`:
    - `{"Connections":[{"Id":"7d0f0b0e-0000-0000-0000-000000000002","Name":"d","Kind":"DynamoDb","Database":"eu-west-3","Aws":{}}]}`
    - the same with `"Aws":{"Region":"eu-west-3","Auth":"Local","Endpoint":"http://127.0.0.1:8000"}`.
  - `Config_IsWrittenLikeTheReflectionSerializer`: add a connection with `Aws = new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys)`.

  `ConfigStoreTests`:
  - `DynamoDbConnection_RoundTrips`: save and load.
    - `Aws` is equal, `Kind == DynamoDb`, `Database == "eu-west-3"`.
    - The file text contains `"Kind": "DynamoDb"` and `"Auth": "AccessKeys"`.
  - `OldConfigWithoutAws_LoadsWithNullAws`: a PostgreSQL connection JSON with no `Aws`.
  - `AwsWithoutRegion_LoadsAnEmptyRegion`: `"Aws":{}` gives `Region == ""` and `Auth == Profile`.
  - `AwsWithNullRegion_IsCorrupt`: `Load` throws `JsonException`.
  - `UndefinedKind_IsCorrupt`: `"Kind": 9` makes `Load` throw `JsonException`.
  - `DynamoDbWithoutAws_StillLoads`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "StartupJsonTests|ConfigStoreTests"`. Expected: FAIL (`AwsConfig` missing).
- [ ] **Step 3: Implement** the record, the property and the check.
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): persist the AWS settings of a connection`.

### Task 4: AWS settings helpers, SDK-free (parallel with T3, T9)

**Files:**
- Create: `src/DbExplorer.Core/Documents/AwsEndpoint.cs`, `AwsRegions.cs`, `AwsProfileFiles.cs` (namespace `DbExplorer.Core.Documents`)
- Test: `tests/DbExplorer.Core.Tests/AwsSettingsTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record AwsEndpointCheck(string? Url, string? Error, string? Note, string? Warning)`.
  - `public static class AwsEndpoint`:
    - `AwsEndpointCheck Check(string? text)`.
    - `const string LocalhostNote = "\"localhost\" made every first call about 2 seconds slower on Docker Desktop (IPv6); using 127.0.0.1."`.
    - `const string FormatError = "The endpoint must be a URL that starts with http:// or https://, e.g. http://127.0.0.1:8000."`.
    - `const string PlainHttpWarning = "Traffic to this endpoint is not encrypted: use https unless it is a local emulator."`.
    - `bool IsLoopback(Uri uri)`.
  - `public static class AwsRegions`:
    - `IReadOnlyList<string> All`: the commercial region codes from the AWS "Regions and Availability Zones" page at the time of writing, ordered by code. It includes `us-east-1` and `eu-west-3`. The combo stays editable for newer ones.
    - `const string LocalSigningRegion = "us-east-1"`.
  - `public sealed record AwsProfileInfo(string Name, string? Region)`.
  - `public static class AwsProfileFiles`: `IReadOnlyList<AwsProfileInfo> Read(string? configPath = null, string? credentialsPath = null)`. Null paths mean `AWS_CONFIG_FILE` / `AWS_SHARED_CREDENTIALS_FILE`, else `%USERPROFILE%\.aws\config` / `credentials`.
- Rules for `Check`:
  - Blank -> all null.
  - Trimmed text not an absolute `Uri` with scheme `http` / `https` -> `Error = FormatError`. `localhost:8000` parses with scheme `localhost`: an error.
  - Host `localhost` (any case, compared on `Uri.Host`, so `localhost.example.com` is untouched) -> host `127.0.0.1`, `Note = LocalhostNote`.
  - `Url` is `scheme://host[:port][path]` without a trailing `/`.
  - `http` with a non-loopback host -> `Warning = PlainHttpWarning`. Loopback: `127.0.0.0/8`, `::1`, `localhost`.
- Rules for `Read`:
  - Config file: `[default]` -> "default", `[profile x]` -> "x". Other sections (`[sso-session ...]`, `[services ...]`) are ignored.
  - A `region = ...` key inside a profile section sets its region.
  - Credentials file: `[x]` -> "x"; a name only in it has no region.
  - `#` and `;` comments are skipped. A missing file is empty, and I/O errors are swallowed (the drop-down is a convenience).
  - Names are distinct (ordinal), "default" first, then ordinal-ignore-case.
  - Only names and regions are ever read into the result, never keys or tokens.

- [ ] **Step 1: Write failing tests** in `AwsSettingsTests`. `Check_Endpoints` is a theory (input -> Url / Error / Note / Warning):
  - `"http://LOCALHOST:8000/"` -> `"http://127.0.0.1:8000"`, note, no warning.
  - `"http://localhost"` -> `"http://127.0.0.1"`, note.
  - `"https://localhost:4566/path/"` -> `"https://127.0.0.1:4566/path"`, note.
  - `"localhost:8000"` -> error.
  - `"ftp://x"` -> error.
  - `"  "` -> all null.
  - `"http://localhost.example.com"` -> unchanged, no note, warning.
  - `"http://[::1]:8000"` -> unchanged, no warning.
  - `"http://10.0.0.5:8000"` -> warning.
  - `"https://dynamodb.eu-west-3.amazonaws.com"` -> unchanged, nothing else.

  Other tests:
  - `Regions_HaveTheUsualOnes`: contains `us-east-1` and `eu-west-3`; distinct; sorted ordinal.
  - `ProfileFiles_ReadNamesAndRegions`: temp files.
    - Config: `[default]\nregion=us-east-1\n[profile dev-sso]\nsso_session = s\nregion = eu-west-3\n[sso-session s]\nsso_region = eu-west-3`.
    - Credentials: `[ci]\naws_access_key_id = AKIA...\naws_secret_access_key = x`.
    - Expected: `[("default","us-east-1"), ("ci", null), ("dev-sso","eu-west-3")]`. `sso_region` is not a region.
  - `ProfileFiles_MissingFiles_AreEmpty`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter AwsSettingsTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the three files (`System.Uri` and a line-based INI reader, no SDK reference).
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): endpoint, region and AWS profile helpers`.

### Task 5: Document sessions and their routing in `SessionManager`

**Files:**
- Create:
  - `src/DbExplorer.Core/Documents/IDocumentDriver.cs`, `IDocumentClient.cs`, `DocumentDriverFactory.cs`.
  - `src/DbExplorer.Core/Sessions/OpenSession.cs`, `DocumentSession.cs`.
- Modify:
  - `src/DbExplorer.Core/Sessions/Session.cs:13,39,46-57,79,117`: derive from `OpenSession`. `Config`, `MarkClosed`, `IsClosed` and the dispose flag move to the base.
  - `src/DbExplorer.Core/Sessions/SessionManager.cs`:
    - `:19-21`: new ctor parameter.
    - `:33-45`: `_open`, `_pending`, `Attempt` typed on the base.
    - `:50-58`: `Open` / `Find` stay relational.
    - `:66`: `GetOrOpenAsync` family check.
    - `:185-223`: `TestConnectionAsync` / `TestAsync` routing.
    - `:256-270`: `IsOpen`, `Detach` on the base.
    - `:312-350`: `OpenCoreAsync` split.
- Test: `tests/DbExplorer.Core.Tests/DocumentSessionManagerTests.cs`. All of `SessionManagerTests`, `SessionDisposeTests` and `ScriptRunnerSessionTests` stay unchanged and green.

**Interfaces:**
- Consumes: `EngineCapabilities` (T2), `ConnectionConfig.Aws` (T3).
- Produces (namespace `DbExplorer.Core.Documents` unless stated):
  - `public interface IDocumentDriver { DbKind Kind { get; } IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret); }`. `CreateClient` does no network and no credential resolution: that happens on the client's first call.
  - `public interface IDocumentClient : IDisposable`, with:
    - `Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct)`: every table name, all pages.
    - `Task TestAsync(CancellationToken ct)`: the cheapest call that proves credentials, region / endpoint and permission. Failures are `ConnectionStageException`.
  - `public static class DocumentDriverFactory { public static IDocumentDriver For(DbKind kind); }`: exhaustive switch, `_ => throw new NotSupportedException($"No document driver available for {kind}.")`. In this task no arm returns a driver; T6 adds `DbKind.DynamoDb`.
  - `DbExplorer.Core.Sessions.OpenSession`: `public abstract class OpenSession : IDisposable`, with:
    - `protected OpenSession(ConnectionConfig config)`.
    - `public ConnectionConfig Config { get; protected set; }`.
    - `public virtual void UpdateConfig(ConnectionConfig config)`: throws `ArgumentException` on an Id change. `Session` overrides it to keep its dedicated-connection invalidation.
    - `internal bool IsClosed`, `internal void MarkClosed()`.
    - `protected bool TryBeginDispose()`: atomic, true once.
    - `public abstract void Dispose()`.
  - `DbExplorer.Core.Sessions.DocumentSession`: `public sealed class DocumentSession : OpenSession`, with:
    - `public DocumentSession(ConnectionConfig config, IDocumentDriver driver, IDocumentClient client, IReadOnlyList<string> tables)`.
    - `IDocumentDriver Driver`.
    - `IDocumentClient Client`: throws `ObjectDisposedException` once closed.
    - `IReadOnlyList<string> Tables`, ordinal-ignore-case sorted copy.
    - `internal void ReplaceTables(IReadOnlyList<string> tables)`.
    - `Dispose` disposes the client once.
  - `SessionManager`, new and changed members:
    - Ctor: append `Func<DbKind, IDocumentDriver>? documentDrivers = null` (default `DocumentDriverFactory.For`).
    - `Task<Session> GetOrOpenAsync(ConnectionConfig c, CancellationToken ct)` (unchanged signature) throws `InvalidOperationException` for a document kind **before** registering any attempt, with the message `$"'{c.Name}' is a {c.Kind.Display()} connection: open it with GetOrOpenDocumentAsync."`.
    - `Task<DocumentSession> GetOrOpenDocumentAsync(ConnectionConfig c, CancellationToken ct)`: the symmetric refusal for a relational kind.
    - `Session? Find(Guid id)` and `IReadOnlyList<Session> Open` (relational only, unchanged types).
    - `DocumentSession? FindDocument(Guid id)`.
    - `OpenSession? FindAny(Guid id)`: either family, for the callers that only apply cosmetic config changes (`UpdateConfig`).
    - `Task RefreshDocumentTablesAsync(Guid id, CancellationToken ct)`: no-op when not open; runs `ListTablesAsync` off the caller's thread; replaces `Tables` only if the session is still the open one.
    - `TestAsync(ConnectionConfig, string?, CancellationToken)` and the static `TestConnectionAsync`: a document kind runs `Task.Run`: create the client, `await client.TestAsync(ct)`, dispose. No `ConnectionLink`, no `DriverFactory`.
- **Decision: a small common base (`OpenSession`) rather than a second manager.** The spec forbids duplicating the attempt, gate and cancellation code, and `Find` / `GetOrOpenAsync` have about 20 callers that must keep receiving `Session`.
  - `_open`, `_pending` and `Attempt.Task` become `OpenSession`-typed.
  - `GetOrOpenAsync` and `GetOrOpenDocumentAsync` are thin typed wrappers over one private `GetOrOpenCoreAsync`.
  - `OpenCoreAsync` branches on `EngineCapabilities.For(c.Kind).Family` into `OpenRelationalAsync` (today's body) or `OpenDocumentAsync`.
  - Both register through one private `TryRegister(Attempt, OpenSession)`, holding today's check at `:330-339` ("superseded or closed attempt never registers").
- `OpenDocumentAsync`:
  1. The secret is `protector.Unprotect(c.ProtectedPassword)` when it is non-empty.
  2. `client = _documentDrivers(c.Kind).CreateClient(c, secret)`, then `tables = await client.ListTablesAsync(ct)`, then `TryRegister`.
  3. The client is disposed on any failure or cancellation.
  4. No metadata cache write and no routine load. **Decision:** quick open across connections would hand a document table to `TableOpener(Session, ...)`; phase 2 adds the cache with the document tab.

- [ ] **Step 1: Write failing tests** in `DocumentSessionManagerTests`.

  The fakes are a `FakeDocumentDriver` and a `FakeDocumentClient`:
  - The driver counts `CreateClient` calls and records the secret.
  - The client holds a `TaskCompletionSource` gate for `ListTablesAsync`, a disposed flag, and a `TestAsync` that records being called.
  - Config: `Kind = DynamoDb`, `Database = "eu-west-3"`, `Aws = new AwsConfig("eu-west-3")`, `ProtectedPassword = "s"` (the `PlainProtector` returns it).

  Tests:
  - `GetOrOpenDocument_ListsTables_AndRegisters`: `Tables == ["customers", "orders"]` from `["orders", "customers"]`; `FindDocument` returns it; `Find` returns null; the secret reached the driver; no file in the metadata cache folder.
  - `GetOrOpen_DocumentConnection_Throws_AndRegistersNothing`: `InvalidOperationException` containing "GetOrOpenDocumentAsync"; `CreateClient` count 0.
  - `GetOrOpenDocument_RelationalConnection_Throws`.
  - `GetOrOpenDocument_SecondCall_ReturnsTheSameSession`.
  - `GetOrOpenDocument_ConcurrentCalls_ShareOneAttempt`: `CreateClient` count 1.
  - `GetOrOpenDocument_RegionChanged_ReplacesTheSession`: the old client is disposed.
  - `Close_DuringDocumentOpen_NeverRegisters_AndDisposesTheClient`: release the gate after `Close`; `FindDocument` null; the client is disposed.
  - `GetOrOpenDocument_ConfigEditedDuringOpen_OldAttemptIsDiscarded`: modelled on `GetOrOpen_ConfigEditedDuringOpen_NewSettingsWinAndOldAttemptIsDiscarded`.
  - `ListTablesFails_PropagatesAndNextCallRetries`.
  - `Close_DisposesTheDocumentClient` and `CloseInBackground_DisposesIt`.
  - `RefreshDocumentTables_ReplacesTheList`, and `RefreshDocumentTables_AfterClose_DoesNotResurrect`.
  - `FindAny_ReturnsBothFamilies`, and `UpdateConfig_ReadOnly_ReachesTheDocumentSession`.
  - `TestAsync_DocumentKind_UsesTheDocumentDriver_NotDriverFactory`: through the instance and the static method. The static uses `DocumentDriverFactory`, so assert `NotSupportedException` until T6. T6 changes this assertion.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter DocumentSessionManagerTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** the files and the `SessionManager` changes above.
- [ ] **Step 4: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "DocumentSessionManagerTests|SessionManagerTests|SessionDisposeTests|ScriptRunnerSessionTests"`, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): document sessions share the session manager's lifecycle`.

### Task 6: The DynamoDB driver, lazy SDK client and credentials, start-up guards

**Files:**
- Modify:
  - `src/DbExplorer.Core/DbExplorer.Core.csproj`: add `AWSSDK.DynamoDBv2` 4.1.0.4, `AWSSDK.SSO` 4.1.0.4, `AWSSDK.SSOOIDC` 4.1.0.4.
  - `src/DbExplorer.Core/Sessions/ConnectionStageException.cs:7-29,39-48`: three stages and their labels.
  - `src/DbExplorer.Core/Documents/DocumentDriverFactory.cs`: the `DbKind.DynamoDb` arm, a `static readonly DynamoDbDriver` field.
  - `scripts/measure-startup.ps1`:
    - `:134`: `$heavy` gains `|AWSSDK\.`.
    - `:99-107`: a ninth synthetic connection with `Kind = 'DynamoDb'`, `Database = 'eu-west-3'`, `Aws = @{ Region = 'eu-west-3'; Auth = 'Local'; Endpoint = 'http://127.0.0.1:8000' }`.
  - `docs/development.md`:
    - `:125`: AWS SDK in the list of provider assemblies not loaded at start-up.
    - `:136-138`: the trace check also covers AWS SDK.
    - The integration section after `:53`: `DBX_DYNAMODB`, the docker command, use `127.0.0.1`, and the Local differences from the spike (case-insensitive table names, ignored throughput, `ExecuteStatement` `Limit` honoured by 3.3.2).
- Create:
  - `src/DbExplorer.Core/Documents/DynamoDbDriver.cs`: namespace `DbExplorer.Core.Documents`, no SDK type anywhere in it.
  - `src/DbExplorer.Core/Documents/DynamoDb/DynamoDbClient.cs`, `AwsCredentialSource.cs`, `DynamoDbErrors.cs`: namespace `DbExplorer.Core.Documents.DynamoDb`, all `internal`.
- Test:
  - Create `tests/DbExplorer.Core.Tests/DynamoDbCredentialTests.cs`, `DynamoDbErrorsTests.cs`, `DynamoDbIntegrationTests.cs`.
  - Create `tests/DbExplorer.App.Tests/AwsSdkIsolationTests.cs`, `StartupAssembliesTests.cs`.
  - Change `DocumentSessionManagerTests.TestAsync_DocumentKind_...` static case to reach the DynamoDB driver: a Local config on a closed port gives `ConnectionStageException` with `Stage == AwsEndpoint`.

**Interfaces:**
- Consumes: T4 (`AwsEndpoint`, `AwsRegions.LocalSigningRegion`), T5 (`IDocumentDriver`, `IDocumentClient`, `DocumentDriverFactory`).
- Produces:
  - `ConnectionStage.AwsCredentials`, `AwsEndpoint`, `AwsPermission`, with labels "AWS credentials", "AWS region or endpoint", "AWS permission". The message reads `"{label}: {detail}"`, as for SSH.
  - `public sealed class DynamoDbDriver : IDocumentDriver`, with `Kind => DbKind.DynamoDb` and `CreateClient(config, secret) => new DynamoDbClient(config, secret)`.
  - `internal sealed class DynamoDbClient : IDocumentClient`:
    - The ctor stores the config and secret only.
    - A private `EnsureClientAsync(ct)` builds, once, the resolved `AWSCredentials` (held for the session's life) and the `AmazonDynamoDBClient`. Concurrent first calls share one build (a `Lazy<Task<...>>` or a `SemaphoreSlim`).
    - `ListTablesAsync` pages with `ExclusiveStartTableName` = the last `LastEvaluatedTableName`, `Limit = pageSize` (ctor default 100, internal ctor overload for tests).
    - `TestAsync` is `ListTables` with `Limit = 1`.
    - Every SDK exception is mapped by `DynamoDbErrors.Classify`. `OperationCanceledException` from `ct` passes through.
    - `internal static Task<IReadOnlyList<string>> ListAllAsync(Func<string?, CancellationToken, Task<(IReadOnlyList<string>? Names, string? Last)>> page, CancellationToken ct)` is the pure paging loop. A null `Names` (SDK v4 leaves collections null) is an empty page.
  - `internal static class AwsCredentialSource`:
    - `(AWSCredentials Credentials, string Region) Resolve(ConnectionConfig c, string? secret, CredentialProfileStoreChain? profiles = null)`.
    - `AmazonDynamoDBConfig ClientConfig(AwsConfig aws, string region)`: `ServiceURL = AwsEndpoint.Check(aws.Endpoint).Url` and `AuthenticationRegion = region` when an endpoint is set, else `RegionEndpoint = RegionEndpoint.GetBySystemName(region)`. Always `Timeout = 15 s` and `MaxErrorRetry = 2`. **Decision:** the SDK defaults (about 100 s, with retries) would leave a black-holed endpoint on "Connecting…" far longer than the 15 s of the relational drivers.
    - `Resolve` never touches the network. The first `GetCredentialsAsync()` runs in `EnsureClientAsync`, so its failure is classified at the credentials stage.
  - `internal static class DynamoDbErrors`:
    - `ConnectionStageException Classify(Exception e, AwsConfig aws)`.
    - `string SsoSignInExpired(string profile)` returns `$"Your AWS sign-in has expired. Run \"aws sso login --profile {profile}\" in a terminal, then retry."`.
- `Resolve` rules (every failure is a `ConnectionStageException`):

  | Case | Result |
  | --- | --- |
  | `Aws` null | `AwsCredentials`, "The DynamoDB settings are missing: edit the connection." |
  | `Local` | `BasicAWSCredentials("local", "local")`. Endpoint required, else `AwsEndpoint`, "A local emulator needs an endpoint, e.g. http://127.0.0.1:8000.". Region `aws.Region` or `AwsRegions.LocalSigningRegion` |
  | `AccessKeys` | `BasicAWSCredentials(c.User, secret)`. Both required, else `AwsCredentials`, "Access keys need an access key ID and a secret access key." |
  | `Profile`, no profile name | `AwsCredentials`, "Choose an AWS profile." |
  | `Profile`, name unknown to `profiles.TryGetProfile` | `AwsCredentials`, `$"The AWS profile \"{name}\" was not found in your AWS config files."` |
  | `Profile`, credential lookup | `TryGetAWSCredentials` inside `try`, since it **throws** `InvalidOperationException` for a missing assembly (spike) |
  | Missing assembly `AWSSDK.SecurityToken` | `$"The AWS profile \"{name}\" assumes a role (role_arn), which dbExplorer does not support yet."` |
  | Missing assembly `AWSSDK.Signin` | `$"The AWS profile \"{name}\" uses console sign-in (aws login), which dbExplorer does not support yet."` |
  | Any other `InvalidOperationException` | `AwsCredentials` with its message |
  | Profile region | `aws.Region`, else `profile.Region?.SystemName`, else `AwsEndpoint` `$"No AWS region: choose one in the connection settings (the profile \"{name}\" has none)."`. `sso_region` is not the DynamoDB region |

- `Classify` rules:

  | Error | Stage and text |
  | --- | --- |
  | `AmazonServiceException.ErrorCode` in {`UnrecognizedClientException`, `InvalidSignatureException`, `ExpiredTokenException`, `IncompleteSignature`, `MissingAuthenticationToken`, `InvalidClientTokenId`} | `AwsCredentials`, `$"AWS refused the credentials ({code}): check the access keys or sign in again."` |
  | `AccessDeniedException` | `AwsPermission`, "These credentials lack the permission dynamodb:ListTables." |
  | Message containing "SSO Token" (the generic `AmazonClientException` "No valid SSO Token could be found.", missing or expired) | `AwsCredentials`, `SsoSignInExpired(profile)` |
  | `HttpRequestException`, `SocketException`, a timeout not from `ct`, or a message containing "No RegionEndpoint or ServiceURL" | `AwsEndpoint`, `$"Cannot reach DynamoDB at {endpoint or region}: {root message}"` |
  | Anything else | `new ConnectionStageException(ConnectionStage.Database, e.Message, e)`. Never `ConnectionStageException.Database(e)`, which matches Npgsql and SqlClient |

- **Decision: SecurityToken is not shipped in phase 1.** Assume-role is phase 5, and a `role_arn` profile gets the clear message above. **Decision: the SSO message is the spec's sentence**, with the spec's backticks rendered as double quotes, and covers the missing-token case the spike verified as well as the expired one it did not.

- [ ] **Step 1: Write failing tests.**

  `DynamoDbCredentialTests` (collection `AwsEnvironment`, not parallel). Every test points both `AWS_CONFIG_FILE` and `AWS_SHARED_CREDENTIALS_FILE` at temp files and restores them afterwards. `new CredentialProfileStoreChain(path)` only redirects the credentials file, and the developer's real `~/.aws/config` must never be read by a test.
  - `Resolve_Local_UsesDummyKeys` (`GetCredentials().AccessKey == "local"`).
  - `Resolve_Local_EmptyRegion_SignsWithUsEast1`.
  - `Resolve_Local_WithoutEndpoint_FailsAtTheEndpointStage`.
  - `Resolve_AccessKeys_UsesUserAndSecret`, and `Resolve_AccessKeys_Missing_SaysWhat`.
  - `Resolve_Profile_ReadsTheNamedProfile_NotTheDefaultChain`:
    - A temp credentials file holds `[a]` with key `AKIAFILE`, and `region = eu-west-3` sits in the temp config file; pass `new CredentialProfileStoreChain(file)`.
    - Meanwhile `AWS_ACCESS_KEY_ID=AKIAENV` and `AWS_PROFILE=other` are set.
    - Expected key: `AKIAFILE`.
  - `Resolve_UnknownProfile_SaysSo`.
  - `Resolve_NoProfileName_AsksForOne`.
  - `Resolve_ProfileWithoutRegion_AndNoRegionField_FailsAtTheEndpointStage_WithoutAClient`.
  - `Resolve_ProfileNeedingAnUnshippedAssembly_SaysWhich`: a temp config with `role_arn` and `source_profile`. Expect the role message, or, if the SDK resolves lazily, assert it from `Classify` of the `InvalidOperationException` text "Assembly AWSSDK.SecurityToken could not be found".
  - `ClientConfig_SetsTheRegion` (`RegionEndpoint.SystemName == "eu-west-3"`, `ServiceURL` null, `Timeout == TimeSpan.FromSeconds(15)`, `MaxErrorRetry == 2`).
  - `ClientConfig_WithEndpoint_SetsServiceUrlAndSigningRegion`: `ServiceURL` starts with `http://127.0.0.1:8000`, `AuthenticationRegion == "us-east-1"`. The input is `http://localhost:8000`, so normalisation is applied.
  - `SsoPackages_AreShippedWithCore`: `Type.GetType("Amazon.SSO.AmazonSSOClient, AWSSDK.SSO")` and `Type.GetType("Amazon.SSOOIDC.AmazonSSOOIDCClient, AWSSDK.SSOOIDC")` are not null.

  `DynamoDbErrorsTests`:
  - `Errors_Classify`: a theory over each row of the `Classify` table, built with `new AmazonDynamoDBException("m") { ErrorCode = code }`, `new AmazonClientException("No valid SSO Token could be found.")` with profile `dev-sso`, and `new HttpRequestException("refused")`.
    - The SSO case asserts the exact text: `AWS credentials: Your AWS sign-in has expired. Run "aws sso login --profile dev-sso" in a terminal, then retry.`
  - `ListAllAsync_FollowsTheCursor_AndTreatsNullPagesAsEmpty`: three fake pages `(["a"], "a")`, `(null, "a2")`, `(["b"], null)` -> `["a", "b"]`; the cursor passed is `null`, `"a"`, `"a2"`.
  - `ListAllAsync_Cancelled_Stops`.

  `DynamoDbIntegrationTests` (`[SkippableFact]`, `Skip.If(DBX_DYNAMODB unset)`):
  - Creates three tables `dbx_{guid8}_a|b|c` with a raw SDK client and deletes them in `DisposeAsync`.
  - `ListTables_SeesTheNewTables_AcrossPages`: a client with `pageSize: 1`.
  - `Test_Succeeds`.
  - `WrongPort_FailsAtTheEndpointStage`: `http://127.0.0.1:1`.

  App `AwsSdkIsolationTests.NoTypeOutsideTheDynamoDbNamespace_MentionsAnAwsSdkType`:
  - Scope: every type of the `DbExplorer.Core` and `DbExplorer` assemblies whose namespace is not `DbExplorer.Core.Documents.DynamoDb`, including compiler-generated nested types except those nested in that namespace's types.
  - Checked, declared only, public and non-public: base type, interfaces, field types, property types, constructor parameters, method parameters and return types.
  - Generic arguments and element types are unwrapped. None may come from an assembly whose name starts with `AWSSDK.`.
  - A control assertion proves the walker works: `DynamoDbClient` is found to mention one.

  App `StartupAssembliesTests.FirstFrame_LoadsNoAwsSdk_WithADynamoDbConnectionInTheConfig`:
  - Write `config.json` in a temp dir with one DynamoDB connection (Local, endpoint `http://127.0.0.1:1`) and one SQLite connection. The app has no single-instance lock (no mutex or pipe in `Program.cs` / `App.axaml.cs`, checked), so a dbExplorer the developer already has open does not interfere.
  - Start `Path.Combine(AppContext.BaseDirectory, "DbExplorer.exe")` with `--data-dir <dir> --dbeaver-dir <dir>\dbeaver --no-update-check` and env `DBEXPLORER_STARTUP_TRACE=<dir>\trace.txt`. It opens a real window: Windows only, returns early elsewhere.
  - Poll up to 60 s for a trace line starting `assemblies@interactive`, then kill the process tree.
  - Assert the `assemblies@first-frame` and `assemblies@interactive` lines contain `Avalonia.Base` and no name starting with `AWSSDK.`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "DynamoDbCredentialTests|DynamoDbErrorsTests|DynamoDbIntegrationTests"` and `dotnet test tests/DbExplorer.App.Tests --filter "AwsSdkIsolationTests|StartupAssembliesTests"`. Expected: FAIL to compile (SDK packages and types missing).
- [ ] **Step 3: Implement** the packages, stages, driver, client, credential source, error mapping and factory arm; the `measure-startup.ps1` and `docs/development.md` edits above.
- [ ] **Step 4: Run** the two filters, then `dotnet build` and `dotnet test`. Expected: PASS (integration skipped without `DBX_DYNAMODB`). Then `pwsh scripts/measure-startup.ps1 -Runs 5`. Expected: no heavy-assembly failure, and medians within the noise of a run on the previous commit (about ±25 ms, spike).
- [ ] **Step 5: Commit** `feat(dynamodb): DynamoDB driver with explicit AWS credentials and a lazy SDK client`.

### Task 7: The navigator shows a DynamoDB connection's tables, and relational commands refuse it

**Files:**
- Create: `src/DbExplorer.App/ViewModels/DocumentNodes.cs`
- Modify:
  - `src/DbExplorer.App/ViewModels/TreeNodes.cs:123-177`: `Capabilities`, tips, `Target`.
  - `src/DbExplorer.App/ViewModels/ConnectionTreeViewModel.cs`:
    - `:190-202`: `EnsureConnectedAsync`.
    - `:511`: `AddToGroup`.
    - `:537-579`: `ConnectAsync`.
    - `:826-840`: `NewScriptOn`, `PickTableOn`.
    - `:1132`: `RefreshAsync`.
    - New `ApplyDocumentTables` near `ApplySchema` `:309`.
  - `src/DbExplorer.App/ViewModels/ConnectionTreeViewModel.Diagrams.cs:14`: `ShowDiagram`.
  - `src/DbExplorer.App/ViewModels/MainViewModel.cs:283`: `NewScript`.
  - `src/DbExplorer.App/ViewModels/GroupEditorViewModel.cs:231`: candidates.
  - `src/DbExplorer.App/Views/MainWindow.axaml:436-475`: connection context menu and two `TreeDataTemplate`s.
  - `src/DbExplorer.App/Views/EngineIcon.cs`: icon by family.
  - `src/DbExplorer.App/Styles/Icons.axaml`: `IconDocumentDb`, 24x24 Material-style, monochrome.
  - `tools/UiShots/ObjectScenes.cs` and `Program.cs`: scene `navigator-dynamodb`.
  - `docs/ui/README.md`: Navigator paragraph and scene list.
- Test:
  - Create `tests/DbExplorer.App.Tests/DynamoDbTreeTests.cs`.
  - Add `FakeDocumentDriver` / `FakeDocumentClient` to `tests/DbExplorer.App.Tests/TestSupport.cs`, plus a `TreeFixture` constructor overload taking `Func<DbKind, IDocumentDriver>`.

**Interfaces:**
- Consumes: T2 `EngineCapabilities`, `ShortName`; T3 `Aws`; T5 `GetOrOpenDocumentAsync`, `FindDocument`, `RefreshDocumentTablesAsync`, `DocumentSession`.
- Produces:
  - `ConnectionNodeViewModel` gains:
    - `EngineCapabilities Capabilities => EngineCapabilities.For(Config.Kind)`, raised with `Config`.
    - `string? NoScriptsTip`, `string? NoGroupsTip` (`$"Not available for {Config.Kind.ShortName()}."`) and `string? NoDiagramTip` (`$"No foreign keys in {Config.Kind.ShortName()}."`). Each is null when its capability (`HasSqlScripts`, `HasGroups`, `HasDiagrams`) is true, so a relational node shows no tooltip on an enabled item.
    - `Target` for a document connection: `Aws?.Endpoint` if set, else `Aws?.Region`, followed by `" · profile {Profile}"` (Profile), `" · {User}"` (AccessKeys) or nothing (Local). The tooltip reads e.g. `Amazon DynamoDB · eu-west-3 · profile dev-sso`.
  - `public sealed class DocumentTablesNodeViewModel : TreeNodeViewModel`: `Title` "Tables", `int TableCount`, lazy children.
  - `public sealed class DocumentTableNodeViewModel(DocumentSession session, string name) : TreeNodeViewModel`: `Session`, `Name`, `Title => Name`, no children in phase 1.
  - `public static void ConnectionTreeViewModel.ApplyDocumentTables(ConnectionNodeViewModel node, DocumentSession session)`:
    - One `DocumentTablesNodeViewModel` child whose children (created on first expansion) are the table nodes, in `session.Tables` order.
    - The node is expanded when `Tables.Count <= AutoExpandLimit`.
- Behaviour:
  - `ConnectAsync` branches on `node.Config` capabilities. A document connection calls `GetOrOpenDocumentAsync`, then `ApplyDocumentTables`, with status `$"Connected to {name}: {n} {(n == 1 ? "table" : "tables")}."`. No routine load. Errors and cancellation are handled as today.
  - `RefreshAsync` on a document node calls `RefreshDocumentTablesAsync`, then re-applies the tables.
  - Disconnect is unchanged: `CloseInBackground` works on `OpenSession`.
  - Cosmetic config changes reach an open document session. At `ConnectionTreeViewModel.cs:424` (edit: name, folder, read-only, environment), at the read-only toggle, and in `ConnectAsync`'s catch-up after the open (`:557-558`), use `_sessions.FindAny(id)?.UpdateConfig(...)`. Phases 3-4 read the read-only flag from the session.
  - Refusals give the status info of the matching tip (`NoScriptsTip`, `NoDiagramTip` for the diagram, `NoGroupsTip` for groups) and return without acting:
    - `EnsureConnectedAsync` returns null, which covers the table picker, search, compare, group runs and the palette entries that go through it.
    - `NewScriptOn`, and `MainViewModel.NewScript` when `ScriptTarget()` is a document connection: no tab is added.
    - `PickTableOn`.
    - `ShowDiagram` on a connection node.
    - `AddToGroup(ConnectionConfig, group)` returns false. This covers the menu and the drag onto a group (`MainWindow.axaml.cs:667`).
  - `GroupEditorViewModel` candidates exclude connections whose `HasGroups` is false.
  - In the context menu:
    - "New SQL script" and "Go to table…" bind `IsEnabled` to `Capabilities.HasSqlScripts`, "ER diagram" to `Capabilities.HasDiagrams`, "Add to group…" to `Capabilities.HasGroups`.
    - Each gets `ToolTip.Tip` bound to its tip (`NoScriptsTip`, `NoDiagramTip`, `NoGroupsTip`) and `ToolTip.ShowOnDisabled="True"`.
    - Refresh keeps working (it relists the tables).
  - New `TreeDataTemplate`s:
    - `DocumentTablesNodeViewModel`: `IconTable`, "Tables", count via `Icons.CountInParens` as on the Groups section.
    - `DocumentTableNodeViewModel`: `IconTable` and the name.
    - Double-click or Enter on a document table does nothing in phase 1; the template has no command.
  - `EngineIcon` uses `IconDocumentDb` when `Kind` is a document kind (through `EngineCapabilities`), else `IconDatabase`. Re-bind on `KindProperty` change.
  - Not reachable in phase 1, so not changed: `TabViewModel.cs:119`, `QuickOpenScope.cs:47`, `ProductionGuard.cs:10`, `GroupEditorDialog.axaml.cs:25` (targets of tabs, quick open, production writes, group members). Phase 2 revisits them with the document tab.

- [ ] **Step 1: Write failing tests** in `DynamoDbTreeTests`. The fixture's fake driver returns `["orders", "customers"]`. The connection is `Orders (AWS)`, `Kind = DynamoDb`, `Database = "eu-west-3"`, `Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso")`.
  - `Connect_DocumentConnection_ShowsTablesNodeWithCount`:
    - `node.State == Connected`.
    - One child of type `DocumentTablesNodeViewModel` with `Title == "Tables"` and `TableCount == 2`.
    - Once expanded, the titles are `["customers", "orders"]`.
    - Status `"Connected to Orders (AWS): 2 tables."`.
  - `Connect_DocumentConnection_LoadsNoRoutines_AndWritesNoMetadataCache`: the cache folder holds nothing for the id.
  - `Refresh_DocumentConnection_RelistsTables`: the fake now returns three, so `TableCount == 3`.
  - `Disconnect_DocumentConnection_DisposesTheClient`.
  - `ConnectFailure_ShowsTheStageMessage`: the fake throws `new ConnectionStageException(ConnectionStage.AwsCredentials, "Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry.")`. Assert `node.State == Failed` and that `ErrorMessage` contains `aws sso login --profile dev-sso`.
  - `RelationalEntryPoints_OnADocumentConnection_Refuse`, a theory, each expecting status `"Not available for DynamoDB."` (the diagram: `"No foreign keys in DynamoDB."`):
    - `Tree.NewScriptOn(node)` and `Main.NewScript()` with the node selected: `Tabs.Count` unchanged.
    - `Tree.PickTableOn(node)` / `Main.ShowTablePickerAsync()`: no picker open.
    - `Tree.ShowDiagram(node)`: `DiagramOpener` not invoked.
    - `Tree.AddToGroup(config, group)`: false, and the group is unchanged.
    - `Tree.EnsureConnectedAsync(config)`: null.
  - `Tooltip_DocumentConnection_ShowsRegionAndProfile`: contains `"Amazon DynamoDB · eu-west-3 · profile dev-sso"`. With `Endpoint = "http://127.0.0.1:8000"` and Local it contains `"Amazon DynamoDB · http://127.0.0.1:8000"`.
  - `ContextMenuFlags_FollowCapabilities`:
    - Document node: `HasSqlScripts`, `HasDiagrams` and `HasGroups` false; tips `"Not available for DynamoDB."` / `"No foreign keys in DynamoDB."`.
    - SQLite node: the flags true and all three tips null.
  - `ReadOnlyToggle_OnAConnectedDocumentNode_ReachesTheSession`: `ToggleReadOnlyCommand` then `Sessions.FindDocument(id)!.Config.ReadOnly` follows; same after an edit that only renames.
  - `GroupEditor_DoesNotOfferDocumentConnections`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter DynamoDbTreeTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** the behaviour above, the templates, the icon, and the UiShots scene `navigator-dynamodb`:
  - Add a DynamoDB connection to `d.Tree.Config.Connections`, then `d.Tree.Rebuild()`.
  - Call `ApplyDocumentTables` with `new DocumentSession(config, fakeDriver, fakeClient, ["customers", "invoices", "orders"])`.
  - Expand the Tables node.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS. Then `dotnet run --project tools/UiShots -- <tmp> navigator-dynamodb light` and `dark`. Open both PNGs and check icon, count, tooltips, and the dimmed menu items with tooltip. Copy them to `docs/ui/after/`.
- [ ] **Step 5: Commit** `feat(dynamodb): list the tables of a DynamoDB connection in the navigator`.

### Task 8: The connection dialog for Amazon DynamoDB (makes the engine selectable)

**Files:**
- Create: `src/DbExplorer.App/ViewModels/ConnectionDialogViewModel.Aws.cs`
- Modify:
  - `src/DbExplorer.App/ViewModels/ConnectionDialogViewModel.cs`:
    - `:33-61`: ctor and loading `Aws`.
    - `:63`: `Kinds`.
    - `:118`: `ReadOnly` default.
    - `:151-155`: `IsNetwork` through `Capabilities.HasNetworkEndpoint`.
    - `:210-218`: Host / Database / Port problems.
    - `:240-242`: `ConnectionProblem`.
    - `:315-344`: secret and `BuildConfig`.
  - `src/DbExplorer.App/ViewModels/ConnectionDialogViewModel.Auth.cs:64-65,87-96,103-106`: `ShowUser` / `ShowPassword`, labels, `FollowKindWithAuth` only for a relational kind.
  - `src/DbExplorer.App/Views/ConnectionDialog.axaml`: an AWS section next to the Host / Database rows `:138-166`, hidden for other kinds.
  - `tools/UiShots/AuthScenes.cs` and `Program.cs`: scene `connection-dialog-dynamodb`.
  - `docs/ui/README.md`: scene list.
- Test:
  - Create `tests/DbExplorer.App.Tests/DynamoDbConnectionDialogTests.cs`.
  - Modify `tests/DbExplorer.App.Tests/DialogViewTests.cs`.

**Interfaces:**
- Consumes: T2, T3, T4 (`AwsEndpoint`, `AwsRegions`, `AwsProfileFiles`, `AwsProfileInfo`), T5 / T6 (`SessionManager.TestAsync` routes a document kind).
- Produces, on `ConnectionDialogViewModel`:
  - Ctor: append `Func<IReadOnlyList<AwsProfileInfo>>? awsProfiles = null` (default `() => AwsProfileFiles.Read()`). It is read once, lazily, the first time the kind is a document kind. Tests and UiShots pass a fake, so no real profile name reaches `docs/ui/after/`.
  - `Kinds`:
    - New: `[Postgres, SqlServer, MySql, Sqlite, DynamoDb]`.
    - Edit: only the kinds whose `EngineCapabilities.Family` equals the existing connection's. **Decision:** no cross-family edit: saved relational tabs would be restored on a document connection, and `Aws` would be lost the other way.
  - `bool IsDocument`; `IsNetwork => Capabilities.HasNetworkEndpoint`.
  - `IReadOnlyList<string> AwsRegionChoices => AwsRegions.All`; `[ObservableProperty] string _awsRegion = ""`, an editable combo with label "_Region".
  - `public sealed record AwsAuthOption(AwsAuthKind Kind, string Label, string Hint)`; `AwsAuthOptions`, label "_Credentials":
    - "AWS profile": "A profile of your AWS config files (aws configure, aws sso login)."
    - "Access keys": "An access key ID and its secret, stored encrypted for your Windows account."
    - "Local emulator": "DynamoDB Local or LocalStack: dummy credentials, the endpoint is required."
  - `[ObservableProperty] AwsAuthKind _awsAuth = AwsAuthKind.Profile`.
  - `IReadOnlyList<string> AwsProfileNames`; `[ObservableProperty] string? _awsProfile`, label "_Profile". Picking a profile fills an empty Region with its region.
  - `[ObservableProperty] string _awsEndpointText = ""` (named `AwsEndpointText` so it does not hide the `AwsEndpoint` class), in an "Advanced" fold (`ToggleButton.fold`), open when the source is Local or the endpoint is not empty. Placeholder `http://127.0.0.1:8000`.
  - `string? AwsEndpointNote`, `string? AwsEndpointWarning`: from `AwsEndpoint.Check`, live.
  - `bool ShowAwsProfile`, `bool ShowAwsKeys`, `bool ShowAwsAdvanced`.
  - Errors `AwsRegionError`, `AwsProfileError`, `AwsEndpointError`, with `HasConnectionFieldError` extended.
  - `ShowUser` / `ShowPassword` are also true for `IsDocument && AwsAuth == AccessKeys`, with labels "Access key _ID" / "_Secret access key". The existing `User` / `Password` / saved-secret logic is reused.
  - Role ARN is **not** shown. **Decision:** assume-role is phase 5, and a field that does nothing would mislead. `RoleArn` of an edited connection is carried through unchanged.
- Validation (exact texts):
  - Region: "Region is required." when empty and the endpoint is empty, except a Profile source whose chosen profile has a region (`AwsProfileInfo.Region`).
  - Profile: "Choose an AWS profile."
  - Access key ID: "Access key ID is required."
  - Secret: "Secret access key is required." (none typed and none saved).
  - Local without an endpoint: "The local emulator needs an endpoint, e.g. http://127.0.0.1:8000."
  - Endpoint: `AwsEndpoint.FormatError`.
  - Host, Port and Database problems are skipped for a document kind.
- `BuildConfig` for a document kind:
  - `Host` null, `Port` null, `Database = AwsRegion.Trim()`, `Encrypt` / `TrustServerCertificate` false, `Auth = AuthMode.Password`, `Ssh` null, `Tls` null.
  - `User`: the trimmed key id for AccessKeys, else null.
  - `ProtectedPassword`: AccessKeys only, same rules as today.
  - `Aws = new AwsConfig(AwsRegion.Trim(), AwsAuth, AwsAuth == Profile ? AwsProfile : null, AwsEndpoint.Check(AwsEndpointText).Url, _existing?.Aws?.RoleArn)`.
- Read-only default: on a **new** connection, while the user has not touched the check box, `ReadOnly = Capabilities.ReadOnlyByDefault` follows the kind. An edit never changes it.
- The test path is unchanged (`_test(config, plain, ct)`). The success text stays "Connection succeeded in N ms." Failures show `ErrorText.Describe(e)`, i.e. the stage message and the SDK's own text.

- [ ] **Step 1: Write failing tests** in `DynamoDbConnectionDialogTests`. The fake profiles are `[("default", "us-east-1"), ("dev-sso", "eu-west-3"), ("no-region", null)]`.
  - `NewDialog_OffersDynamoDb_Last`.
  - `Edit_OffersOnlyKindsOfTheSameFamily`: a PostgreSQL connection gets no DynamoDb; a DynamoDB connection gets `[DynamoDb]`.
  - `FieldsPerSource`: for `Kind = DynamoDb`, `IsNetwork`, `ShowSsh`, `ShowTls` and `IsSqlServer` are false, and `PortWatermark` is `""`. Then per source:
    - Profile: `ShowAwsProfile` true, `ShowUser` and `ShowPassword` false.
    - AccessKeys: `ShowUser` and `ShowPassword` true, labels "Access key _ID" / "_Secret access key".
    - Local: `ShowAwsAdvanced` true.
  - `ReadOnly_IsOnByDefault_ForANewDynamoDbConnection`:
    - Kind DynamoDb gives true; back to Postgres gives false.
    - After the user unticks it on DynamoDb, switching away and back keeps false.
    - Editing an existing DynamoDB connection saved with `ReadOnly = false` keeps false.
  - `Region_IsRequired_UnlessAnEndpointIsSet`:
    - Empty region + profile `no-region`: `TryConfirm` false, `AwsRegionError == "Region is required."`.
    - Empty region + profile `dev-sso`: true.
    - Empty region + endpoint `http://127.0.0.1:8000`: true.
  - `PickingAProfile_FillsAnEmptyRegion` (`eu-west-3`), and does not overwrite a typed one.
  - `RequiredFieldsPerSource`: the exact texts above.
  - `Endpoint_IsNormalisedOnSave_WithTheNote`: `http://localhost:8000` gives `AwsEndpointNote == AwsEndpoint.LocalhostNote` and `Result.Aws.Endpoint == "http://127.0.0.1:8000"`. `http://10.0.0.5:8000` gives `AwsEndpointWarning == AwsEndpoint.PlainHttpWarning`.
  - `AccessKeys_RoundTrip`: `Result.User == "AKIAEXAMPLE"` and `Unprotect(Result.ProtectedPassword) == "secret"`. Before that, Test passes the secret to the delegate (`plain == "secret"`) with a config of `Kind == DynamoDb`.
  - `ProfileAndLocal_StoreNoUserNorSecret`: a typed `User` / `Password` from a previous AccessKeys choice are not saved.
  - `Result_HoldsTheRegionInDatabase_AndNoHostPortSshTls`, and `Auth == AuthMode.Password`.
  - `Edit_KeepsRoleArn`.
  - `TestFailure_ShowsTheStageMessage`: the delegate throws the T7 SSO `ConnectionStageException`; `TestMessage` contains `aws sso login --profile dev-sso`.

  In `DialogViewTests`, `[AvaloniaFact] ConnectionDialog_DynamoDb_ShowsRegionAndCredentials_NotHost`: the Region combo and Credentials combo are visible; `#HostBox` and the SSH section are not.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter "DynamoDbConnectionDialogTests|DialogViewTests|ConnectionDialogViewModelTests|ConnectionAuthDialogTests|ConnectionTlsDialogTests|MySqlConnectionTests|DbKindDialogTests"`. Expected: the new tests FAIL, the rest PASS.
- [ ] **Step 3: Implement** the view model, the view (Dbx tokens; labels with access keys; inline `TextBlock.fielderror`, `TextBlock.optdesc` for the note, `fieldwarn` for the warning), and the UiShots scene `connection-dialog-dynamodb`: profile source with the fake profiles, region `eu-west-3`, and the Advanced fold open with `http://localhost:8000` typed so the note shows.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS. Then `dotnet run --project tools/UiShots -- <tmp> connection-dialog-dynamodb,connection-dialog light` and `dark`. Check the engine strip still fits with five cards, one accent button (Save), the note and the focus ring. Copy the new shots to `docs/ui/after/`.
- [ ] **Step 5: Commit** `feat(dynamodb): Amazon DynamoDB in the connection dialog`, with the trailer:
  `Release-note: New connection kind Amazon DynamoDB: connect with an AWS profile, access keys or a local emulator and see its tables (read-only). A config that holds one cannot be opened by an older version.`

### Task 9: MCP excludes DynamoDB (parallel with T3, T4)

**Files:**
- Modify:
  - `src/DbExplorer.Core/Claude/ClaudePolicy.cs:35-38`.
  - `src/DbExplorer.App/ViewModels/Settings/Pages/ClaudeSettingsPage.cs:101`.
- Test: `tests/DbExplorer.Core.Tests/ClaudePolicyTests.cs`, `tests/DbExplorer.Core.Tests/ClaudeToolsTests.cs`, the Claude page test in `tests/DbExplorer.App.Tests/Settings/`

**Interfaces:**
- Consumes: T2 `EngineCapabilities`, `ShortName`.
- Produces:
  - `ClaudePolicy.CannotConnectUnattended(connection)` returns `$"{connection.Kind.ShortName()} is not supported by Claude Code access yet."` ("DynamoDB is not supported by Claude Code access yet.") when `EngineCapabilities.For(connection.Kind).IsDocument`, checked before the Entra case.
  - `list_connections` then carries it as `unavailable` (`ClaudeTools.cs:144`), and every tool refuses through `ClaudeDatabase.cs:115`.
  - `ClaudeSettingsPage` lists only relational connections (`.Where(c => !EngineCapabilities.For(c.Kind).IsDocument)`).

- [ ] **Step 1: Write failing tests:**
  - `ClaudePolicyTests.CannotConnectUnattended_DocumentConnection_SaysUnsupported`, with the exact text.
  - `ClaudeToolsTests.ListConnections_DocumentConnection_IsMarkedUnavailable`: an allowed DynamoDB connection (`Claude` access `Schema`); its item has `"unavailable": "DynamoDB is not supported by Claude Code access yet."`.
  - `ClaudeToolsTests.ListObjects_OnADocumentConnection_IsRefused`: the tool result is the refusal text, and nothing is opened.
  - The App Claude page test `ClaudePage_DoesNotOfferDocumentConnections`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "ClaudePolicyTests|ClaudeToolsTests"` and the App page filter. Expected: FAIL.
- [ ] **Step 3: Implement** the two changes.
- [ ] **Step 4: Run** the filters, then `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(claude): DynamoDB connections are not offered to Claude Code`.

## Planner's calls

1. **`AuthModes.For(DynamoDb)` returns `[]` instead of throwing (T1).** The dialog's bound `AuthOptions` / `FollowKindWithAuth` must not throw, and a DynamoDB connection keeps `AuthMode.Password`. Every SQL-dialect switch does throw.
2. **`SqlHighlighter`'s static table covers relational kinds only (T1).** Otherwise one throwing arm breaks highlighting for every engine.
3. **Session shape: a common base `OpenSession`, one attempt machinery, typed wrappers (T5).** `Find` / `Open` / `GetOrOpenAsync` stay relational; `GetOrOpenAsync` throws for a document kind before any attempt.
4. **Client shape (T5).** The stateless `IDocumentDriver` creates an `IDocumentClient` that holds the SDK client and the resolved credentials for the session's life (spike: about 0.6 s SSO exchange per resolution, no cross-process cache).
5. **No metadata cache and no quick open for document tables in phase 1 (T5, T7).** That would reach `TableOpener(Session, ...)`; phase 2 adds both with the document tab.
6. **`ConfigStore.Load` (T3).** It needs no copy line for `Aws`, only a null-region check. A DynamoDB connection without `Aws` loads and fails at connect, rather than moving the config aside.
7. **Phase 1 packages are `AWSSDK.DynamoDBv2`, `SSO` and `SSOOIDC` 4.1.0.4; `SecurityToken` waits for phase 5 (T6).** Profiles with `role_arn` or `aws login` get a named message.
8. **The SSO message (T6) is the spec's text.** Its backticks become double quotes, and it is used for both a missing and an expired token.
9. **Dialog (T8).** It reads profile names and regions with its own parser (T4), so the SDK never loads while the dialog is open. It hides Role ARN until phase 5 and offers no cross-family kind change on edit.
10. **Region rule (T8).** Region is required unless an endpoint is set or the chosen profile has a region; `Database` stores the typed region (or ""). Local signs with `us-east-1` when the region is empty.
11. **Proof that no SDK loads at start-up: two tests (T6).** One is a reflection test over every type outside `DbExplorer.Core.Documents.DynamoDb`. The other launches `DbExplorer.exe` with the start-up trace, which opens a real window, Windows only. An in-process `GetAssemblies()` check would prove nothing, since the test process is shared.
12. **Phase-1 tooltips and refusals use `DbKindNames.ShortName` (T2, T7, T9),** so the text matches the spec ("Not available for DynamoDB.", "No foreign keys in DynamoDB.") without testing the kind.
13. **The engine becomes selectable in T8, after the navigator works (T7).** T8 carries the `Release-note:` that warns older versions cannot open such a config.
14. **The AWS client has an explicit `Timeout` of 15 s and `MaxErrorRetry` of 2 (T6),** in line with the relational drivers, instead of the SDK's roughly 100 s with retries.
15. **`SessionManager.FindAny` returns either family (T5),** so cosmetic config changes (read-only, name, environment) reach a document session too (T7).
16. **`ConfigStore.Load` treats an undefined `Kind` value as corrupt (T3).** The kind switches now throw, so a hand-edited integer kind would otherwise crash the tree at start-up.

## Self-review

- **Spec coverage, phase 0.** The `switch` inventory is in T1, and the switches beyond the spec's table are reported in the T1 commit. The enumerate-all-kinds tests are T1 Step 2.
- **Spec coverage, phase 1.**
  - `EngineCapabilities`: T2.
  - `AwsConfig` and persistence (old files, round-trip, enum by name, `Database` non-null): T3.
  - Document abstraction and routing: T5.
  - Lazy client, explicit credentials (Profile, SSO, AccessKeys, Local), never the default chain, region always set, stage-named Test failures, SSO message: T6.
  - `measure-startup.ps1` `AWSSDK\.`, the first-frame test and the packages: T6.
  - Dialog (Region, Credentials, Endpoint, `localhost` note, `http` warning, read-only default, Test = `ListTables` `Limit=1`): T8, with the Test call itself in T6.
  - Tree with Tables (N): T7.
  - MCP exclusion: T9.
  - `docs/development.md` (`DBX_DYNAMODB`): T6.
  - UiShots: T7 and T8.
  - Not in phases 0-1 here, by the brief: `DescribeTable` (the spec's phase-1 row says "describe"; the brief moves it to phase 2) and the IAM policy snippet (docs, with phase 2-3 use).
- **Placeholder scan.** No "TBD". Every message is spelled out. The `TimeSpan` literals of PostgreSQL and MySQL in T1 Step 1 are captured from the unchanged code on purpose: that is what a characterization test is.
- **Name consistency across tasks:**
  - `DbKinds.IsRelational` / `NotRelational` (T1).
  - `EngineCapabilities.For` / `IsDocument` / `DefaultPort` / `ReadOnlyByDefault` and `DbKindNames.ShortName` (T2).
  - `AwsConfig(Region, Auth, Profile, Endpoint, RoleArn)` and `AwsAuthKind.{Profile, AccessKeys, Local}` (T3).
  - `AwsEndpoint.Check` / `LocalhostNote` / `FormatError` / `PlainHttpWarning`, `AwsRegions.All` / `LocalSigningRegion`, `AwsProfileFiles.Read`, `AwsProfileInfo` (T4).
  - `IDocumentDriver.CreateClient`, `IDocumentClient.ListTablesAsync` / `TestAsync`, `DocumentSession.Tables` / `Client`, `SessionManager.GetOrOpenDocumentAsync` / `FindDocument` / `RefreshDocumentTablesAsync` (T5), used unchanged in T6-T8.
  - `ConnectionStage.AwsCredentials` / `AwsEndpoint` / `AwsPermission` (T6), used in T7 and T8 tests.
- **Review Focus.** Each of the five lines names its test in its owning task (T4, T6, T7, T8).
- **Proportion.** No method body appears except the paging contract and the rule tables, which no signature determines. The plan is shorter than the code it describes.
