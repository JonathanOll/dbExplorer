# DynamoDB PartiQL Tab (phase 3) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A user can open a PartiQL script tab on an Amazon DynamoDB connection, write `SELECT` statements with highlighting and completion (tables, indexes, key attributes), run the statement under the caret or the whole script, read the items in a grid, press "Load more" while the server returns a `NextToken`, and is warned (and, on a big table, asked) before a `SELECT` that scans the whole table. Nothing in this tab writes.

**Architecture:** A new `PartiQlTabViewModel` and `PartiQlTabView` next to `ScriptTabViewModel` (not a mode inside it, see Decision). All PartiQL logic is SDK-free Core code under `DbExplorer.Core.Scripting.PartiQl` (lexer, splitter, guard, scan detector, vocabulary, highlighter, completion, runner), unit-tested without a window. `IDocumentClient` gains `ExecutePartiQlAsync` (one `ExecuteStatement` call, one page, `NextToken` out). Results are `IResultTab`s over the existing `ResultGrid`. The cost guard is `ScanGuard` (phase 2), reused unchanged.

**Tech Stack:** .NET 10, Avalonia 11 + AvaloniaEdit, CommunityToolkit.Mvvm, xUnit (+ `Xunit.SkippableFact`, `Avalonia.Headless.XUnit`), `AWSSDK.DynamoDBv2` 4.1.0.4 (already referenced).

**Spec:** `docs/superpowers/specs/2026-12-02-dynamodb-support-design.md` ("Script tab (PartiQL)", "Disabled features", "Test strategy", phasing row 3, "Open decisions"); spike facts in `docs/superpowers/specs/2026-12-02-dynamodb-spike-report.md`. Earlier plans (done): `2026-12-02-dynamodb-foundation.md`, `2026-12-03-dynamodb-read-only-navigation.md`.

**Out of scope (separate plans):**
- Phase 4: `INSERT` / `UPDATE` / `DELETE` / `REPLACE`, production write confirmation, `BatchExecuteStatement`, transactions. Phase 3 refuses every non-read statement, also on a connection that is not read-only.
- Phase 5: JSON / CSV export of a PartiQL result, MCP, `?` parameter values UI, assume-role.
- Not here, on purpose: opening / saving `.partiql` files, plans, statistics, groups, "Explain with Claude", format, lint, hover / go to definition, multi-cursor, folding, parameters prompt, the typed item viewer inside a PartiQL result (cells are text).

## Decision: a separate tab, not a PartiQL mode in `ScriptTabViewModel`

1. `ScriptTabViewModel` (1403 lines + 10 partials) and `ScriptTabView` (639 lines + 8 partials) are built on a relational `Session`, `ScriptConnection`, `ScriptRunner`, `SqlCompletion`, `SqlHighlighter`, plans, statistics, groups, parameters, Claude, lint, format, hover and navigation: a mode would have to switch off a dozen features and abstract the runner, in the product's most used screen.
2. A new tab reuses what is already neutral: `TabViewModel`, `IResultTab`, `ResultGrid`, `ResultSetViewModel` / `ResultColumn`, `ScriptSplitter`'s `ScriptStatement` record, `CompletionItem`, `SqlSyntax` spans and the `SqlColorizer` brush plumbing (behind a small seam, T7), `ScriptSessionStore`, `ScanGuard`, `DocumentColumns`, `DocumentValueFormat`, the document-session hooks of `DocumentTabViewModel`.
3. The cost is a second small view and a few `is PartiQlTabViewModel` branches in `MainViewModel` (T9). The spec's "same tab shell" is honoured visually (same toolbar, editor, results strip, status), not by sharing a class. The CLAUDE.md rule "result tabs get a DataTemplate in `ScriptTabView.axaml`" is applied to `PartiQlTabView.axaml`; `docs/ui/README.md` says so (T12).

## Facts the plan is grounded in (checked in the code, 2026-12-05)

| Fact | Where |
| --- | --- |
| A script tab on a document connection is refused today: `RefusesScripts` says `NotAvailableTip` when `HasSqlScripts` is false | `ViewModels/MainViewModel.cs:343-367`, `TreeNodes.cs:144` (`NoScriptsTip`), `ConnectionTreeViewModel.cs:209`, `:910`, `Views/MainWindow.axaml:451` |
| `NoScriptsTip` also gates "Upgrade database" (menus and palette), so it cannot just be relaxed | `MainViewModel.cs:145-156`, `MainWindow.axaml:108,171,315`, `MainViewModel.Commands.Catalog.cs:548` |
| `EngineCapabilities.DynamoDb` has `HasSqlScripts: false`; relational kinds are built by `Relational(...)` | `Model/EngineCapabilities.cs:36-54` |
| The SQL lexer and highlighter throw for a non-relational kind (`DbKinds.NotRelational`) and are `internal`; they cannot lex PartiQL | `SqlLexer.cs:37-48`, `SqlHighlighter.cs:72-96`, `SqlHighlightVocabulary.cs:141-170` |
| The splitter, the guard and the runner take a `DbKind` / `Session` / `DbConnection`; `ScriptConnection` wraps a relational `Session` | `ScriptSplitter.cs:19-26`, `ReadOnlyGuard.cs:103-115`, `ScriptRunner.cs:52-100`, `ScriptConnection.cs:23-40` |
| `StatementResult` / `ResultSet` carry `object?[]` rows; `StatementResultViewModel` and `ResultSetViewModel` shape them for `ResultGrid` | `ScriptRunner.cs:9-27`, `StatementResultViewModel.cs:13-80` |
| `IResultTab` has no "more rows" notion; templates for result tabs sit in `ScriptTabView.axaml:67-89`, the statement template (with code-behind click handlers) at `:121-253` | `GridResultTab.cs:7-30` |
| A document connection's session is a `DocumentSession` (`Client`, `Tables`, cached `DescribeAsync`), found with `SessionManager.FindDocument` / opened with `GetOrOpenDocumentAsync`; the tab resolves it through `DocumentTabHooks.ResolveSessionAsync` | `Sessions/DocumentSession.cs:28-84`, `SessionManager.cs:67,96`, `DocumentTabHooks.cs`, `MainViewModel.Documents.cs:30-50`, `ConnectionTreeViewModel.cs:134` |
| `IDocumentClient` is the call surface (`ListTables`, `Test`, `Describe`, `ReadPage`); `IDocumentDriver` only makes clients. The spec's `ExecutePartiQlAsync` therefore goes on the client | `Documents/IDocumentClient.cs`, `IDocumentDriver.cs` |
| `ScanGuard.NeedsConfirmation(DocumentMode, size, thresholdMb)` and `ConfirmMessage(table, size, index)` are pure and reusable; the doc tab asks through `IDialogService.ConfirmAsync(ConfirmRequest(... Tone: Danger))` | `Documents/ScanGuard.cs:16-45`, `DocumentTabViewModel.Loading.cs:123-126` |
| Unsaved script text is kept per tab in `ScriptSessionStore` (`SavedScript(TabId, ConnectionId, Text, FilePath)`); saved tabs have a `SavedTabKind { Table, Script, Document }` | `Scripting/ScriptSessionStore.cs:11`, `Config/TabSessionStore.cs:9`, `MainViewModel.cs:415-441`, `:657-701`, `:756-764` |
| Tab-kind branches in the shell to extend: flush on tab change, persist, restore, close, reopen closed tab | `MainViewModel.cs:98-100`, `:303`, `:446`, `:700`, `:1077`, `:1169` |
| `MainShortcuts` resolves the `TableTab` scope for every tab that is not a `ScriptTabViewModel`: a PartiQL tab would get `F5` = table reload unless it is excluded | `Views/MainShortcuts.cs:39` |
| Script keys are resolved by `ScriptTabKeys.Resolve` (action ids `script.run-statement`, `script.run-all`, `script.stop`, `script.complete`, `script.toggle-comment`, `script.switch-pane`, `script.result-tab-N`) | `Views/ScriptTabKeys.cs:121-158` |
| `SqlColorizer` is bound to `SqlHighlighter.For(DbKind)` | `Views/SqlColorizer.cs:15-48` |
| The completion popup glue calls `SqlCompletion.Complete(text, caret, schema, kind, ...)` inside `ScriptTabView.Completion.cs`; `CompletionItem` and `ICompletionSchema` are Core types | `ScriptTabView.Completion.cs:98-237`, `SqlCompletion.cs:20-30` |
| Test fakes of `IDocumentClient`: App tests `TestSupport.cs:72`, Core tests `DocumentSessionManagerTests.cs:12`, UiShots `ObjectScenes.cs:71` (`SampleDocumentDriver`) | |
| Docs already announce PartiQL as "a later version" | `docs/dynamodb-iam.md:25,67` |

