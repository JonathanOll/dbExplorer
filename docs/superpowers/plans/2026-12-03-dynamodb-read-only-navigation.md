# DynamoDB Read-only Navigation (phase 2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A user can open a table of an Amazon DynamoDB connection, see its keys, indexes and settings, Scan or Query its items page by page, read nested values in a typed viewer, and is asked before a Scan that would read a big table. Nothing reads a table on its own.

**Architecture:** `IDocumentClient` gains `DescribeTableAsync` and `ReadPageAsync`. Items cross the Core boundary as `DocumentValue`, never as `AttributeValue`. The pure logic (mode derivation, request typing, cursor stack, column union, cost guard) is SDK-free Core code with unit tests. A new `DocumentTabViewModel` (not an extension of `TableTabViewModel`) feeds the existing `ResultGrid` with `RowViewModel`s and forward-only cursor paging. The tab, the Structure panel and the item viewer are views over that view model.

**Tech Stack:** .NET 10, Avalonia 11, CommunityToolkit.Mvvm, xUnit (+ `Xunit.SkippableFact`, `Avalonia.Headless.XUnit`), System.Text.Json, `AWSSDK.DynamoDBv2` 4.1.0.4 (already referenced).

**Spec:** `docs/superpowers/specs/2026-12-02-dynamodb-support-design.md` (UX "Tree", "Structure panel", "Items grid", "Disabled features", "Data and types", "Persistence"; measurements in `docs/superpowers/specs/2026-12-02-dynamodb-spike-report.md`). Phase 1 plan: `docs/superpowers/plans/2026-12-02-dynamodb-foundation.md` (done).

**Out of scope (separate plans):**
- Phase 3: PartiQL tab, its lexer, guard and "Load more".
- Phase 4: editing (put / update / delete, typed JSON editor, production confirmation).
- Phase 5: JSON / CSV export, MCP read, attribute sample, assume-role, LocalStack notes.
- Not here, on purpose: `GetItem` by key, `BatchGetItem`, consistent reads, `ScanIndexForward = false`, parallel scan, segment scan.

**Seams this plan consumes (phase 1):** `IDocumentClient` / `DocumentSession` / `SessionManager.GetOrOpenDocumentAsync`, `FindDocument`, `RefreshDocumentTablesAsync`; `ConnectionTreeViewModel.ApplyDocumentTables`, `DocumentTableNodeViewModel`; `EngineCapabilities`, `DbKindNames.ShortName`; `ConnectionNodeViewModel.NotAvailableTip`; `DynamoDbClient.Run`, `DynamoDbErrors.Classify`.

## Global Constraints

- `CLAUDE.md`:
  - Core has no UI and no Avalonia types. Logic goes in view models or Core, never in code-behind (code-behind only for focus, scrolling, clipboard, hit tests).
  - Database work runs off the UI thread and honours cancellation.
  - Files are LF. Comments say why. Conventional Commits, one topic per commit (`feat(dynamodb): ...`).
  - `dotnet build` then `dotnet test` green before each commit, then commit and push to `main` (no branch, no PR).
  - Commit messages end with the session attribution lines. A user-facing sentence goes in a `Release-note:` trailer (Task 7 only).
  - Every behaviour change has a test. A bug fix starts with a failing test.
- `QuickOpenTests.Rank_FiveThousandItems_StaysFast` is timing-sensitive: if it fails only in the full run, rerun it alone.
- Start-up: no AWS SDK type reachable from anything the first frame executes (`AwsSdkIsolationTests`, `StartupAssembliesTests` stay green).
  - `AttributeValue`, `ScanRequest`, `QueryRequest` and every other SDK type live only in `DbExplorer.Core.Documents.DynamoDb`, inside method bodies or `internal` signatures of that namespace.
  - `DocumentValue`, `DocumentItem`, `TableDescription`, `DocumentPage`, `DocumentCursor` and the request records are SDK-free and live in `DbExplorer.Core.Documents`.
- Read-only phase: no call to `PutItem`, `UpdateItem`, `DeleteItem`, `BatchWriteItem`, `TransactWriteItems`, `ExecuteStatement` anywhere. The UI offers no edit.
- Credentials rules of phase 1 stand (never the AWS default chain, region always explicit, `AWSCredentials` kept for the session). `DynamoDbClient.Run` stays the only way to call the SDK.
- Numbers: `N` is the string AWS sent. Never `decimal`, `double` or `BigInteger` for display, sorting or JSON (`38` digits, `1E+125`, 37 decimals must survive unchanged).
- SDK v4: collections (`SS`, `NS`, `BS`, `L`, `M`, `KeySchema`, `AttributeDefinitions`) are `null` by default. Test `IsLSet`, `IsMSet`, `IsBOOLSet` or `!= null`, never `Count`. An object initialiser on one of them breaks the analyser (AWSSDK2000): assign whole collections.
- Attribute names are free text and case sensitive: every attribute name in a `KeyConditionExpression` or `FilterExpression` goes through `ExpressionAttributeNames` (`#n0`, `#n1`...), values through `ExpressionAttributeValues` (`:v0`...). Many names are reserved words (`status`, `name`, `date`, `year`).
- Cost and safety (spec "Anti-goals"):
  - Nothing reads a table without a user action: no auto-refresh, no timer, no read on tree expansion (describe is metadata, not a read of items).
  - A restored DynamoDB tab shows "Not loaded. Press F5 to read." and does not connect, describe or read, unless the opt-in setting is on and the tab is a Query (Task 9).
  - Default page: `Limit = 100` items evaluated, constant in this phase. `ReturnConsumedCapacity = TOTAL`.
  - Item count is never counted by scanning: it is `DescribeTable.ItemCount`, shown as "about N (AWS estimate)".
- UI rules (`docs/ui/README.md`):
  - `{DynamicResource Dbx...}` tokens only, no hex colour. Monochrome icons from `Styles/Icons.axaml`.
  - One primary button per toolbar or dialog. Disabled means dimmed plus a tooltip that says why (`ToolTip.ShowOnDisabled="True"`).
  - Every icon-only button has a tooltip and an `AutomationProperties.Name`. Keyboard focus stays visible.
  - `OffsetPaging` and `ExactCount` are false: those controls are hidden, not disabled.
  - This work adds no shortcut. F5 reloads the active document tab through the existing `table.reload` binding.
  - The UI branches on `EngineCapabilities`, never on `Kind == DbKind.DynamoDb`.
- Exact texts (UI-facing, spec):
  - Status bar mode: `Query on {key attribute}` / `Query on index {index}` / `Scan` / `Scan on index {index}`.
  - Filter tooltip: `Applied after reading: the read is still billed and a page can come back short or empty.`
  - Restored tab: `Not loaded. Press F5 to read.`
  - Scan confirmation (buttons "Scan" and "Cancel", Cancel is the default): `Scan the whole table "{table}"? It is about {size}, a full Scan reads about {rcu} read capacity units (RCU) and is billed on provisioned or on-demand tables. A Query on a key is cheaper.`
  - Disabled-feature tooltips: see Task 11 (the spec's table, verbatim).
- Settings (`AppSettings`, section `Data`): `ScanConfirmMegabytes` default 100, `ReloadRestoredQueries` default false. `set` accessors (source-generated JSON default trap, `StartupJsonTests`).
- Persistence: old session files load unchanged. A saved document tab stores connection id, table, index, key condition and filters, never items and never a cursor.

## Review Focus

- **Attribute names that are not plain identifiers.** A name with a `.`, a space, a hyphen or a reserved word (`status`) as a key, an index key or a filter attribute. It must run, never reach the server as a syntax error. Pinned in Task 2 by `Requests_UsePlaceholdersForEveryName` and in the integration test `Scan_AndQuery_WithReservedAndDottedNames`.
- **A short or empty page that still has a cursor.** With a filter on, a page can return 0 items and a `LastEvaluatedKey`. The grid must not say "no items" or disable Next, and must explain. Pinned in Task 6 by `EmptyPageWithACursor_KeepsNextEnabled_AndSaysSo`.
- **Text typed for a key that does not parse.** `abc` for a number key, a sort `between` without its second value, an index that does not exist, a sort condition with no partition value, a filter on a key attribute inside a Query. An inline field error before any request, never a server `ValidationException`. Pinned in Task 5 by `Plan_Rejects_*`. If the server still answers `ValidationException`, `ResourceNotFoundException` or throttling, the user reads a named message (Task 2 `Errors_Classify`).
- **The table or the session disappears under an open tab.** A table deleted since the tab was saved, a connection closed, edited or removed while a load is in flight, `DescribeTable` denied. A stage-named message with Reload, no crash, no stale rows shown as fresh. Pinned in Task 6 by `Load_TableNotFound_*`, `Load_SessionClosedMidFlight_*`, and in Task 9 by `Restore_ConnectionRemoved_*`.
- **Odd and huge items.** A 38-digit number, `1E+125`, an empty string and an empty set, binary, a map nested 20 levels, an attribute missing from some items versus `NULL`, an item of hundreds of attributes. Cells are truncated for display only, the viewer builds children lazily, nothing converts numbers. Pinned in Task 1 by `CellText_*` and `ToJson_KeepsNumbersAsWritten`, in Task 8 by `Viewer_BuildsChildrenLazily`.

---

## Task graph

| Step | Tasks | Order |
| --- | --- | --- |
| Core model | T1 -> T2 | T1 first (types, display), T2 uses its types |
| Core logic | T4, T5 | after T1, parallel in theory but run one after the other |
| Tree and session | T3 | after T2 |
| Tab | T6 -> T7 -> T8 | T6 after T2, T3, T4, T5. T7 after T6. T8 after T7 (adds panels to the tab view) |
| Persistence and search | T9, T10 | after T7 |
| Polish | T11 | last |

## File structure

**Core, new** (`src/DbExplorer.Core/Documents/`, SDK-free):
- `DocumentValue.cs`, `DocumentItem.cs`, `DocumentModels.cs` (table, key, index, page, cursor, request, filter records and enums) (T1).
- `DocumentValueFormat.cs` (T1).
- `DocumentQueryPlanner.cs`, `DocumentCursorStack.cs`, `DocumentColumns.cs` (T5).
- `ScanGuard.cs` (T4).

**Core, new, SDK namespace** (`Documents/DynamoDb/`, internal): `AttributeValueConverter.cs`, `DynamoDbRequests.cs` (T2).

**Core, modified:** `Documents/IDocumentClient.cs`, `Documents/DynamoDb/DynamoDbClient.cs`, `DynamoDbErrors.cs`, `Sessions/ConnectionStageException.cs` (T2); `Sessions/DocumentSession.cs`, `SessionManager.cs` (T3); `Model/AppSettings.cs` (T4); `Model/EngineCapabilities.cs` (T7); `Config/TabSessionStore.cs` (T9); `Metadata/MetadataCache.cs`, `ConnectionFingerprint.cs` (T10).

**App, new** (`src/DbExplorer.App/`): `ViewModels/DocumentTabViewModel.cs` and `DocumentTabHooks.cs` (T6); `Views/DocumentTabView.axaml(.cs)` (T7); `ViewModels/DocumentStructureViewModel.cs`, `DocumentItemViewModel.cs` (T8); `ViewModels/Settings/Pages/DataSettingsPage.cs` (T4).

**App, modified:** `ViewModels/DocumentNodes.cs`, `TreeNodes.cs` (T3, T7); `ConnectionTreeViewModel*.cs`, `MainViewModel*.cs`, `TabViewModel.cs`, `Views/MainWindow.axaml(.cs)`, `App.axaml`, `Styles/Icons.axaml` (T7); `ViewModels/QuickOpen*.cs` (T10); `ViewModels/Settings/SettingsPages.cs` (T4).

**Tools and docs:** `tools/UiShots` scenes `document-tab`, `document-structure`, `document-item`, `document-scan-confirm` (T7, T8); `docs/ui/README.md` (T7, T8); `docs/development.md` and a new IAM policy section (T2, T11).

**Tests, Core:** `DocumentValueFormatTests` (T1), `AttributeValueConverterTests`, `DynamoDbRequestsTests`, `DynamoDbErrorsTests` (changed), `DynamoDbIntegrationTests` (extended) (T2), `DocumentSessionDescribeTests` (T3), `ScanGuardTests`, `AppSettingsTests`, `StartupJsonTests` (T4), `DocumentQueryPlannerTests`, `DocumentCursorStackTests`, `DocumentColumnsTests` (T5), `TabSessionStoreTests` (T9), `MetadataCacheTests` (T10).

**Tests, App:** `DocumentTabViewModelTests` (T6), `DocumentTabViewTests`, `DynamoDbTreeTests` (changed) (T7), `DocumentStructureTests`, `DocumentItemViewTests` (T8), `DocumentRestoreTests` (T9), `QuickOpenDocumentTests` (T10), `DisabledFeatureTests` (T11). Fakes: `FakeDocumentClient` / `FakeDocumentDriver` in both test projects and `SampleDocumentDriver` in UiShots gain the new members (T2).

---

## Task 1: Document model types and display text (SDK-free)

**Files:**
- Create: `src/DbExplorer.Core/Documents/DocumentValue.cs`, `DocumentItem.cs`, `DocumentModels.cs`, `DocumentValueFormat.cs`
- Test: `tests/DbExplorer.Core.Tests/DocumentValueFormatTests.cs`

**Interfaces:**
- Produces, namespace `DbExplorer.Core.Documents`, all immutable:
  - `public abstract record DocumentValue` with sealed subtypes `DocString(string Text)`, `DocNumber(string Text)`, `DocBinary(byte[] Bytes)`, `DocBool(bool Value)`, `DocNull`, `DocList(IReadOnlyList<DocumentValue> Items)`, `DocMap(IReadOnlyList<KeyValuePair<string, DocumentValue>> Entries)` (insertion order kept), `DocStringSet(IReadOnlyList<string> Items)`, `DocNumberSet(IReadOnlyList<string> Items)`, `DocBinarySet(IReadOnlyList<byte[]> Items)`.
  - `public sealed record DocumentItem(IReadOnlyList<KeyValuePair<string, DocumentValue>> Attributes)` with `bool TryGet(string name, out DocumentValue value)` (ordinal, case sensitive).
  - `public enum KeyRole { Partition, Sort }`; `public sealed record KeyAttribute(string Name, string Type, KeyRole Role)` (`Type` is `S`, `N` or `B`).
  - `public enum IndexKind { Global, Local }`; `public sealed record IndexDescription(string Name, IndexKind Kind, IReadOnlyList<KeyAttribute> Keys, string Projection, long? ItemCount, long? SizeBytes)` (`Projection` is `ALL`, `KEYS_ONLY` or `INCLUDE: a, b`).
  - `public sealed record TableDescription(string Name, IReadOnlyList<KeyAttribute> Keys, IReadOnlyList<IndexDescription> Indexes, string BillingMode, long? ReadCapacityUnits, long? WriteCapacityUnits, long? ItemCount, long? SizeBytes, string? TtlAttribute, string? StreamView, string Status)`. `BillingMode` is `PAY_PER_REQUEST` or `PROVISIONED`.
  - `public sealed record DocumentCursor(IReadOnlyList<KeyValuePair<string, DocumentValue>> LastKey)`.
  - `public enum SortOp { Eq, Lt, Le, Gt, Ge, Between, BeginsWith }`; `public sealed record SortCondition(string Name, SortOp Op, DocumentValue Value, DocumentValue? Value2)`.
  - `public sealed record KeyCondition(string PartitionName, DocumentValue PartitionValue, SortCondition? Sort)`.
  - `public enum FilterOp { Eq, Ne, Lt, Le, Gt, Ge, Contains, BeginsWith, Exists, NotExists }`; `public sealed record AttributeFilter(string Name, FilterOp Op, DocumentValue? Value)`.
  - `public sealed record DocumentPageRequest(string Table, string? Index, KeyCondition? Key, IReadOnlyList<AttributeFilter> Filters, DocumentCursor? Cursor, int Limit)`: `Key` null means Scan.
  - `public sealed record DocumentPage(IReadOnlyList<DocumentItem> Items, DocumentCursor? Next, int ScannedCount, double? ConsumedCapacity)`.
  - `public static class DocumentValueFormat`:
    - `string TypeLabel(DocumentValue v)`: `S N B BOOL NULL L M SS NS BS`.
    - `string CellText(DocumentValue v, int maxLength)`; `maxLength <= 0` means no truncation, a truncated text ends with `…`.
    - `string ToJson(DocumentValue v, bool indented)` and `string ItemToJson(DocumentItem item, bool indented)`.
- Format rules (spec "Items grid / Cells", "Data and types"):
  - `DocString` is its text, `DocNumber` its text as sent, `DocBool` is `true` / `false`, `DocNull` is `NULL`.
  - `DocBinary` is `<binary 12 bytes>` (`<binary 1 byte>` for one).
  - `DocList` is `[5]`; `DocMap` is `{3 fields}` (`{1 field}`); an empty map is `{0 fields}`, an empty list `[0]`.
  - Sets show `{a, b, c}` truncated by `maxLength`; an empty set `{}`; a binary set `{<binary 3 bytes>, <binary 5 bytes>}`.
  - JSON: map to object, list to array, string to string, number written with `Utf8JsonWriter.WriteRawValue` (unquoted, exactly as sent), bool, `NULL` to `null`, binary to a base64 string, `SS` to an array of strings, `NS` to an array of raw numbers, `BS` to an array of base64 strings. Indented output uses `\n`.

- [ ] **Step 1: Write failing tests** in `DocumentValueFormatTests`:
  - `CellText_*` theories, one row per rule above, including a 200-character string cut at `maxLength: 20` giving 19 characters plus `…`, `new DocNumber("12345678901234567890123456789012345678")` unchanged, `new DocNumber("1E+125")` unchanged, `new DocString("")` giving `""` (empty text), a `DocNull` giving `NULL`.
  - `ToJson_KeepsNumbersAsWritten`: `{"n": 12345678901234567890123456789012345678, "e": 1E+125, "d": 0.1234567890123456789012345678901234567}` as a `DocMap`; the output contains the three literals unquoted and unchanged.
  - `ToJson_Types`: a map holding every subtype gives the documented JSON (binary `AQID` for bytes 1,2,3; `NS` as `[1,2]`).
  - `ItemToJson_PreservesAttributeOrder`.
  - `TypeLabel_EveryType`.
  - `CellText_DeeplyNestedMap_DoesNotRecurse`: a map nested 200 levels gives `{1 field}` without walking it.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter DocumentValueFormatTests`. Expected: FAIL to compile.
- [ ] **Step 3: Implement** the types and `DocumentValueFormat`. `ToJson` uses `Utf8JsonWriter` over an `ArrayBufferWriter` (the pattern of `Export/JsonRowWriter.cs`), `JsonWriterOptions { Indented, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" }`.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): document value model and display text`.

## Task 2: Describe and read pages through the SDK

**Files:**
- Create: `src/DbExplorer.Core/Documents/DynamoDb/AttributeValueConverter.cs`, `DynamoDbRequests.cs` (internal, namespace `DbExplorer.Core.Documents.DynamoDb`)
- Modify:
  - `src/DbExplorer.Core/Documents/IDocumentClient.cs`
  - `src/DbExplorer.Core/Documents/DynamoDb/DynamoDbClient.cs`, `DynamoDbErrors.cs`
  - `src/DbExplorer.Core/Sessions/ConnectionStageException.cs`: stage `AwsRequest`, label "DynamoDB request".
  - Fakes: `tests/DbExplorer.Core.Tests/DocumentSessionManagerTests.cs`, `tests/DbExplorer.App.Tests/TestSupport.cs`, `tools/UiShots/ObjectScenes.cs` (`SampleDocumentDriver`).
  - `docs/development.md`: integration section (new test tables need a sort key, a GSI and an LSI).
- Test: `AttributeValueConverterTests.cs`, `DynamoDbRequestsTests.cs`, `DynamoDbErrorsTests.cs` (changed), `DynamoDbIntegrationTests.cs` (extended)

**Interfaces:**
- Consumes: T1 types.
- Produces:
  - `IDocumentClient.DescribeTableAsync(string table, CancellationToken ct)` returning `Task<TableDescription>`: `DescribeTable`, then `DescribeTimeToLive` as best effort (an `AmazonServiceException` there, such as a denied permission, leaves `TtlAttribute` null; `OperationCanceledException` passes through).
  - `IDocumentClient.ReadPageAsync(DocumentPageRequest request, CancellationToken ct)` returning `Task<DocumentPage>`: one `Scan` (`Key` null) or one `Query`, one page, no loop.
  - `internal static class AttributeValueConverter`: `DocumentValue ToValue(AttributeValue v)`, `DocumentItem ToItem(Dictionary<string, AttributeValue> item)`, `AttributeValue FromValue(DocumentValue v)`, `Dictionary<string, AttributeValue> FromCursor(DocumentCursor c)`, `DocumentCursor? ToCursor(Dictionary<string, AttributeValue>? key)` (null or empty gives null).
  - `internal static class DynamoDbRequests`: `ScanRequest BuildScan(DocumentPageRequest r)` and `QueryRequest BuildQuery(DocumentPageRequest r)`.
  - `DynamoDbErrors.Classify(Exception e, AwsConfig aws, string operation)`: `operation` is `ListTables`, `DescribeTable`, `Scan`, `Query`. Every existing caller passes its operation.
- Request rules (`DynamoDbRequests`):
  - `TableName`, `IndexName` when set, `Limit`, `ExclusiveStartKey` from the cursor, `ReturnConsumedCapacity = TOTAL`. No `ConsistentRead`.
  - Every attribute name is a placeholder `#n{i}` (first-use order, one placeholder per distinct name) in `ExpressionAttributeNames`; every value a placeholder `:v{i}` in `ExpressionAttributeValues`. Names and values never appear inline in an expression.
  - Query: `KeyConditionExpression` is `#n0 = :v0`, then optionally ` AND #n1 = :v1` / `<` / `<=` / `>` / `>=` / ` BETWEEN :v1 AND :v2` / `begins_with(#n1, :v1)`.
  - Filters (both modes): `FilterExpression` joins the conditions with ` AND `: `=`, `<>`, `<`, `<=`, `>`, `>=`, `contains(#n, :v)`, `begins_with(#n, :v)`, `attribute_exists(#n)`, `attribute_not_exists(#n)`. No dictionary is sent when empty.
- `Classify` additions (rows added to the phase-1 table; `AccessDeniedException` text becomes `$"These credentials lack the permission dynamodb:{operation}."`):

  | Error | Stage and text |
  | --- | --- |
  | `ResourceNotFoundException` | `AwsRequest`, `$"The table was not found: {e.Message}"` |
  | `ValidationException` | `AwsRequest`, `e.Message` |
  | `ProvisionedThroughputExceededException`, `ThrottlingException`, `RequestLimitExceeded` | `AwsRequest`, `"DynamoDB is throttling requests ({code}): wait a moment, then retry."` |
  | Anything else that is not a network failure | `AwsRequest`, `e.Message`. This replaces the phase-1 last row (`ConnectionStage.Database`, label "Database connection failed:", wrong on a DynamoDB connection). Never `ConnectionStageException.Database(e)`. |

- [ ] **Step 1: Write failing tests.**
  - `AttributeValueConverterTests` (no server; build `AttributeValue`s with whole-collection assignment):
    - `S`, `N` (`38` digits, `1E+125`, 37 decimals stay the same text), `B` (a `MemoryStream`), `BOOL` true and false (`IsBOOLSet`), `NULL` (`NULL = true` gives `DocNull`), `SS` / `NS` / `BS`, `L`, `M`, nesting three deep.
    - `Converts_NullCollections_AsEmpty`: an `AttributeValue` with every collection null and no scalar set gives an empty `DocMap`, no exception.
    - `Roundtrip_FromValue_ToValue` for every subtype.
    - `Cursor_RoundTrips`; `ToCursor(null)` and `ToCursor(empty)` are null.
  - `DynamoDbRequestsTests`:
    - `Requests_UsePlaceholdersForEveryName`: a key named `status`, a sort key `user.name`, a filter on `first name` and `year`: no expression string contains those names, `ExpressionAttributeNames` holds all four once, and a name used twice shares one placeholder.
    - `Query_BuildsKeyCondition` for each `SortOp` (exact expression strings), `Scan_HasNoKeyCondition`, `Filters_AreJoinedWithAnd`, `NoFilter_SendsNoFilterExpression`, `Index_AndCursor_AndLimit_AreSet`, `ConsumedCapacity_IsRequested`.
  - `DynamoDbErrorsTests.Errors_Classify`: add rows for the four new cases with the exact texts, and the permission text for `Scan` and `DescribeTable`. Change the phase-1 "anything else" row to the `AwsRequest` stage.
  - `DynamoDbIntegrationTests` (`[SkippableFact]`, skipped without `DBX_DYNAMODB`; a helper creates `dbx_{guid8}_t` with `pk` (S) HASH and `sk` (N) RANGE, a GSI `gsi1` on `gk` (S), an LSI `lsi1` on `lk` (S), `PAY_PER_REQUEST`, then seeds items with the raw SDK; the helper deletes tables in `DisposeAsync`):
    - `Describe_ReturnsKeysAndIndexes`: keys `pk` S partition, `sk` N sort; `gsi1` Global and `lsi1` Local with their keys; billing `PAY_PER_REQUEST`.
    - `Describe_MissingTable_IsClassified`: `AwsRequest` stage.
    - `Scan_FollowsTheCursorToTheEnd` with `Limit = 2` over 5 items: the pages sizes and the last `Next` is null.
    - `Query_KeyCondition_BeginsWith_AndIndex`.
    - `Scan_AndQuery_WithReservedAndDottedNames`: items with attributes `status`, `first name`, `a.b`, filtered on each.
    - `Filter_CanReturnAnEmptyPage_WithACursor` (a filter matching nothing on page one with `Limit = 1`; asserts `Items` empty and `Next` not null).
    - `ConsumedCapacity_IsReported` (asserts `> 0`, not an exact value: Local differs from the service).
    - `Numbers_RoundTripAsText` (38-digit and `1E+125`).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "AttributeValueConverterTests|DynamoDbRequestsTests|DynamoDbErrorsTests|DynamoDbIntegrationTests"`. Expected: FAIL to compile.
- [ ] **Step 3: Implement** the interface members, the converter, the request builders, the two `DynamoDbClient` methods through `Run` (a successful read does not retry, a failure is classified with its operation), the `Classify` change and the stage. Update the three fakes: each gains canned per-table `TableDescription`s, canned pages keyed by the cursor's text, a recorded list of `DocumentPageRequest`s and `DescribeTable` names, a gate and a failure property like `ListGate` / `ListFailure`.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS (integration skipped without `DBX_DYNAMODB`; the isolation tests stay green).
- [ ] **Step 5: Commit** `feat(dynamodb): describe a table and read one page of items`.

## Task 3: Cached describe on the session, Keys and Indexes in the tree

**Files:**
- Modify: `src/DbExplorer.Core/Sessions/DocumentSession.cs`, `SessionManager.cs:~205-219` (`RefreshDocumentTablesAsync`), `src/DbExplorer.App/ViewModels/DocumentNodes.cs`, `Views/MainWindow.axaml` (two templates), `Styles/Icons.axaml` (`IconIndex`)
- Test: `tests/DbExplorer.Core.Tests/DocumentSessionDescribeTests.cs`, `tests/DbExplorer.App.Tests/DynamoDbTreeTests.cs`

**Interfaces:**
- Consumes: T2 `DescribeTableAsync`.
- Produces:
  - `DocumentSession.Task<TableDescription> DescribeAsync(string table, CancellationToken ct, bool forceRefresh = false)`: a case-insensitive per-table cache of successful descriptions; concurrent calls for one table share one request; a failed or cancelled request is not cached; `forceRefresh` replaces the entry. `ReplaceTables` clears the cache (inside the `_gate` lock, after the `ReferenceEquals` check, so a stale session is untouched).
  - `DocumentTableNodeViewModel` children, created on first expansion: `DocumentKeysNodeViewModel` ("Keys") and `DocumentIndexesNodeViewModel` ("Indexes"), each loading through `DescribeAsync` on expansion (the `RoutineGroupNodeViewModel` placeholder pattern: placeholder, load on expand, error row with the stage message on failure, `MessageNodeViewModel` "No indexes" when empty).
  - Leaf nodes: `DocumentKeyNodeViewModel` with title `pk (S)` / `sk (N)` (partition first, icon `IconKey`); `DocumentIndexNodeViewModel` with title `gsi1 · global · gk (S), gs (N) · ALL` (name, kind, keys, projection; icon `IconIndex`). No command on any of them in this task.

- [ ] **Step 1: Write failing tests.**
  - `DocumentSessionDescribeTests`: `Describe_IsCachedPerTable` (two calls, one client call, case-insensitive name), `Describe_ConcurrentCallsShareOneRequest`, `Describe_FailureIsNotCached`, `Describe_ForceRefresh_CallsAgain`, `RefreshTables_ClearsTheCache` (via `SessionManager.RefreshDocumentTablesAsync`), `Describe_AfterClose_Throws` (`ObjectDisposedException`).
  - `DynamoDbTreeTests`: `ExpandTable_ShowsKeysAndIndexes` (titles `pk (S)`, `sk (N)`, `gsi1 · global · gk (S) · ALL`), `Indexes_None_ShowsAMessage`, `DescribeFailure_ShowsTheStageMessageInTheNode`, `DescribeIsNotCalledUntilExpanded`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter DocumentSessionDescribeTests` and `dotnet test tests/DbExplorer.App.Tests --filter DynamoDbTreeTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the cache, the nodes, the two `TreeDataTemplate`s and `IconIndex` (24x24 monochrome path in `Icons.axaml`).
- [ ] **Step 4: Run** the filters, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): keys and indexes under a table in the navigator`.

## Task 4: The Scan cost guard and the Data settings

**Files:**
- Create: `src/DbExplorer.Core/Documents/ScanGuard.cs`, `src/DbExplorer.App/ViewModels/Settings/Pages/DataSettingsPage.cs`
- Modify: `src/DbExplorer.Core/Model/AppSettings.cs:~157-278` (section `Data` and its `Normalized()`), `src/DbExplorer.App/ViewModels/Settings/SettingsPages.cs:~62`
- Test: `tests/DbExplorer.Core.Tests/ScanGuardTests.cs`, `AppSettingsTests.cs`, `StartupJsonTests.cs`, `tests/DbExplorer.App.Tests/Settings/SettingsPagesTests.cs` (title lists at the two places that assert them)

**Interfaces:**
- Produces:
  - `public sealed record DataSettings { public int ScanConfirmMegabytes { get; set; } = 100; public bool ReloadRestoredQueries { get; set; } }` with `Normalized()` clamping `ScanConfirmMegabytes` to 0..1000000; `AppSettings.Data` (`set`, default `new()`), normalised in `AppSettings.Normalized()` (`Data = (Data ?? new()).Normalized()`). `ConfigStore.Load` needs no new line (it normalises `Settings` as a whole).
  - `public enum DocumentMode { Scan, Query }` (in `DocumentModels.cs` if T1 did not create it; T5 uses it).
  - `public static class ScanGuard`:
    - `bool NeedsConfirmation(DocumentMode mode, long? tableSizeBytes, int thresholdMegabytes)`: false for `Query`, false for an unknown (null) size, otherwise `tableSizeBytes > thresholdMegabytes * 1_048_576L`. **Decision:** an unknown size asks nothing, because AWS always reports a size and DynamoDB Local reports 0.
    - `long EstimateRcu(long sizeBytes)`: `ceil(sizeBytes / 8192.0)`. **Decision:** the spec says "size / 4 KB for eventually consistent reads", but an eventually consistent read of 4 KB costs 0.5 RCU, and the spec's own example (4.2 GB, about 540,000 RCU) matches 8 KB per RCU.
    - `string ConfirmMessage(string table, long sizeBytes)`: the Global Constraints sentence, `{size}` with one decimal and binary units labelled `KB`, `MB`, `GB`, `TB` (`4.2 GB`), `{rcu}` rounded to two significant digits and thousands separated by a comma (`550,000`). If Core has no byte formatter, add one in `ScanGuard`.
- Page: a settings page titled "Data", group "DynamoDB", `Make.Number` "Confirm a full Scan above (MB)" (min 0, max 1000000, step 10, default 100, suffix " MB") and `Make.Toggle` "Reload restored Query tabs when opened" (off), modelled on `ResultsSettingsPage`.

- [ ] **Step 1: Write failing tests.**
  - `ScanGuardTests`: `Query_NeverAsks`; `UnknownSize_DoesNotAsk`; `AtTheThreshold_DoesNotAsk` (exactly `100 * 1048576`) and `OneByteOver_Asks`; `ThresholdZero_AsksForAnyNonEmptyTable`; `EstimateRcu(8192 * 1000) == 1000`, `EstimateRcu(1) == 1`, `EstimateRcu(0) == 0`; `ConfirmMessage("orders", 4_500_000_000)` contains `"orders"`, `about 4.2 GB`, `about 550,000 read capacity units (RCU)` and ends with `A Query on a key is cheaper.`.
  - `AppSettingsTests`: `Data_DefaultsAndClamps` (`ScanConfirmMegabytes = -5` gives 0, `2_000_000` gives `1000000`, a null `Data` gives the defaults).
  - `StartupJsonTests`: `InlineData` `{"Settings":{}}` and `{"Settings":{"Data":{}}}` (defaults 100 and false survive the source generator), `{"Settings":{"Data":{"ScanConfirmMegabytes":250}}}`; a write test shows the section.
  - `SettingsPagesTests`: the page titles list includes "Data" in its place; the page has items; editing the number writes `Settings.Data.ScanConfirmMegabytes` through the settings service.
- [ ] **Step 2: Run** the filters. Expected: FAIL.
- [ ] **Step 3: Implement** the settings, the guard and the page.
- [ ] **Step 4: Run** the filters, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): the Scan cost guard and its Data settings`.

## Task 5: Query planning, cursor stack and columns (pure Core)

**Files:**
- Create: `src/DbExplorer.Core/Documents/DocumentQueryPlanner.cs`, `DocumentCursorStack.cs`, `DocumentColumns.cs`
- Test: `tests/DbExplorer.Core.Tests/DocumentQueryPlannerTests.cs`, `DocumentCursorStackTests.cs`, `DocumentColumnsTests.cs`

**Interfaces:**
- Consumes: T1 types, T4 `DocumentMode`.
- Produces:
  - `public sealed record DocumentFilterSpec(string Name, FilterOp Op, string? Value, string Type)`: `Type` is `S`, `N` or `BOOL`, and `"S"` by default in the UI. `Exists` / `NotExists` take no value.
  - `public sealed record DocumentQuerySpec(string? Index, string PartitionText, DocumentSortSpec? Sort, IReadOnlyList<DocumentFilterSpec> Filters)` with `public sealed record DocumentSortSpec(SortOp Op, string Text, string? Text2)`. Text, never typed values: it is what the UI edits and what is persisted.
  - `public sealed record DocumentQueryError(string Field, string Message)`; `Field` is `Index`, `Partition`, `Sort`, `Sort2` or `Filter{n}`.
  - `public sealed record DocumentReadPlan(DocumentMode Mode, string ModeText, IReadOnlyList<KeyAttribute> KeySchema, DocumentPageRequest? FirstRequest, IReadOnlyList<DocumentQueryError> Errors)`; `FirstRequest` is null when `Errors` is not empty.
  - `public static class DocumentQueryPlanner`: `DocumentReadPlan Plan(TableDescription table, DocumentQuerySpec spec, int limit = 100)`; `DocumentPageRequest WithCursor(DocumentPageRequest r, DocumentCursor? cursor)`.
  - `public sealed class DocumentCursorStack`: `int PageNumber` (1-based), `DocumentCursor? Current` (the cursor that started the current page; null on page 1), `DocumentCursor? Next`, `bool CanGoBack`, `bool CanGoNext` (`Next != null`), `void Reset()`, `void Record(DocumentCursor? next)` (after a page loaded), `DocumentCursor? Advance()` (moves to `Next`, remembers the previous start), `DocumentCursor? Back()`.
  - `public sealed class DocumentColumns`: `void Reset(IReadOnlyList<KeyAttribute> keySchema)`, `void Add(IEnumerable<DocumentItem> items)`, `IReadOnlyList<string> Names`. Names are the key attributes first (partition, then sort), then every other attribute in first-seen order across everything added since `Reset`. Names never disappear until `Reset`.
- Planner rules:
  - The key schema is the table's, or the index's when `Index` is set; an unknown index is the error `Index` "The index \"x\" was not found on this table.".
  - Blank `PartitionText` means Scan (also when an index is chosen: "Scan on index x"). A non-blank one means Query.
  - `ModeText`: `Query on {partition attribute}`, `Query on index {index}`, `Scan`, `Scan on index {index}`.
  - Parsing by key type: `S` is the text as typed (not trimmed); `N` must match `^-?\d+(\.\d+)?([eE][+-]?\d+)?$` else `Partition` / `Sort` error `$"\"{text}\" is not a number ({attr} is a number key)."`; `B` must be valid base64 else `$"\"{text}\" is not valid base64 ({attr} is a binary key)."`.
  - `Sort` set with a blank partition: error `Sort` "A sort condition needs a partition key value.". `Sort` on a schema without a sort key: error `Sort` "This key has no sort key.". `Between` without `Text2`: error `Sort2` "Between needs two values.". `BeginsWith` on an `N` sort key: error `Sort` "begins_with works on text and binary keys.".
  - Filter `n`: blank name is the error `Filter{n}` "Name the attribute."; a value is required except for `Exists` / `NotExists` ("Enter a value."); `Type` `N` is checked like a number, `BOOL` accepts `true` / `false` (case-insensitive); `Contains` and `BeginsWith` need `S`; in a Query a filter on the partition or sort key attribute is the error `Filter{n}` "Key attributes cannot be filtered in a Query: use the key condition.".

- [ ] **Step 1: Write failing tests.**
  - `DocumentQueryPlannerTests` (a table `pk` S + `sk` N, `gsi1` on `gk` S + `gs` N):
    - `Plan_NoPartition_IsAScan`, `Plan_Partition_IsAQuery` with `ModeText == "Query on pk"` and `FirstRequest.Key.PartitionValue == new DocString("u1")`, `Plan_Index_*` (`Query on index gsi1`, `Scan on index gsi1`), `Plan_SortOps` (each op, `Between` carries both values typed `DocNumber`), `Plan_Limit_Is100ByDefault`.
    - `Plan_Rejects_*`, one test per error row above with the exact `Field` and `Message` (a number key given `abc`, an unknown index, a sort with no partition, `Between` without its second value, a filter on `sk` inside a Query, a filter with a blank name, a number filter given `x`).
    - `Plan_FilterOnAKeyAttribute_InAScan_IsAllowed`.
    - `Plan_Types_Filters`: `S`, `N` and `BOOL` give `DocString`, `DocNumber`, `DocBool`; `Exists` has a null value.
    - `Plan_NamesAreCaseSensitive`: a filter on `Pk` is not a key attribute of `pk`.
    - `Plan_NumberText_IsKeptAsTyped`: `"007"` stays `DocNumber("007")`, `"1E+125"` stays.
  - `DocumentCursorStackTests`: `FirstPage` (`PageNumber 1`, `Current` null, `CanGoBack` false), `Advance_ThenBack_ReturnsToTheSameStartCursor`, `Record(null)_MeansTheEnd` (`CanGoNext` false), `Reset_GoesBackToPage1`, `Back_OnPage1_ReturnsNullAndStays`, `Advance_WithoutNext_Throws` (`InvalidOperationException`).
  - `DocumentColumnsTests`: `KeysFirst_ThenFirstSeen`, `GrowsAcrossPages`, `ResetClears`, `ItemsWithoutKeyAttributes_StillListTheKeyColumns`, `NamesAreCaseSensitive` (`a` and `A` are two columns).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "DocumentQueryPlannerTests|DocumentCursorStackTests|DocumentColumnsTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the three files.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): plan a Scan or Query from the filter bar, with a cursor stack`.

## Task 6: The document tab view model

**Files:**
- Create: `src/DbExplorer.App/ViewModels/DocumentTabViewModel.cs`, `DocumentTabHooks.cs`
- Test: `tests/DbExplorer.App.Tests/DocumentTabViewModelTests.cs`

**Interfaces:**
- Consumes: T2 client, T3 `DescribeAsync`, T4 `ScanGuard` and `Data` settings (read through `SettingsService.Instance.Current`), T5 planner, stack and columns, existing `TabViewModel`, `RowViewModel`, `ResultColumn`, `IDialogService.ConfirmAsync(ConfirmRequest)`.
- Produces:
  - `public sealed record DocumentTabHooks(...)`: `Func<ConnectionConfig, CancellationToken, Task<DocumentSession>> ResolveSessionAsync` (throws a stage-named `InvalidOperationException` / `ConnectionStageException` when the connection cannot open), `IDialogService Dialogs`, and the `Busy` / status members of `TableTabHooks` (same types, so the status-bar cancel works the same way).
  - `public sealed partial class DocumentTabViewModel : TabViewModel`:
    - ctor `(ConnectionConfig config, string table, DocumentTabHooks hooks, DocumentQuerySpec? spec = null, bool restored = false)`.
    - Identity: `Config`, `Table`, `Title` (the table name), `IconKey`.
    - Query inputs (observable): `IndexName`, `PartitionText`, `SortOp?`, `SortText`, `SortText2`, `ObservableCollection<DocumentFilterEditor> Filters` (`Name`, `Op`, `Value`, `Type`), `IReadOnlyList<string> IndexChoices` (the table, then each index; empty until described), `IReadOnlyDictionary<string, string> FieldErrors` (keys as in `DocumentQueryError.Field`).
    - Output: `ObservableCollection<RowViewModel> Rows`, `IReadOnlyList<DocumentItem> Items` (parallel to `Rows`), `IReadOnlyList<ResultColumn> GridColumns`, `TableDescription? Description`, `string ModeText`, `string TotalText`, `string StatusText`, `string? ErrorMessage`, `string? PageHint`, `bool IsLoading`, `bool NotLoaded`, `bool CanNext`, `bool CanPrevious`, `int PageNumber`.
    - Commands/methods: `Task ApplyAsync()` (plan, ask the guard, read page 1), `Task RefreshAsync()` (F5: describe with `forceRefresh`, then like Apply), `Task NextPageAsync()`, `Task PreviousPageAsync()`, `void Cancel()`, `DocumentQuerySpec CurrentSpec()`, `void Close()`.
    - `ResultColumn` per attribute: `Name`, `TypeName` the key type (`S`/`N`/`B`) for a key attribute and `""` otherwise, `IsPrimaryKey` true for the table's key attributes.
    - A row's values: missing attribute is `""`, a `DocNull` is `null` (the grid shows its null label), everything else `DocumentValueFormat.CellText(value, maxCellLength)` with `MaxCellLength` from `Settings.Results`.
- Behaviour:
  - **Loading.** The first load resolves the session, `DescribeAsync` (so the key schema, index list and size are known), plans, runs the guard, then `ReadPageAsync`. A newer load cancels the older one (`_loadVersion` pattern of `TableTabViewModel.RunAsync`); a stale result is dropped. Rows are replaced per page (not appended), columns accumulate (`DocumentColumns`).
  - **Guard.** Fresh first-page loads (Apply, F5, a filter change, the first load) ask `ScanGuard.NeedsConfirmation(plan.Mode, Description.SizeBytes, Settings.Data.ScanConfirmMegabytes)` and, when true, `ConfirmAsync(new ConfirmRequest("Scan table", ScanGuard.ConfirmMessage(...), "Scan", Tone: DialogTone.Danger))` (Cancel is the default). Declined: no read, status "Scan cancelled.", nothing else changes. Next and Previous never ask, a Query never asks.
  - **Paging.** `CanNext` is `Next != null`; Previous pops the cursor stack and re-reads that page (reads again, there is no page cache). `PageNumber` is shown, no jump to the end.
  - **Totals.** Scan: `TotalText` is `about {ItemCount:N0} (AWS estimate)` when known; Query: `{n} items so far` (cumulative over pages read in this direction since page 1). `StatusText` carries `ModeText`, page, `{returned} items`, and when any filter is set `read {ScannedCount}, returned {returned}`, and `{consumed} RCU` when reported.
  - **Short pages.** When `Items` is empty or smaller than the scanned count and `Next != null`, `PageHint` is "No matches on this page, but the read is not finished: press Next to keep reading." (empty) or "This page is short: the filter is applied after reading." and Next stays enabled. An empty page with no cursor is "No items".
  - **Not loaded.** A tab constructed with `restored: true` has `NotLoaded` true, `StatusText` "Not loaded. Press F5 to read.", and does nothing until `RefreshAsync` / `ApplyAsync`.
  - **Errors.** Any `ConnectionStageException` / exception shows `ErrorMessage` (the stage message) with the previous rows kept and `NotLoaded` false; cancellation by the user shows nothing; `ObjectDisposedException` (session closed) shows "The connection was closed. Press F5 to reconnect and read again."; a planner error fills `FieldErrors`, sends no request and leaves rows alone.
  - **Describe failure** (table deleted, denied) shows `ErrorMessage`, keeps `Description` null, and F5 retries.
  - No auto-refresh, no timer. `Close()` cancels a running load.

- [ ] **Step 1: Write failing tests** with `FakeDocumentDriver` / `FakeDocumentClient` (T2 fakes) through `TreeFixture`-style session setup:
  - `Load_Scan_ShowsRowsAndColumns`: keys first, then first-seen; `ModeText == "Scan"`; the request recorded by the fake has `Limit == 100` and no key.
  - `Load_Query_WhenThePartitionIsSet`: `ModeText == "Query on pk"`, and `TotalText == "2 items so far"` for two items.
  - `Cells_MissingIsEmpty_NullIsNull_SummariesForNested` (`""`, `null`, `{3 fields}`, `[5]`, `<binary 12 bytes>`).
  - `Paging_NextPreviousFollowTheCursorStack`: three fake pages, Next, Next, Previous, with the cursors recorded by the fake; `CanNext` false on the last; `PageNumber`.
  - `Paging_NeverAsksTheGuard`, `Guard_BigScan_AsksOnce_AndCancelDoesNotRead` (size 200 MB, threshold 100; `FakeDialogs` records the `ConfirmRequest`, asserts title, `ConfirmText == "Scan"`, `Tone == Danger`, and the message equals `ScanGuard.ConfirmMessage`), `Guard_Confirmed_Reads`, `Guard_SmallTable_NoDialog`, `Guard_Query_NoDialog`, `Guard_AsksAgainOnRefresh`.
  - `EmptyPageWithACursor_KeepsNextEnabled_AndSaysSo`.
  - `Totals_ScanUsesTheDescribeEstimate`: `about 1,234,000 (AWS estimate)`.
  - `Status_ShowsReadAndReturned_WhenFiltered`, `Status_ShowsConsumedCapacity`.
  - `InvalidInput_ShowsFieldErrors_AndSendsNothing` (`abc` on a number key: `FieldErrors["Partition"]`, zero read requests, previous rows kept).
  - `Load_TableNotFound_ShowsTheMessage_AndKeepsDescriptionNull`, `Load_DescribeDenied_*`, `Load_ReadFails_KeepsPreviousRows_AndShowsTheStageMessage`.
  - `Load_SessionClosedMidFlight_ShowsTheReconnectMessage` (the fake client throws `ObjectDisposedException`).
  - `NewerLoad_CancelsTheOlder_AndDropsItsResult` (gate on the first read).
  - `Restored_DoesNotConnectDescribeOrRead_UntilRefresh` (zero client creations, zero describes after construction and after selecting).
  - `Refresh_DescribesAgain` (`forceRefresh`: describe call count 2).
  - `Filters_AreSentAsFilters_AndKeyAttributesAreNot` (request carries the typed filters).
  - `Close_CancelsARunningLoad`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter DocumentTabViewModelTests`. Expected: FAIL to compile.
- [ ] **Step 3: Implement** the hooks record and the view model (split into partial files if it grows past one idea: loading, paging and inputs).
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): the document tab view model`.

## Task 7: Open a table, the tab view and the shell around it

**Files:**
- Create: `src/DbExplorer.App/Views/DocumentTabView.axaml`, `DocumentTabView.axaml.cs`
- Modify:
  - `src/DbExplorer.Core/Model/EngineCapabilities.cs`: flag `HasTableTabs`.
  - `src/DbExplorer.App/App.axaml:33-45`: `DataTemplate DataType="vm:DocumentTabViewModel"`.
  - `ViewModels/ConnectionTreeViewModel.cs`: `EnsureDocumentConnectedAsync(ConnectionConfig)`, `DocumentTableOpener`, `OpenDocumentTableAsync`; `ViewModels/DocumentNodes.cs`; `Views/MainWindow.axaml:~484-498`, `MainWindow.axaml.cs` (`Activate`, `OnCopyNodeName`: a case for `DocumentTableNodeViewModel`).
  - `ViewModels/MainViewModel.cs` and partials: the shell touch points listed below.
  - `ViewModels/TabViewModel.cs:~112-124` (`ProductionNotice`).
  - `Views/ResultGrid*.cs` / `ViewModels/IGridCommands.cs`: the document tab's cell menu.
  - `tools/UiShots/Program.cs`, `ObjectScenes.cs`: scenes `document-tab` and `document-scan-confirm`.
  - `docs/ui/README.md`: the tab paragraph and the scene list.
- Test: `tests/DbExplorer.App.Tests/DocumentTabViewTests.cs`, `DynamoDbTreeTests.cs`, `EngineCapabilitiesTests.cs` (Core)

**Interfaces:**
- Consumes: T6 view model, T3 nodes.
- Produces:
  - `EngineCapabilities.HasTableTabs`: true for the four relational kinds, true for `DynamoDb` (the item browser exists). Positional record: add it after `HasDataSearch` and update `EngineCapabilitiesTests` (`DynamoDb_IsADocumentEngine_WithNoRelationalFeature` now asserts every flag false except `ReadOnlyByDefault` and `HasTableTabs`).
  - `ConnectionTreeViewModel.Func<DocumentSession, string, Task>? DocumentTableOpener` (set by `MainViewModel`, like `TableOpener`) and `Task OpenDocumentTableAsync(DocumentTableNodeViewModel node)`.
  - `MainViewModel.DocumentTabViewModel OpenDocumentTable(ConnectionConfig config, string table, DocumentQuerySpec? spec = null, bool restored = false)`: reuses an existing tab for the same connection and table, otherwise adds one, selects it, and starts its first load only when not `restored`.
- Behaviour:
  - Double-click or Enter on a document table node opens the tab (`Activate`), the node context menu has "Open" and "Copy name". No relational path is reached.
  - The tab view: a toolbar (Reload, icon button with tooltip and `AutomationProperties.Name`; item viewer toggle comes in Task 8), the key bar (Index combo shown only when `IndexChoices.Count > 1`, partition value box labelled with the key attribute name, sort operator combo and value boxes shown only when the chosen key schema has a sort key, inline `FieldErrors` under the fields), the filter rows (attribute, operator, type, value; add and remove buttons; the filter tooltip text of the Global Constraints on the section), one primary button "Read" (Apply), the banner for `ErrorMessage` with Reload, the `PageHint`, `ResultGrid` (`Columns`, `ItemsSource`; `Features`, `Editing` and `ShowFilterRow` left off, so no server sort, no filter row, no edit), a pager (Previous / Next with the cursor semantics, `PageNumber`, no "go to last page", no page-number jump), the status bar texts, the "Not loaded" empty state with Reload.
  - The tab offers no Add, Delete, WHERE row, count, FK follow, compare, diagram or group controls. Its cell context menu offers copy of the cell text and "Copy as JSON" for the item; "Copy as SQL INSERT / UPDATE" and "Edit…" are present but disabled with the tooltips of Task 11's table.
  - Shell touch points to give a document equivalent (each listed with its current location; each gets a test or a note in the report): `MainViewModel.cs:95` (`HasActiveTable`: a document tab counts for table commands that apply, such as Reload), `:217-225` (`OpenTable`), `:264` and `:532` (select does not call `EnsureLoadedAsync` for a document tab), `:425` (`OnTabChanged` property names that schedule a session save), `:626` (`SnapshotSession`: Task 9), `:1032` (`RememberClosed` / reopen closed tab: reopens the document tab not loaded), `:950` (`Close()` on tab close), `:1196` (`RefreshActiveTableAsync`: F5 on a document tab calls `RefreshAsync`), `MainViewModel.Export.cs:14` and `Compare.cs:29` (a document tab is not an export or compare source), `MainViewModel.Commands.cs:75` (`ContextCategories`: `DocumentTabViewModel => ["Table"]`), `Commands.Catalog.cs:119,148,198` (table, grid and diagram entries stay off for a document tab), `Views/MainShortcuts.cs:101` (`table.reload` runs on the active document tab), `ConnectionTreeViewModel.Reveal.cs:27` (reveal a document tab's table node).
  - `ProductionNotice` for a document tab reads `Production · {name} · {region or endpoint}. Read-only: writes are refused.` when the connection is read-only and `Production · {name} · {region or endpoint}` otherwise (no "Writes ask for confirmation": there are no writes in this phase). The region or endpoint comes from `Aws`, not from `Database` / `Host`.
  - The disabled node and palette gates of phase 1 stay as they are.
  - The commit carries `Release-note: You can open a DynamoDB table to Scan or Query its items, page through them and read nested values. A full Scan of a big table asks first.`

- [ ] **Step 1: Write failing tests.**
  - `EngineCapabilitiesTests`: the changed `DynamoDb_*` test, and `HasTableTabs_IsTrueForEveryKind`.
  - `DynamoDbTreeTests`: `OpenTable_OnDoubleClick_AddsAnUnloadedThenLoadingTab` (a `DocumentTabViewModel` in `Tabs`, active, the fake read called once), `OpenTable_Twice_ReusesTheTab`, `OpenTable_ConnectionFails_ShowsTheStageMessage_AndAddsNoTab`, `OpenTable_ClosesOnDisconnect_Not`: disconnecting the connection leaves the tab, its next read fails with the reconnect message.
  - `DocumentTabViewTests` (`[AvaloniaFact]`, a window around `DocumentTabView` with a view model on the fake driver): the grid shows the columns and rows; the Index combo is hidden for a table without indexes and visible with one; the sort fields are hidden without a sort key; an invalid partition value shows the field error text under the box; the "Read" button is the only accent button; Next is disabled on the last page and its tooltip says why; the grid has no filter row and no edit.
  - Shell tests (`ShellTestBase`): F5 on a document tab calls `RefreshAsync` once (fake describe count 2); select of a restored-style tab does not read; `ContextCategories` for a document tab is `["Table"]`; the palette has no "Compare" or "ER diagram" entry enabled for it; `ProductionNotice` texts for read-only and writable Production.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter EngineCapabilitiesTests` and `dotnet test tests/DbExplorer.App.Tests --filter "DocumentTabViewTests|DynamoDbTreeTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the capability, opener, view, template, shell changes and scenes (`document-tab`: customers-like items with a map, a list and a binary cell, key bar filled; `document-scan-confirm`: the confirmation dialog over the tab).
- [ ] **Step 4: Run** the filters, then `dotnet build` and `dotnet test`. Then `dotnet run --project tools/UiShots -- <tmp> document-tab,document-scan-confirm light` and `dark`. Open the PNGs and check the key bar, the grid, the pager, the status bar, the dialog's default button (Cancel focused, "Scan" not accent) and the focus ring. Copy the shots to `docs/ui/after/`.
- [ ] **Step 5: Commit** `feat(dynamodb): open a table and scan or query its items`, with the `Release-note:` trailer above.

## Task 8: Structure panel and the typed item viewer

**Files:**
- Create: `src/DbExplorer.App/ViewModels/DocumentStructureViewModel.cs`, `DocumentItemViewModel.cs`
- Modify: `Views/DocumentTabView.axaml(.cs)` (a sub-tab "Structure", the viewer side panel and its toggle), `Styles/Icons.axaml` (`IconItem`), `DocumentTabViewModel` (selection and viewer state), `tools/UiShots` scenes `document-structure` and `document-item`, `docs/ui/README.md`
- Test: `tests/DbExplorer.App.Tests/DocumentStructureTests.cs`, `DocumentItemViewTests.cs`

**Interfaces:**
- Consumes: T6 tab, T1 `DocumentValueFormat`, `TableDescription`.
- Produces:
  - `DocumentStructureViewModel(TableDescription? description, string? error)`: sections and rows as plain text:
    - Table: name, status.
    - Keys: `pk (S) · partition`, `sk (N) · sort`.
    - Indexes: name, kind, keys, projection, item count and size when known.
    - Capacity: `On demand` or `Provisioned: {r} RCU / {w} WCU`.
    - Items and size: `about 1,234,000 (refreshed by AWS about every 6 hours)` and the table size in bytes with a human unit; `unknown` when null.
    - Stream: view type or `Off`. TTL: attribute or `Off`.
    - `Empty` is true until the description loads; `Error` carries the stage message.
  - `DocumentItemViewModel(DocumentItem? item)`: `IReadOnlyList<ItemNodeViewModel> Roots` and `string ToJson()`; `ItemNodeViewModel`: `Name`, `TypeLabel`, `Text` (full value for scalars, summary for containers), `IsExpandable`, lazy `Children` (created on first access), `string CopyJson()` for that node, `bool IsTruncated`. Strings of up to 4,000 characters are shown in full, longer ones cut with `…` and "Copy" still copies all of it.
  - On `DocumentTabViewModel`: `SelectedRowIndex` (set by the view from the grid selection), `DocumentItemViewModel? SelectedItem`, `bool ShowItemViewer`, `bool CanShowItem` (a row is selected).
- Behaviour: the Structure sub-tab loads nothing by itself: it shows the cached `Description` of the tab (already loaded for the key schema), and its Reload button calls the tab's `RefreshAsync`. The viewer panel is a toggle button (icon-only: tooltip "Show the selected item" and an `AutomationProperties.Name`, no shortcut) that follows the grid's selected row; no row selected shows "Select an item to read its attributes." In the panel each node shows `name  (TYPE)  value`; a "Copy as JSON" button copies the item, a node's context menu copies that value. Alt+Enter on a cell stays with the existing value dialog.

- [ ] **Step 1: Write failing tests.**
  - `DocumentStructureTests`: `Shows_KeysIndexesCapacityAndEstimate` (exact lines above), `Provisioned_ShowsRcuWcu`, `UnknownCountAndSize_SayUnknown`, `NullDescription_IsEmpty_AndErrorIsShown`, `ReloadCallsTheTabsRefresh`.
  - `DocumentItemViewTests`:
    - `Viewer_ShowsTypeLabelsPerValue` (a map with `S`, `N`, `BOOL`, `NULL`, a list, a set, binary: labels and texts).
    - `Viewer_BuildsChildrenLazily`: an item with a map nested 20 levels and a list of 5,000 entries; constructing the view model creates only the root nodes (a counter on node creation), expanding creates one level.
    - `Viewer_LongString_IsCutForDisplay_AndCopiedWhole`.
    - `Viewer_CopyJson_KeepsNumbersAsWritten` (38-digit and `1E+125`).
    - `Viewer_FollowsTheSelectedRow` and `Viewer_NoSelection_SaysSo`.
    - `Viewer_EmptyStringAndEmptySet_AreShownAsEmpty_NotAsMissing`.
    - `[AvaloniaFact] Panel_ToggleShowsAndHides`: the toggle button has a tooltip and automation name.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter "DocumentStructureTests|DocumentItemViewTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the view models, the sub-tab, the side panel (a `TreeView` with `Dbx` tokens, a `GridSplitter`), the icon and the scenes (`document-structure`, `document-item` with a nested map open).
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Then the UiShots scenes in light and dark; open the PNGs and check the typed labels, the splitter, the copy button and the focus ring. Copy the shots to `docs/ui/after/`.
- [ ] **Step 5: Commit** `feat(dynamodb): structure panel and typed item viewer`.

## Task 9: Saved document tabs

**Files:**
- Modify: `src/DbExplorer.Core/Config/TabSessionStore.cs:11-46`, `Config/StartupJsonContexts.cs:14-16` (only if a new nested type is not reachable), `src/DbExplorer.App/ViewModels/MainViewModel.cs:~460,551,618` (`RestoreFrom`, `CreateRestored`, `SnapshotSession`), `DocumentTabViewModel` (`ToSavedState`)
- Test: `tests/DbExplorer.Core.Tests/TabSessionStoreTests.cs`, `tests/DbExplorer.App.Tests/DocumentRestoreTests.cs`

**Interfaces:**
- Consumes: T6 `CurrentSpec()`, T7 `OpenDocumentTable`.
- Produces:
  - `SavedTabKind.Document` (appended, string enum).
  - `public sealed record SavedDocumentQuery(string? Index = null, string? PartitionText = null, string? SortOp = null, string? SortText = null, string? SortText2 = null, List<SavedDocumentFilter>? Filters = null)` and `public sealed record SavedDocumentFilter(string Name, string Op, string? Value, string Type)`; `SavedTab` gains a last optional parameter `SavedDocumentQuery? Document = null` (`Table` holds the table name; `Schema` stays null).
  - `DocumentTabViewModel.SavedTab ToSavedState()` and the factory `DocumentTabViewModel.Restore(SavedTab, hooks)`.
- Behaviour:
  - `SnapshotSession` saves a document tab with its connection id, table and `CurrentSpec()`; never items, never a cursor, never the `Description`.
  - `RestoreFrom` opens each saved document tab with `restored: true`: not loaded, no connect, no describe, no read, also for the active tab. Only when `Settings.Data.ReloadRestoredQueries` is on and the saved spec is a Query (non-blank partition), selecting the tab (not the start-up restore itself, so nothing runs before the first paint) calls `RefreshAsync` once.
  - A saved tab whose connection id no longer exists is reported with the existing "not restored" problem list, not a crash. A saved tab of an unknown filter op or sort op loads with that filter dropped and the tab marked "Some saved filters were not understood and were dropped."
  - **Compatibility:** old session files (no `Document`) load unchanged. An older build reading a new file throws `JsonException` on the unknown kind, and `TabSessionStore.Load` moves the whole session file aside (it restores no tab, not only the document ones: the spec's "dropped by that version" is optimistic). The Task 7 release note does not repeat this; `docs/development.md` records it next to the config note.

- [ ] **Step 1: Write failing tests.**
  - `TabSessionStoreTests`: `OldFile_WithoutDocument_Loads` (a file with only table and script tabs), `DocumentTab_RoundTrips` (index, partition, sort `between` with two values, two filters; kind written by name `"Document"`), `DocumentTab_StoresNoItemsAndNoCursor` (the file text contains neither).
  - `DocumentRestoreTests` (`ShellTestBase`):
    - `Restart_RestoresTheDocumentTab_NotLoaded`: zero client creations and zero describes after `RestoreFrom` and after selecting it; `NotLoaded` and the status text.
    - `Restore_ReloadSetting_OffOnQuery_DoesNotRead` and `Restore_ReloadSetting_On_Query_ReadsOnSelect_Once`, `Restore_ReloadSetting_On_Scan_StillDoesNotRead`.
    - `Restore_ConnectionRemoved_ReportsAProblem_AndKeepsTheOtherTabs`.
    - `Restore_UnknownFilterOp_IsDropped_WithANote`.
    - `Restore_ThenF5_ConnectsAndReads`.
    - `Reopen_ClosedDocumentTab_IsNotLoaded`.
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter TabSessionStoreTests` and `dotnet test tests/DbExplorer.App.Tests --filter DocumentRestoreTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the records, snapshot and restore.
- [ ] **Step 4: Run** the filters, then `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(dynamodb): restore document tabs without reading them`.

## Task 10: Quick open and "Go to table" for DynamoDB

**Files:**
- Modify:
  - `src/DbExplorer.Core/Metadata/MetadataCache.cs`: `SaveTableNames(ConnectionConfig, IReadOnlyList<string>)` (a `CachedTable(new TableRef(null, name), false, [])` per name); `ConnectionFingerprint.cs:15-18`: also hashes `Aws` (region, endpoint, profile, auth) when it is non-null, so relational hashes do not change.
  - `src/DbExplorer.Core/Sessions/SessionManager.cs:~441-461` (`OpenDocumentAsync`) and `RefreshDocumentTablesAsync`: save the names through `SaveTableNames` (the phase-1 test `Connect_DocumentConnection_LoadsNoRoutines_AndWritesNoMetadataCache` changes: no routines, but the names cache is written).
  - `src/DbExplorer.App/ViewModels/QuickOpenViewModel.Sources.cs:29,68,107,~190`, `QuickOpenScope.cs:~47`, `MainViewModel.cs:~742` (`ShowTablePickerAsync`), `ConnectionTreeViewModel.cs:~893` (`PickTableOn`), `Views/MainWindow.axaml:~447` ("Go to table…": `IsEnabled` follows `Capabilities.HasTableTabs`).
- Test: `tests/DbExplorer.Core.Tests/MetadataCacheTests.cs`, `tests/DbExplorer.App.Tests/QuickOpenDocumentTests.cs`, `DynamoDbTreeTests.cs` (changed)

**Interfaces:**
- Consumes: T7 `OpenDocumentTable`, `EnsureDocumentConnectedAsync`, `HasTableTabs`.
- Produces: `QuickOpenViewModel.ForDocumentTables(DocumentSession session, Func<string, Task> open)` (rows are the session's table names), and in `ForAllConnections` a cached row of a document connection that opens a document tab (through `EnsureDocumentConnectedAsync`, then checks `session.Tables` contains the name, else the existing "table no longer exists" message).
- Behaviour: Ctrl+T on a document connection lists its tables and opens the document tab; "Go to table…" on a document node is enabled and does the same. The refusals of phase 1 for New SQL script, ER diagram and Add to group stay. A document connection with no cache yet shows the existing "has no cache yet — open it once" row only when the names were never saved. `QuickOpenScope` shows `{connection} / {region or endpoint}` for a document connection, never `Host`.

- [ ] **Step 1: Write failing tests.**
  - `MetadataCacheTests`: `SaveTableNames_RoundTrips`, `Fingerprint_ChangesWithAwsEndpointRegionAndProfile`, `Fingerprint_OfRelationalConnection_IsUnchanged` (a golden value computed from the unchanged code).
  - `DynamoDbTreeTests`: update the `tree-pick-table` case of `RelationalEntryPoints_OnADocumentConnection_Refuse` (it now opens the picker) and rename the cache test to `Connect_DocumentConnection_LoadsNoRoutines_AndWritesOnlyTheTableNames`.
  - `QuickOpenDocumentTests`: `PickTable_OnADocumentConnection_ListsItsTables_AndOpensTheTab`, `AllConnections_ListsDocumentTables_FromTheCache`, `OpeningADeletedTable_SaysSo`, `Scope_ShowsRegionOrEndpoint`, `GoToTableMenu_IsEnabledByCapability`, `NoCache_ShowsTheOpenOnceRow_UntilNamesAreSaved`.
- [ ] **Step 2: Run** the filters. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filters, then `dotnet build` and `dotnet test`. Expected: PASS (including `QuickOpenTests.Rank_FiveThousandItems_StaysFast`, rerun alone if it fails only in the full run).
- [ ] **Step 5: Commit** `feat(dynamodb): quick open finds the tables of a DynamoDB connection`.

## Task 11: Disabled-feature tooltips, phase-1 leftovers and the IAM policy docs

**Files:**
- Modify: the surfaces below, `src/DbExplorer.App/ViewModels/ConnectionDialogViewModel*.cs`, `Views/ConnectionDialog.axaml` (secret checkbox wording), `docs/development.md`, `docs/dynamodb-iam.md` (new)
- Test: `tests/DbExplorer.App.Tests/DisabledFeatureTests.cs`, `DynamoDbConnectionDialogTests.cs`, `DynamoDbTreeTests.cs`

**Interfaces:**
- Produces: one source of text, `ConnectionNodeViewModel.NotAvailableTip(DbKind)` plus new static texts (constants) for the table below, used by every surface.
- **Disabled-feature table** (spec, verbatim; each feature dimmed with `ToolTip.ShowOnDisabled`, on every surface where its relational counterpart is offered for the active tab, the selected connection or the palette):

  | Feature (capability) | Tooltip |
  | --- | --- |
  | Plans, estimated and actual (`HasPlans`) | `DynamoDB provides no execution plan.` |
  | Statistics (`HasStatistics`) | `DynamoDB provides no execution plan.` |
  | Diagram (`HasDiagrams`) | `No foreign keys in DynamoDB.` |
  | Export as SQL INSERT / UPDATE, copy as SQL (`HasSqlExport`) | `Not available for DynamoDB. Export as JSON or CSV.` |
  | Schema compare, groups, upgrade (`HasSchemaCompare`, `HasGroups`, `HasUpgrade`) | `Not available for DynamoDB.` |
  | Data search (`HasDataSearch`) | `Would require a full Scan of every table.` |
  | Edit grid cells | `Editing DynamoDB items is not available yet.` |

  The implementer greps every consumer of each capability flag and every palette entry, search surface and menu that offers the relational feature, and states in the report which surface carries which text. A feature whose surface cannot be reached for a document connection (no document script tab exists yet) is listed as "unreachable" with the reason.
- **Phase-1 leftovers closed here** (reviewed, deferred, each with a test):
  - The connection picker, the Search connection combo, the palette connection rows and the welcome cards grey out a document connection when the command needs SQL (`HasSqlScripts`), with the tooltip; the palette connection rows use the engine icon of `EngineIcon`.
  - The row tooltip of a read-only document connection no longer says "scripts refuse writes": it says `Read-only` and nothing about scripts.
  - Refusals of history entries, library scripts, Ctrl+O and Upgrade on a document connection (phase 1 added them untested) get theory cases.
  - New-connection dialog: switching DynamoDB, another kind, DynamoDB keeps the chosen AWS profile (a null-ignoring bridge for the Profile combo, as `SelectedAwsAuthOption` does).
  - The checkbox under the secret field says `Remove the saved secret access key` for a document connection (and keeps "Remove the saved password" for the others).
  - `ClaudeSettingsPage.cs:~36` row description cannot fire for a document connection (the row is filtered out; the guard is made explicit).
  - `ClaudeTools` `get_active_tab` does not name a document tab's connection or table (a test with an active document tab: the tool answers "not available").
  - `tools/UiShots/Program.cs` and `Program.cs` CA1416 warnings are left alone.
- **Docs:** `docs/dynamodb-iam.md` ships the read-only IAM policy: `dynamodb:ListTables`, `DescribeTable`, `DescribeTimeToLive`, `Query`, `Scan` (and, for phase 3, `PartiQLSelect`), plus the stricter variant that denies full table scans with a condition key. **Check the exact action and condition-key names against the AWS documentation** (fetch the pages, cite the URLs in the file); the spec asserts none of them. `docs/development.md` links it and records the session-file downgrade note of Task 9.

- [ ] **Step 1: Write failing tests** in `DisabledFeatureTests` (one theory row per line of the table and per leftover above, asserting the exact tooltip or disabled reason through the view-model source, not the pixel), `DynamoDbConnectionDialogTests` (`KindRoundTrip_KeepsTheProfile`, `SecretCheckbox_TextFollowsTheKind`), `DynamoDbTreeTests` (`ReadOnlyTooltip_DoesNotMentionScripts`).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter "DisabledFeatureTests|DynamoDbConnectionDialogTests|DynamoDbTreeTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the gates, the texts, the dialog changes and the docs.
- [ ] **Step 4: Run** the filter, then `dotnet build` and `dotnet test`. Expected: PASS. Run `dotnet run --project tools/UiShots -- <tmp> navigator-dynamodb,connection-dialog-dynamodb light` and `dark` once more: open the PNGs, nothing regressed.
- [ ] **Step 5: Commit** `feat(dynamodb): say why relational features are off, and the read-only IAM policy`.

## Planner's calls

1. **Items as `DocumentValue`, request and page records in Core (T1).** The SDK stays in one namespace; the whole tab is testable with a fake client.
2. **A separate `DocumentTabViewModel`, the existing `ResultGrid` (T6, T7).** `TableTabViewModel` is offset-paging, exact-count and edit-planning all through; the grid control is generic (`Columns` plus `object?[]` / `RowViewModel` rows).
3. **Typed text, not typed values, in the spec the UI edits (T5).** The planner types text with the key's declared type; filters carry an explicit `S` / `N` / `BOOL` choice so `"5"` is never guessed.
4. **The RCU estimate is size / 8 KB (T4).** The spec's formula and its own example disagree by 2x; the example and AWS's eventually-consistent definition agree with 8 KB.
5. **Unknown table size asks nothing (T4).** AWS always reports it; Local reports 0.
6. **The guard asks on every fresh first-page load (Apply, F5, filter change) and never on Next, Previous or a Query (T6).** "Once per tab per Scan" means once per Scan, not once per page.
7. **TTL through `DescribeTimeToLive`, best effort (T2).** The spec's Structure panel lists TTL while its phase 5 lists "TTL and Streams details": phase 2 shows the attribute and the stream view type only, a denied permission shows `unknown`.
8. **A new `ConnectionStage.AwsRequest` (T2).** `ResourceNotFound`, `ValidationException`, throttling and unclassified service errors read as "DynamoDB request: ...", not "Database connection failed:" (closes a phase-1 review note).
9. **`HasTableTabs` capability (T7).** "Go to table" and quick open need a flag that is true for the item browser while `HasSqlScripts` stays false.
10. **Saved tabs and the older build (T9).** The spec says an older build drops the tab; the code moves the whole session file aside. The plan keeps the behaviour and documents it, instead of working around the enum.
11. **No page cache (T6).** Previous re-reads the page: an item browser that silently shows stale data is worse than one read.
12. **Page size is a constant 100 (T6).** No setting in this phase.
13. **The item viewer follows the selected row (T8).** A modal viewer already exists (Alt+Enter); the side panel is the spec's "typed viewer in a side panel".
14. **Phase-1 follow-ups folded in where they touch the same code (T2, T11),** the rest of the review's deferred list stays deferred: retries multiplying the 15 s timeout (revisit with a real Scan on a slow link), the SSO exchange having no timeout, nested INI keys.

## Self-review

- **Spec coverage, phase 2 row** (`Tree (Tables, Keys, Indexes)`, `Structure panel`, `document tab view model`, `Scan / Query`, `cursor stack`, `item viewer`, `cost confirmation`, `restored-tab rule`, `disabled-feature tooltips`): T3, T8, T6 + T7, T5 + T6, T6, T8, T4 + T6, T9, T11. Plan-1 deferrals consumed: metadata cache and quick open for document tables (T10), the "not reachable yet" targets (`TabViewModel.cs:119`: T7, `QuickOpenScope.cs:47`: T10, `ProductionGuard.cs:10`: not wired into document tabs, no write exists; `GroupEditorDialog.axaml.cs:25`: unreachable, `HasGroups` false, covered by phase 1's test).
- **Spec, settings:** `ScanConfirmMegabytes` and `ReloadRestoredQueries` in Settings > Data (T4). The spec says "Settings > Data": no Data page existed, T4 creates it.
- **Spec, IAM policy snippet (decision 2):** T11, with the names checked against AWS documentation at writing time.
- **Not here by the brief:** PartiQL (phase 3), editing (phase 4), JSON / CSV export, MCP read, attribute sample (phase 5).
- **Placeholder scan:** no "TBD". The exact texts are spelled out. Implementer-owned discoveries (hook member types of `TableTabHooks`, the grid selection plumbing, the exact surfaces of the disabled-feature table, a byte formatter) are named as discoveries with the rule that decides them.
- **Type consistency across tasks:**
  - `DocumentValue` subtypes, `DocumentItem`, `TableDescription`, `KeyAttribute`, `IndexDescription`, `DocumentCursor`, `DocumentPageRequest`, `DocumentPage`, `KeyCondition`, `SortCondition`, `AttributeFilter`, `SortOp`, `FilterOp` (T1), used unchanged in T2, T5, T6, T8.
  - `DocumentMode` (T4), used in T5, T6.
  - `DocumentQuerySpec`, `DocumentSortSpec`, `DocumentFilterSpec`, `DocumentReadPlan`, `DocumentQueryError` (T5), used in T6 and persisted as `SavedDocumentQuery` (T9, same field set as text).
  - `DocumentSession.DescribeAsync(table, ct, forceRefresh)` (T3), used in T6.
  - `ConnectionStage.AwsRequest` (T2), used in T6 messages and tests.
  - `EngineCapabilities.HasTableTabs` (T7), used in T10.
- **Phase-1 tests this plan changes, on purpose:** `DynamoDbErrorsTests.Errors_Classify` "anything else" row (T2), `EngineCapabilitiesTests.DynamoDb_IsADocumentEngine_WithNoRelationalFeature` (T7), `DynamoDbTreeTests` `tree-pick-table` case and the metadata cache test (T10), `SettingsPagesTests` title lists (T4), the three fakes (T2).
- **Review Focus.** Each of the five lines names its test in its owning task (T2, T5, T6, T8, T9).
- **Proportion.** Code appears only for signatures, rule tables and exact texts. Hook shapes and view layouts are described by what they must show, since the neighbouring files decide the rest.