## Global Constraints

- `CLAUDE.md`:
  - Core has no UI and no Avalonia types. Logic in view models or Core, never in code-behind (code-behind: focus, scrolling, clipboard, the completion popup, hit tests; `async void` wrapped in try/catch).
  - Database work runs off the UI thread and honours cancellation. User statements have no automatic command timeout.
  - Files are LF. Comments say why. Conventional Commits, one topic per commit (`feat(dynamodb): ...`), each commit ends with the line `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
  - `dotnet build` then `dotnet test` green before each commit, then commit and push to `main` (no branch, no PR). `QuickOpenTests.Rank_FiveThousandItems_StaysFast` is timing-sensitive: rerun it alone before concluding.
  - Every behaviour change has a test in the matching project; a bug fix starts with a failing test.
  - A user-facing sentence goes in a `Release-note:` trailer (T10 only, the commit that makes the tab reachable).
- Start-up: no AWS SDK type reachable from anything the first frame executes (`AwsSdkIsolationTests`, `StartupAssembliesTests` stay green). The new Core types are SDK-free except inside `DbExplorer.Core.Documents.DynamoDb`. `PartiQlTabView` and AvaloniaEdit load lazily with the first PartiQL tab, as `ScriptTabView` does (`docs/ui/README.md` rule 8).
- Read-only phase: `ExecuteStatement` is called from `DynamoDbClient.ExecutePartiQlAsync` only, which is reached only after `PartiQlGuard` allowed the text. `DynamoDbClient.Run` stays the only way to call the SDK. Credentials rules of phase 1 stand.
- The guard is lexical and not a security boundary. The docs recommend a read-only IAM role (`docs/dynamodb-iam.md`).
- Numbers: `N` is the string AWS sent. Cells use `DocumentValueFormat.CellText`; never `decimal` / `double` / `BigInteger`.
- SDK v4 collections are `null` by default: test `IsLSet` / `IsMSet` / `!= null`, never `Count`; assign whole collections (AWSSDK2000).
- Cost and safety: nothing runs without a user action (no run on open, restore or completion). A restored PartiQL tab restores its text only. Completion and the live scan warning never connect and never read items; they use only what the session already holds (`Tables`, cached describes). Default page `Limit` = 100 items evaluated (constant, `PartiQlRunner.PageSize`). `ReturnConsumedCapacity = TOTAL`. "Load more" is one call per click, never a loop.
- UI rules (`docs/ui/README.md`): `{DynamicResource Dbx...}` tokens only; icons from `Styles/Icons.axaml`; one primary button per toolbar (Run); disabled = dimmed + tooltip (`ToolTip.ShowOnDisabled="True"`); icon-only buttons have a tooltip with the shortcut and an `AutomationProperties.Name`; keyboard focus visible; shortcuts come from `ShortcutText` / `ShortcutGesture`, never literals; the UI branches on `EngineCapabilities`, never on `Kind == DbKind.DynamoDb`.
- No new shortcut. The tab uses the existing `script.*` ids through `ScriptTabKeys.Resolve`; `ShortcutCatalog`, the flyout and `docs/shortcuts.md` only gain the sentence that they also apply to a PartiQL tab (T12).
- Texts (exact):
  - Scan warning band: `This SELECT has no condition on the partition key: it scans the whole table.`
  - Refusals (the result card, `Refused:` prefix like `StatementResultViewModel.RefusedPrefix`): `Refused: this connection is read-only, only SELECT and EXISTS statements run.` / `Refused: editing statements are not available yet, only SELECT and EXISTS run.` / `Refused: run one statement at a time.` / `Refused: this text is not a SELECT or EXISTS statement.` / `Refused: unterminated string or quoted name.`
  - Scan confirmation: `ScanGuard.ConfirmMessage` unchanged, buttons "Scan" (danger) and "Cancel" (default).
  - Page note: `{n} items · {x} ms · {rcu} RCU` then `· more available` when `NextToken` is present; an empty page with a token: `No item in this page, but the read is not finished. Load more reads the next page.`
  - Tooltips: Run `Run the statement at the cursor`, Run all `Run every statement`, Load more `Read the next page of this statement`; disabled tab entry: reuse `ConnectionNodeViewModel.NotAvailableTip`.
  - PartiQL facts the UI and docs must not contradict (spike): no aggregates, no `JOIN`, no text `LIMIT`, `ORDER BY` needs a `WHERE` on a key, a `SELECT` without a partition-key condition scans.

## Review Focus

- **The guard on hostile text.** `SELECT` hidden after comments, a string containing `; DELETE`, an `INSERT` after a blank line, any case, `EXISTS(...)` wrapping a write, a quoted identifier named `"DELETE"`, an unterminated string. Pinned in T3 (`PartiQlGuardTests`). The guard and the splitter must agree on what is a statement: a text refused as one unit must never be split into two allowed ones (T2 + T3 cross test `Splitter_Then_Guard_NeverAllowsWhatWholeTextRefuses`).
- **The scan detector's false "keyed".** A false "keyed" hides a costly scan; a false "scan" is only noise. Detector is conservative: `OR`, `NOT`, `<>`, `begins_with(pk, ...)`, `pk = otherAttribute`, a key name only inside a string or a comment, a sort-key-only condition all count as Scan. Pinned in T4.
- **`NextToken` handling.** A short or empty page with a token, a missing token at the end, a token that the server refuses (stale), Load more clicked twice quickly, the tab closed or the session closed mid-flight, Run again while a page is loading. Pinned in T6 and T8.
- **Session and connection lifetime.** Not connected (the first Run connects through the tree), connection removed or edited, disconnect while loading, table deleted since. Message with stage, no stale rows shown as fresh. Pinned in T8.
- **A relational path silently serving the tab, or the reverse.** F5 / table shortcuts on a PartiQL tab (`MainShortcuts.cs:39`), reload, search, history, group menus, plan menus must treat it as "not a script with plans". Pinned in T9.

---

## Task graph

| Step | Tasks | Order |
| --- | --- | --- |
| Capability and lexer | T0, T1 | T0 and T1 are independent: parallel |
| Core logic | T2, T3, T4, T5, T7a | T2, T3, T4 need T1; T5 (driver) and T7a (vocabulary, highlighter) are independent of each other and of T2-T4 apart from T1 for T7a: **run T2, T3, T4, T5, T7a in parallel** after T1 (T5 can start with T0/T1) |
| Run and completion | T6, T7b | T6 needs T3 + T5. T7b needs T1 + T7a |
| Tab | T8 | after T2, T3, T4, T6, T0 |
| Shell | T9 | after T8 |
| View | T10 | after T8, T7a, T7b (T9 can run alongside T10: separate files, but T10 flips the capability last) |
| Shots and docs | T11, T12 | T11 after T10; T12 drafted alongside, final after T11 |

Parallel groups for sub-agents (disjoint files, no shared edits): **A** = T0 + T1 + T5; **B** (after T1) = T2 + T3 + T4 + T7a; **C** = T6 + T7b; then T8 -> T9 / T10 -> T11 -> T12. T7a touches `SqlColorizer.cs` (seam) so it is the only task in B editing an existing App file.

## File structure

**Core, new** (`src/DbExplorer.Core/Scripting/PartiQl/`, namespace `DbExplorer.Core.Scripting.PartiQl`, SDK-free):
`PartiQlLexer.cs` (T1), `PartiQlSplitter.cs` (T2), `PartiQlGuard.cs` (T3), `PartiQlScanDetector.cs` (T4), `PartiQlRunner.cs` (T6), `PartiQlVocabulary.cs`, `PartiQlHighlighter.cs` (T7a), `PartiQlCompletion.cs` (T7b).
`src/DbExplorer.Core/Documents/PartiQlModels.cs` (`PartiQlRequest`, `PartiQlPage`) (T5).

**Core, modified:** `Model/EngineCapabilities.cs` (T0, T10); `Documents/IDocumentClient.cs`, `Documents/DynamoDb/DynamoDbClient.cs`, `DynamoDbRequests.cs`, `DynamoDbErrors.cs` (T5); `Sessions/DocumentSession.cs` (`TryGetDescription`, T4/T8); `Scripting/SqlHighlighter.cs` (implements the new `ILineHighlighter`, T7a).

**App, new** (`src/DbExplorer.App/`): `ViewModels/PartiQlTabViewModel.cs`, `PartiQlTabViewModel.Run.cs`, `PartiQlTabViewModel.Completion.cs`, `PartiQlTabHooks.cs`, `PartiQlResultTab.cs` (T8); `Views/PartiQlTabView.axaml(.cs)` (T10).

**App, modified:** `Views/SqlColorizer.cs` (T7a); `ViewModels/MainViewModel.cs`, `MainViewModel.Scripts.cs`, `TreeNodes.cs`, `ConnectionTreeViewModel.cs`, `MainViewModel.Commands.Catalog.cs`, `Views/MainShortcuts.cs`, `Views/MainWindow.axaml(.cs)` (tab template) (T9); `Model/EngineCapabilities.cs` flip (T10).

**Tools and docs:** `tools/UiShots/Program.cs` + `ObjectScenes.cs` scenes (T11); `docs/features.md`, `docs/scripts.md`, `docs/shortcuts.md`, `docs/dynamodb-iam.md`, `docs/development.md`, `docs/ui/README.md`, `docs/ui/after/` (T11, T12).

**Tests, Core** (`tests/DbExplorer.Core.Tests/`): `PartiQlLexerTests` (T1), `PartiQlSplitterTests` (T2), `PartiQlGuardTests` (T3), `PartiQlScanDetectorTests` (T4), `DynamoDbRequestsTests` (extended), `DynamoDbIntegrationTests` (extended, opt-in), fake clients (T5), `PartiQlRunnerTests` (T6), `PartiQlHighlighterTests`, `PartiQlCompletionTests` (T7), `EngineCapabilitiesTests` (T0).
**Tests, App** (`tests/DbExplorer.App.Tests/`): `PartiQlTabViewModelTests` (T8), `PartiQlShellTests` (T9), `PartiQlTabViewTests`, `SqlColorizerTests` (T7a unchanged + a PartiQL case) (T10), `ShortcutLabelsTests` (stay green).

---

## Task 0: Capability `HasPartiQl` (dark)

**Files:** Modify `src/DbExplorer.Core/Model/EngineCapabilities.cs`; Test `tests/DbExplorer.Core.Tests/EngineCapabilitiesTests.cs`.

- Add `bool HasPartiQl` to the record (after `HasSqlScripts`). Relational kinds: `false`. DynamoDb: `false` for now (T10 flips it, so everything lands dark).
- Test: the capability table has the new column for every `DbKind` (the existing enumerate-all-kinds test style); `HasSqlScripts && HasPartiQl` is never both true.
- [ ] Test, implement, `dotnet test`, commit `feat(dynamodb): HasPartiQl capability flag`.

## Task 1: PartiQL lexer (Core, SDK-free)

**Files:** Create `Scripting/PartiQl/PartiQlLexer.cs`; Test `PartiQlLexerTests.cs`.

**Interface:** `internal static class PartiQlLexer { List<PartiQlToken> Tokenize(string text) }` with `PartiQlTokenKind { Word, String, QuotedName, Parameter, Semicolon, Other }` and `PartiQlToken(Kind, Start, End, bool Unterminated)` (`End` exclusive). Whitespace and comments are skipped. Add `InternalsVisibleTo` already used by the Core tests (check `SqlLexer` is tested the same way).
- `'...'` string, `''` escapes a quote. `"..."` quoted name, `""` escapes a quote. Neither is ever inspected for keywords. No backslash escapes.
- `-- ...` to end of line (`\n` or `\r`); `/* ... */` block comment (not nested; verify against the AWS PartiQL page when writing, record the answer in the test names).
- `?` is `Parameter`. `;` is `Semicolon`. Everything else (`( ) [ ] { } < > << >> , . = <> != <= >= + - * /`, digits) is `Other`, one character each; a word is `[A-Za-z_][A-Za-z0-9_]*` plus any char above 0x7F (identifiers are free text; unquoted non-ASCII is a `Word` so the guard sees one token, not a gap).
- Unterminated string, quoted name or block comment runs to the end of the text and flags `Unterminated` (a comment is skipped but reported through `PartiQlLexResult.OpenComment`).

Tests (`PartiQlLexerTests`): strings with `;`, with `--`, with `''`; quoted names named like keywords (`"DELETE"`, `"Order"."GSI-1"`); `--` inside a string is not a comment; `/*` inside a quoted name; a block comment hiding `SELECT`; line comment ending at `\r` only; `?` inside a string is not a parameter; unterminated string / name / comment flagged; empty text, only comments; non-ASCII word; offsets are exact (a token's `Start..End` slices the text).
- [ ] Failing tests, implement, commit `feat(dynamodb): PartiQL lexer`.

## Task 2: PartiQL splitter

**Files:** Create `PartiQlSplitter.cs`; Test `PartiQlSplitterTests.cs`. Depends on T1.

**Interface:** `public static class PartiQlSplitter { IReadOnlyList<ScriptStatement> Split(string text); ScriptStatement? StatementAtCaret(string text, int offset); }` returning the existing `ScriptStatement(Text, Start, End)` (no `GO`, no `DELIMITER`, `IsBatch` always false).
- A statement ends at a `Semicolon` token or at a blank line (a line holding only white space) that is outside a string, quoted name, block comment **and outside open `(` `[` `{` brackets** (so a pretty-printed list of values never splits). Comment-only and empty fragments are dropped; comments in front of a statement belong to it, a trailing comment does not (as `ScriptSplitter`).
- `StatementAtCaret`: the statement containing the caret, or the one just before it when the caret sits right after its end / on the separator (as `ScriptSplitter.StatementAtCaret`, `ScriptSplitter.cs:152`).
- Runs only on tokens from T1: it never looks at raw text for `;`.

Tests: two statements on `;`; two on a blank line; a blank line inside a string (`'a\n\nb'`) and inside a `/* ... */` and inside `[ ... ]` does not split; `;` inside a string / quoted name / comment does not split; Windows line endings; a blank line made of spaces and tabs; trailing `;;`; comment-only script gives none; caret at start, middle, end, on the separator, in the blank gap; offsets map back to the original text; an unterminated string swallows the rest into one statement.
- [ ] Failing tests, implement, commit `feat(dynamodb): PartiQL statement splitter`.

## Task 3: PartiQL read-only guard

**Files:** Create `PartiQlGuard.cs`; Test `PartiQlGuardTests.cs`. Depends on T1.

**Interface:** `public static class PartiQlGuard { PartiQlVerdict Check(string statementText); }`, `PartiQlVerdict(bool Allowed, string? Refusal, PartiQlRefusal Reason)` with `PartiQlRefusal { None, NotSelect, MultipleStatements, Unterminated, Empty }`. The runner (T6) turns a verdict into the exact refusal texts above; the connection's read-only flag only changes the wording (phase 3 refuses writes either way).
- Allowed only if: the first significant token is the word `SELECT`, or `EXISTS` followed by `(` whose first token is `SELECT`; exactly one statement (no `Semicolon` token followed by more significant tokens; one trailing `;` is fine); nothing `Unterminated`; and **no unquoted word anywhere in the text is a write verb** (`INSERT`, `UPDATE`, `DELETE`, `REPLACE`, `UPSERT`, `REMOVE`, `SET`, `VALUE`, `VALUES`), so `EXISTS (SELECT ... ) ... DELETE` and data-modifying forms inside the parentheses are refused. A user whose attribute is named like a verb quotes it (`"set"`): the refusal text says so.
- Case-insensitive (ordinal, invariant culture; the Turkish `i` must not matter).
- Lexical only: documented in the class summary as not a security boundary.

Tests (hostile cases from the spec, each its own `[Fact]` or theory row): `SELECT` hidden after `-- x\n` and after `/* x */`; `SELECT * FROM "t" WHERE a = '; DELETE FROM "t"'` allowed (the verb is in a string); `INSERT` after a blank line (the splitter gives it as its own unit, guard refuses it; also the whole text refused when checked as one); `select`, `SeLeCt`, `delete`, `Insert`; `EXISTS(SELECT ...)` allowed, `EXISTS(DELETE FROM ...)` and `EXISTS(SELECT 1 FROM t) ; UPDATE t SET a=1 WHERE ...` refused; `SELECT * FROM "DELETE"` and `"update"` as quoted names allowed; unquoted `SELECT update FROM t` refused with the quoting hint; unterminated string `SELECT 'a; DELETE` refused as `Unterminated`; empty and comment-only refused as `Empty`; `UPDATE`, `REPLACE`, an unknown word (`EXPLAIN`, `CALL`), a leading `(`; two statements `SELECT 1; SELECT 2` refused as one run unit; non-ASCII look-alike letters; a NUL character inside the text refused.
- `Splitter_Then_Guard_NeverAllowsWhatWholeTextRefuses`: for a corpus of texts (the hostile ones above), if `Check(whole)` refuses, then at least one unit of `PartiQlSplitter.Split(whole)` is refused or the splitter returned a unit holding the refused part.
- [ ] Failing tests, implement, commit `feat(dynamodb): PartiQL read-only guard`.

## Task 4: Scan detection

**Files:** Create `PartiQlScanDetector.cs`; Modify `Sessions/DocumentSession.cs` (add `bool TryGetDescription(string table, out TableDescription description)`: the completed cached describe, never starts one); Test `PartiQlScanDetectorTests.cs`, `DocumentSessionDescribeTests.cs`. Depends on T1.

**Interface:** `public static class PartiQlScanDetector { PartiQlSource? SourceOf(string statement); ScanVerdict Analyze(string statement, TableDescription? description); }`.
- `SourceOf` finds the table and optional index of the first `FROM` (`"T"`, `"T"."I"`, unquoted `T`, with an optional `AS alias` / bare alias; an `EXISTS(SELECT ...)` wrapper is looked through). Used for completion (T7b) and describing (T8). `PartiQlSource(string Table, string? Index)`.
- `Analyze` returns `ScanVerdict { NotASelect, Keyed, Scan, Unknown }`. `Unknown` when the table has no description (never describes). The partition key is the table's, or the index's when `FROM "T"."I"`.
- Keyed when a **top-level conjunct** of the `WHERE` (split on `AND` at bracket depth 0; any top-level `OR` makes the whole `WHERE` a Scan; conjuncts inside parentheses are not top-level) is `<pk> = <literal or ?>` (either order) or `<pk> IN [ ... ]` / `IN ( ... )`, where `<pk>` is the partition key name, case sensitive, quoted or not, optionally prefixed by the alias. A `WHERE` that has only sort-key conditions, `<>`, `!=`, `<`, `>`, `BETWEEN`, `begins_with(pk, ...)`, `contains(...)`, `NOT ...`, `pk = otherAttribute`, `pk IS NULL` / `IS MISSING` is a Scan. No `WHERE`: Scan.

Tests: keyed `pk = 'a'`, `"pk" = 'a'`, `t.pk = ?`, `'a' = pk`, `pk IN ['a','b']`, `pk = 'a' AND sk > 3`, `(x = 1 OR y = 2) AND pk = 'a'`; scan: no `WHERE`, `sk = 3` only, `pk = 'a' OR pk = 'b'`, `NOT pk = 'a'`, `pk <> 'a'`, `begins_with(pk, 'a')`, `pk = other`, case mismatch `PK = 'a'` (names are case sensitive, so it is not the key: Scan), the text `pk = 'a'` only inside a string literal or a comment, `"my.pk" = 'a'` with a dotted key name; index: `FROM "T"."I" WHERE gpk = 'x'` keyed on the index key, `WHERE pk = 'a'` on the index is a Scan; `Unknown` without a description; `NotASelect` for `UPDATE ...`; `EXISTS(SELECT ... WHERE pk = 'a')` keyed; a malformed statement never throws (`Unknown`).
- [ ] Failing tests, implement, commit `feat(dynamodb): PartiQL scan detection`.

## Task 5: Driver `ExecuteStatement` with `NextToken`

**Files:** Create `Documents/PartiQlModels.cs`; Modify `Documents/IDocumentClient.cs`, `Documents/DynamoDb/DynamoDbClient.cs`, `DynamoDbRequests.cs`, `DynamoDbErrors.cs`; fakes: `tests/DbExplorer.App.Tests/TestSupport.cs:72`, `tests/DbExplorer.Core.Tests/DocumentSessionManagerTests.cs:12`, `tools/UiShots/ObjectScenes.cs:71`; Test `DynamoDbRequestsTests.cs`, `DynamoDbErrorsTests.cs`, `DynamoDbIntegrationTests.cs`.

**Interfaces:**
- SDK-free: `public sealed record PartiQlRequest(string Statement, string? NextToken, int Limit)`; `public sealed record PartiQlPage(IReadOnlyList<DocumentItem> Items, string? NextToken, double? ConsumedCapacity)`.
- `IDocumentClient.Task<PartiQlPage> ExecutePartiQlAsync(PartiQlRequest request, CancellationToken ct)`: one call, no loop. A page may be empty or short with a token (spike); the end is an absent token.
- `DynamoDbRequests.BuildExecuteStatement(PartiQlRequest)` (internal): `Statement`, `NextToken` only when non-empty, `Limit`, `ReturnConsumedCapacity = TOTAL`, `ConsistentRead` left default, no `Parameters` (phase 3 refuses `?`, see below).
- `DynamoDbClient.ExecutePartiQlAsync` goes through `Run(..., "ExecuteStatement", ct)`. Errors: `ValidationException` (syntax, `ORDER BY` without `WHERE`, aggregates, bad token) becomes a message that starts `PartiQL: ` and keeps the server text; `AccessDeniedException` names `dynamodb:PartiQLSelect` and the table; `ResourceNotFoundException` names the table; throttling is named.

Tests: request builder sets the five fields and omits an empty token; `Limit` is passed; error classification of the four cases (`DynamoDbErrorsTests`); opt-in integration (skipped without `DBX_DYNAMODB`, throw-away table, `127.0.0.1`): select by key, scan, `Limit` 1 returns a `NextToken` and the second call returns the next item and finally no token, a syntax error gives `PartiQL: ...`, `ORDER BY` without `WHERE` is refused by the server, a reserved word as attribute only works quoted, a statement on a missing table. Do not assert Local-specific behaviour (`Limit` is honoured by 3.3.2 though the docs say not; the test asserts only "at most Limit items" and "token eventually absent").
- Fakes gain a scripted queue of `PartiQlPage`s and record the requests they received; the UiShots sample client returns canned items.
- [ ] Failing tests, implement, `dotnet test`, commit `feat(dynamodb): ExecuteStatement with NextToken on the document client`.

## Task 6: PartiQL runner (Core, pure over `IDocumentClient`)

**Files:** Create `Scripting/PartiQl/PartiQlRunner.cs`; Test `PartiQlRunnerTests.cs`. Depends on T3, T5.

**Interface:** `public static class PartiQlRunner { const int PageSize = 100; Task<PartiQlStatementResult> ExecuteAsync(IDocumentClient client, ScriptStatement statement, PartiQlOptions options, string? nextToken, CancellationToken ct); }` with `PartiQlOptions(bool ReadOnly)` and `PartiQlStatementResult(ScriptStatement Statement, IReadOnlyList<DocumentItem> Items, string? NextToken, double? ConsumedCapacity, TimeSpan Duration, string? Error, bool Refused)`.
- Order: guard first (T3); a refused statement never reaches the client (a counting fake proves it); text with a `Parameter` token is refused (`Refused: parameters (?) are not supported yet.`); then `client.ExecutePartiQlAsync(new PartiQlRequest(text, nextToken, PageSize))`. A failure becomes `Error` (message from T5), never an exception; cancellation propagates as `OperationCanceledException` (the VM handles it quietly, as `ScriptRunner`).
- `Duration` measured with `Stopwatch`.

Tests (fake client): allowed statement sends exactly the text and `Limit` 100; refused write sends nothing (read-only and not read-only give the two wordings); `?` refused; a page with items and a token, an **empty page with a token**, a last page with no token; a client exception becomes `Error` and `Refused` is false; cancellation mid-call throws `OperationCanceledException`; `nextToken` is forwarded unchanged; a stale token error surfaces as `Error`.
- [ ] Failing tests, implement, commit `feat(dynamodb): PartiQL runner over the document client`.

## Task 7: Vocabulary, highlighting and completion

**7a (parallel group B).** Files: Create `PartiQlVocabulary.cs`, `PartiQlHighlighter.cs`; Modify `Scripting/SqlHighlighter.cs` (implements a new `ILineHighlighter` with the existing `Highlight(line, state, spans)` shape, no behaviour change), `src/DbExplorer.App/Views/SqlColorizer.cs` (holds an `ILineHighlighter`; `Kind` setter still selects `SqlHighlighter.For(kind)`; new `Highlighter` setter for PartiQL); Test `PartiQlHighlighterTests.cs`, existing `SqlColorizerTests` stay unchanged and green.
- `PartiQlHighlighter` uses the same `SqlLineState` / `SqlSyntax` / `SqlSyntaxSpan` types so the brush mapping and the cache of `SqlColorizer` are reused. Line states carry an open block comment, an open string and an open quoted name across lines. Strings -> `String`, quoted names -> `Identifier`, comments -> `Comment`, keywords -> `Keyword`, functions -> `Function`, `?` -> `Variable`, digits -> `Number`, operators -> `Operator`.
- `PartiQlVocabulary`: keywords `SELECT FROM WHERE AND OR NOT IN BETWEEN IS NULL MISSING ORDER BY ASC DESC AS EXISTS` plus the write words that phase 4 will run (`INSERT INTO VALUE UPDATE SET REMOVE DELETE REPLACE UPSERT`) so they colour even though phase 3 refuses them; functions `begins_with contains attribute_type size exists missing`. Check every name against the AWS PartiQL reference when writing and keep the page URL in a comment.
- Tests: a line with a string holding `--`; quoted name with `""`; block comment across three lines then code; `?`; keyword case-insensitive; a word named like a keyword inside quotes is `Identifier`; a state carried over a line break; empty line; SQL highlighter results unchanged (existing tests).

**7b (group C).** Files: Create `PartiQlCompletion.cs`; Test `PartiQlCompletionTests.cs`. Depends on T1, T4 (`SourceOf`), 7a.
- `public static class PartiQlCompletion { IReadOnlyList<CompletionItem> Complete(string text, int caret, IPartiQlSchema? schema, int max = 200); }` with `IPartiQlSchema { IReadOnlyList<string> Tables; IReadOnlyList<string>? IndexesOf(string table); IReadOnlyList<string>? KeyAttributesOf(string table, string? index); }`. Returns `CompletionItem` (`SqlCompletion.cs:20`) so the popup glue can be shared; text to insert is always the quoted form (`"Orders"`), a quote the user already typed is replaced, not doubled.
- Contexts (from T1 tokens before the caret, statement found with T2): after `FROM` -> table names; after `FROM "T".` -> indexes of T; after `SELECT` / `WHERE` / `AND` / `OR` / `ORDER BY` with a table in `FROM` -> key attributes of that table (or index) that are **already cached**, then functions and keywords; elsewhere -> keywords. Never inside a string, a comment, or an unterminated quoted name that is not a name being typed. Prefix filter is case-insensitive ordinal-ignore-case; table names themselves are case sensitive on insert.
- No network and no describe: `IPartiQlSchema` is implemented in the App over `DocumentSession.Tables` and `TryGetDescription` (T4).
- Tests: table list after `FROM `; prefix `"Or` completes `"Orders"` and does not duplicate the quote; index list after `"Orders".`; key attributes appear only when the schema knows them, never when `KeyAttributesOf` returns null; table name containing `.` and `-`; caret inside a string and inside a comment returns nothing; caret in the second statement ignores the first statement's `FROM`; max cap; keyword fallback; unterminated quote at the caret.
- [ ] Failing tests, implement 7a then 7b, commits `feat(dynamodb): PartiQL highlighting` and `feat(dynamodb): PartiQL completion`.

## Task 8: `PartiQlTabViewModel` and result tab

**Files:** Create `ViewModels/PartiQlTabViewModel.cs`, `.Run.cs`, `.Completion.cs`, `PartiQlTabHooks.cs`, `PartiQlResultTab.cs`; Test `PartiQlTabViewModelTests.cs` (fake `IDocumentClient` / `FakeDocumentDriver`, no window). Depends on T0, T2, T3, T4, T6.

**Interfaces:**
- `PartiQlTabHooks(Func<ConnectionConfig, CancellationToken, Task<DocumentSession>> ResolveSessionAsync, Func<Guid, DocumentSession?> FindSession, IDialogService Dialogs, StatusModel? Status = null, ScriptSessionStore? Store = null)`: the same shape as `DocumentTabHooks` (`DocumentTabHooks.cs`) plus `FindSession` (completion and the live warning never connect) and the store.
- `PartiQlTabViewModel : TabViewModel`: `Connection`, `Text`, `CaretOffset`, `SelectionStart/Length`, `IsBusy`, `ResultTabs` (`ObservableCollection<IResultTab>`), `SelectedResultTab`, `ScanWarning` (string?, for the band), `ReadOnly` / environment info as in `DocumentTabViewModel`, `Title` ("PartiQL 1"), commands `RunStatementCommand` (caret / selection), `RunScriptCommand`, `CancelCommand`, `LoadMoreCommand` (on the result tab), `Close()`, `FlushPersist()`. Persists `Text` through `ScriptSessionStore` like `ScriptTabViewModel` (same `SavedScript`, same debounce), `FilePath` is always null.
- `PartiQlResultTab : ObservableObject, IResultTab`: `Header` (`1 · SELECT … FROM "orders"` like `StatementResultViewModel`), `HasError`, `ShowOk`, `IsBlocked` (refused: lock icon), `Columns` (`ResultColumn`s from a `DocumentColumns` that grows with each page), `Rows` (`ObservableCollection<object?[]>`, cell = `DocumentValueFormat.CellText(value, MaxCellLength)`; a missing attribute is `null`, a `NULL` value shows `NULL`), `StatusText`, `HasMore`, `LoadMoreCommand`, `IsLoadingMore`, `ErrorText`, `StatementText`, offsets for "Go to statement".

**Behaviour:**
- Run: split (T2); for each statement in order: describe the `FROM` table through `session.DescribeAsync` (cached, metadata only; a failure leaves the verdict `Unknown`); `PartiQlScanDetector.Analyze`; on `Scan` for a non-refused SELECT, `ScanGuard.NeedsConfirmation(DocumentMode.Scan, description.SizeBytes, SettingsService.Instance.Current.Data.ScanConfirmMegabytes)` then `Dialogs.ConfirmAsync(ConfirmRequest("Scan table", ScanGuard.ConfirmMessage(table, size, index), "Scan", Tone: Danger))`; asks once per statement per run, never for "Load more" (the first page was confirmed). Declined: a result tab that says `Not run: the scan was not confirmed.` and the run stops. Then `PartiQlRunner.ExecuteAsync`. Stop at the first error or refusal (as `ScriptRunner`). One `PartiQlResultTab` per statement. Run replaces the previous tabs.
- Live warning: while typing (debounced 300 ms, on the UI-free VM timer used by the SQL tab's lint, `ScriptTabViewModel.Lint.cs`), analyse the statement at the caret with the **cached** description only (`TryGetDescription` through `FindSession`); `Scan` sets `ScanWarning` to the exact text; `Keyed`, `Unknown`, `NotASelect`, no session: null. No connection, no describe, no read.
- Load more: `PartiQlRunner.ExecuteAsync(client, statement, options, token)`, rows appended, columns grown, `HasMore` updated; a second click while loading is ignored; if the tab or session closed meanwhile: no-op with a status message.
- Connection: first Run connects through `ResolveSessionAsync` (the tree's `EnsureDocumentConnectedAsync`); failure gives an error result tab with the stage message and nothing else. Cancel cancels the in-flight call and ends quietly.
- Read-only: `Connection.ReadOnly` changes only the refusal wording (T6).

Tests: run one statement shows items and `HasMore`; two statements, the second refused: first ok, second blocked, run stops; error stops the run; empty page with token keeps `HasMore` and says so; Load more appends and finishes on a null token; Load more twice quickly sends one request; Run again during a page cancels and replaces; scan on a big table asks once, declining stops, small table and Keyed ask nothing, `Unknown` asks nothing; confirmation text equals `ScanGuard.ConfirmMessage`; live warning exact text and cleared when the statement gains `pk = ...`; no warning without a cached description; completion and the warning never call `ResolveSessionAsync` (counting hook); session closed mid-flight; connection removed (`Restore_ConnectionRemoved`-style); cancellation leaves no tab; restored text survives through the store; columns grow across pages without reordering; 38-digit and `1E+125` numbers in cells unchanged.
- [ ] Failing tests, implement in slices (result tab, run, live warning, load more), commit `feat(dynamodb): PartiQL tab view model`.

## Task 9: Shell wiring (opens, restores, closes)

**Files:** Modify `ViewModels/MainViewModel.cs`, `MainViewModel.Scripts.cs`, `TreeNodes.cs`, `ConnectionTreeViewModel.cs`, `MainViewModel.Commands.Catalog.cs`, `Views/MainShortcuts.cs`, `Views/MainWindow.axaml` (tab `DataTemplate`, menus); Test `PartiQlShellTests.cs`. Depends on T8. The capability stays false until T10, so this commit is dark.

- Split the gate: `NoNewScriptTip` = `HasSqlScripts || HasPartiQl ? null : NotAvailableTip(kind)` for "New script", "Open script file", the welcome card, tree "New SQL script" and the palette; `NoScriptsTip` keeps its meaning (SQL scripts) for Upgrade (`MainViewModel.cs:145`, `MainWindow.axaml:108,171,315`, `Commands.Catalog.cs:548`). The label of the command for a PartiQL-only connection reads "New PartiQL script" through the same `ConnectionNodeViewModel` property that gives the tooltip (the command id `file.new-script` and its shortcut do not change).
- `NewScript` (`MainViewModel.cs:343`): when the capability has `HasPartiQl` and not `HasSqlScripts`, create a `PartiQlTabViewModel` (`CreatePartiQlTab`, next to `CreateScriptTab` `:756`, `PartiQlTabHooks` built next to `DocumentHooks()` `MainViewModel.Documents.cs:30`). `RefusesScripts` (`:365`) uses `NoNewScriptTip`. Open script file keeps refusing for a PartiQL-only connection with "Not available for DynamoDB." (no files in v1).
- Restore: `RestoreScripts` (`:415`) and `CreateRestoredScript` (`:657`) pick the tab class from the connection's capability; saved tab kind `Script` is reused (no new `SavedTabKind`, so older builds keep ignoring it as an unknown connection kind is already dropped). `PersistScripts` (`:446`), the tab-change flush (`:303`), `CloseTab` (`:1077`), saved state (`:700`) and `ClosedScript` reopen (`:1169`) handle both classes through a small `IScriptText` seam or a pattern match; no behaviour change for SQL tabs.
- `MainShortcuts.cs:39`: `main.ActiveTab is not (ScriptTabViewModel or PartiQlTabViewModel)`; `ActiveScript` / `HasActiveScript` (`:98-100`) stay SQL only so plan and statistics menus say "Open a script tab first" ... `ActiveTabPlanTip` gives "DynamoDB provides no execution plan." for a PartiQL tab (spec table), as it does for a document tab (`MainViewModel.cs:137`).
- Search: `OpenScriptSources` (`MainViewModel.Search.cs:50`) lists PartiQL tab texts too (scope Scripts), or stays SQL only: decide in the task and test it; default SQL only, tab text not searched.

Tests: with a fake capability on, `NewScript` on a DynamoDB connection opens a PartiQL tab, on SQLite a script tab (unchanged); with it off (T9 as committed) the tab is still refused with the same tooltip and status message; Upgrade menu tip unchanged; `F5` on a PartiQL tab does not trigger `table.reload`; restore recreates the right class with its text and does not connect or run; close then reopen closed tab; plan menus on a PartiQL tab show the spec tooltip; existing `DocumentShellTests`, `ScriptTabViewModelTests` stay green.
- [ ] Failing tests, implement, commit `feat(dynamodb): open, restore and close PartiQL tabs`.

## Task 10: `PartiQlTabView` and flip the capability

**Files:** Create `Views/PartiQlTabView.axaml`, `PartiQlTabView.axaml.cs`; Modify `Model/EngineCapabilities.cs` (`HasPartiQl: true` for DynamoDb); Test `PartiQlTabViewTests.cs` (`[AvaloniaFact]`). Depends on T8, T7a, T7b, T9.

Layout (rules in `docs/ui/README.md`, "Script tab"): a `banner` strip for the production / read-only line (as `DocumentTabView`); one-row toolbar: **Run** (accent, `ShortcutText 'Run the statement at the cursor', script.run-statement`), "Run all" (secondary), Stop and elapsed time only while busy, connection badge + read-only badge, a "shortcuts" flyout button that lists the `script.*` keys that apply. Under it the `banner warn` band bound to `ScanWarning` (icon `IconWarning`; nothing else, no button). `ae:TextEditor` (line numbers, the AvaloniaEdit theme included inside this view as in `ScriptTabView.axaml:11`, `DbxEditorFont` / `DbxEditorFontSize` tokens, `SqlColorizer` with the PartiQL highlighter, brushes from the same `DbxSyntax*` tokens). Splitter. Result strip: `TabControl` with `DbxSubTabControl` over `ResultTabs`; the `DataTemplate` for `PartiQlResultTab` holds the grid (`views:ResultGrid`, read-only, no client sort), the result line (`StatusText`, then the secondary **Load more** button `IsVisible="{Binding HasMore}"`, disabled with a tooltip while loading) and the error card (message, "Go to statement", "Copy"; a blocked statement keeps the amber band with a lock like the SQL tab). Empty results state: icon + `Press Ctrl+Enter to run the statement at the cursor.` (key text from `ShortcutText`). Wide `Rows` use the grid's own virtualisation.
- Code-behind only: focus (`F6` switch pane), the completion popup (the same `CompletionWindow` use as `ScriptTabView.Completion.cs`, filled from `PartiQlCompletion` with the App-side `IPartiQlSchema`; trigger on `"`, `.`, a letter after `FROM` and `Ctrl+Space`, limit 200), `ScriptTabKeys.Resolve` for the subset `run-statement`, `run-all`, `stop`, `complete`, `toggle-comment` (`--`), `switch-pane`, `result-tab-N`, the line-edit and zoom keys that only touch the text; `async void` handlers in try/catch.
- Tab strip: type icon `IconScript`, header text "PartiQL N", colour chip and lock like other tabs (`TabViewModel.IconKey`); the `DataTemplate` for `PartiQlTabViewModel` is added in `MainWindow.axaml` next to the document tab's.
- Flip `HasPartiQl: true` for `DynamoDb` and update `EngineCapabilitiesTests` and `ConnectionNodeViewModel` tooltips; the commit carries `Release-note: You can now run PartiQL SELECT statements on Amazon DynamoDB connections.`

Tests: view builds with a view model and shows toolbar, band (hidden then visible with `ScanWarning`), editor and strip; Run button is the only `accent` button; Load more shows only with `HasMore`; every icon-only button has tooltip and automation name; light and dark resources resolve (no hex colour in the axaml: a grep test like the other views' if one exists); `Ctrl+Enter` / `F5` / `Esc` call the commands; completion popup opens on `FROM "` with a fake schema; typing in a string does not open it; no `AWSSDK` assembly is loaded by creating the view (`StartupAssembliesTests` stay green).
- [ ] Failing tests, implement, `dotnet test`, commit `feat(dynamodb): PartiQL script tab`.

## Task 11: UiShots scenes

**Files:** Modify `tools/UiShots/Program.cs` (scene list), `tools/UiShots/ObjectScenes.cs` (sample data on `SampleDocumentDriver`); outputs `docs/ui/after/partiql-*.png`. Depends on T10.

- Scenes: `partiql-tab` (a keyed SELECT with 5 items incl. a map and a NULL cell, highlighting and the status line), `partiql-scan-warning` (the amber band over a `SELECT * FROM "orders"`), `partiql-load-more` (a page with `· more available` and the Load more button), `partiql-error` (a `PartiQL:` validation error card) and `partiql-scan-confirm` (the danger confirmation, Cancel focused).
- Run `dotnet run --project tools/UiShots -- docs/ui/after partiql-tab,partiql-scan-warning,partiql-load-more,partiql-error,partiql-scan-confirm light` then `dark`; open every PNG and look: contrast, no clipped text, focus ring visible, band wording exact, 125 % check through the existing `script-settings` approach for one scene.
- [ ] Commit `docs(ui): PartiQL tab scenes`.

## Task 12: Docs

**Files:** Modify `docs/features.md` (DynamoDB section: PartiQL tab, what runs and what is refused), `docs/scripts.md` (a "PartiQL on DynamoDB" section: splitting on `;` and blank lines, one statement per run unit, `?` not supported yet, scan warning, Load more, the engine facts: no aggregates, no `JOIN`, no `LIMIT`, `ORDER BY` needs a key `WHERE`), `docs/shortcuts.md` (the `script.*` keys also apply to a PartiQL tab; no new row), `docs/dynamodb-iam.md` (`:25` and `:67` say PartiQL runs now: `dynamodb:PartiQLSelect` is needed, drop "a later version"; keep the `FullTableScan` variant and add that the tab shows the AWS message when the policy denies a scan), `docs/development.md` (the new integration cases under `DBX_DYNAMODB`), `docs/ui/README.md` (a "PartiQL tab" component entry after "Document table tab", the five scenes in the list, the sentence that its result template lives in `PartiQlTabView.axaml`, `NoNewScriptTip` in the NotAvailable list), `docs/limitations.md` if it lists DynamoDB.
- Check `ShortcutCatalog` and the script shortcuts flyout text mention PartiQL (T10 flyout) so the three places agree; `ShortcutLabelsTests` green.
- [ ] `dotnet build`, `dotnet test`, commit `docs(dynamodb): PartiQL tab`.

## Final verification (orchestrator, after T12)

`dotnet build`, `dotnet test` (rerun `QuickOpenTests.Rank_FiveThousandItems_StaysFast` alone if it is the only failure), `scripts/measure-startup.ps1` unchanged within noise (the tab is lazy), the opt-in integration run against DynamoDB Local (`DBX_DYNAMODB=http://127.0.0.1:8000`), then a manual check on a real account before release: a keyed `SELECT`, a scan on a table past the threshold, `Limit` and `NextToken` paging, a statement denied by the read-only policy, an expired SSO sign-in message on Run.

## Open questions for the user (defaults chosen, the plan assumes them)

1. **Files**: v1 has no Save / Open for a PartiQL script (text survives restart through the session store; closing a tab can be undone by "Reopen closed tab"). Add `.partiql` files now? Default: no.
2. **Parameters**: `?` is lexed but a statement containing it is refused in v1. Reuse the SQL tab's parameter prompt later? Default: later (phase 5).
3. **Writes on a non-read-only connection**: phase 3 refuses every non-`SELECT`/`EXISTS` statement even when the connection allows writes (they arrive in phase 4 with the production confirmation). Default: yes, refuse.
4. **Search in scripts** (`Ctrl+Alt+F`, scope Scripts) ignores PartiQL tabs in v1. Default: yes.
5. **`OR` on the partition key** is reported as a scan (conservative; a false warning is harmless, a missed one is not). To be confirmed against a real account in the manual check.
