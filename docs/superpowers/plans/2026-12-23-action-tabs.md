# Action Tabs Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use `- [ ]`.

**Goal:** Claude opens a tab of buttons that run its SQL on several databases; the tab saves to a file.

**Architecture:** Core holds the file format and the MCP tool; the app adds an `ActionTabViewModel` tab that reuses
`ScriptRunner`, `ProductionGuard` and `ResultGrid`.

**Tech Stack:** .NET 10, Avalonia 11, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-23-action-tabs-design.md`

## Global Constraints

- Root `CLAUDE.md` and `docs/ui/README.md` apply: logic in view models or Core, no hex colours, tooltips and
  `AutomationProperties.Name`, shortcuts declared in all three places, LF files.
- `dotnet build` then `dotnet test` green before each commit; Conventional Commits, straight to `main`.

## Review Focus

- A hand-edited or hostile `.dbxactions` file (not JSON, `null` actions, huge, 500 cards, control characters): refused
  or sanitised, never a crash.
- A connection edited or deleted while the tab is open: the click uses the saved config, or the card says why.
- Double click on Run, tab closed while running: one run, cancelled on close.
- SQL that hides a write (`SELECT ... INTO`, CTE with `DELETE`, procedure call) asks for confirmation.
- The same file opened twice focuses the open tab.

### Task 1: Core: file format and MCP tool

**Files:** create `Core/Scripting/ActionSheet.cs`, `tests/DbExplorer.Core.Tests/ActionSheetTests.cs`; modify
`Core/Claude/{ClaudeToolCatalog,ClaudeTools,ClaudeArguments,ClaudeBridge}.cs`, `ClaudeToolsTests.cs`,
`ClaudeBridgeStartTests.cs`.

**Produces:**
- `record ActionCard(string Label, string? Description, Guid ConnectionId, string ConnectionName, string Sql)`
- `record ActionSheet(string Title, IReadOnlyList<ActionCard> Actions)`
- `static class ActionSheetFile { const string Extension = ".dbxactions"; const int MaxActions = 20; const int MaxFileBytes = 4_000_000; static bool IsActionFile(string path); static string Serialize(ActionSheet s); static ActionSheet Parse(string json); }` (`Parse` throws `FormatException` with a readable message)
- `record ClaudeAction(Guid ConnectionId, string Label, string? Description, string Sql)`; `ClaudeAppRequest` gains
  `IReadOnlyList<ClaudeAction>? Actions = null`; op `ClaudeAppRequest.OpenActions = "open_actions"`; tool
  `ClaudeToolCatalog.OpenActions = "open_action_tab"`.

- [ ] Tests first: round trip; `Parse` refuses non-JSON, unknown version, no actions, 21 actions, a card without sql;
  tool sends the actions with resolved connection ids; refuses production / hidden / unknown connection, unknown field in
  an action, non-array, empty, oversize message; bridge starts the app for `open_actions`.
- [ ] Implement, `dotnet test`, commit `feat(claude): open_action_tab tool and action file format`.

### Task 2: App: the action tab

**Files:** create `App/ViewModels/{ActionTabViewModel,ActionCardViewModel}.cs`, `App/Views/ActionTabView.axaml(.cs)`,
`tests/DbExplorer.App.Tests/ActionTabTests.cs`; modify `MainViewModel.Claude.cs`, `MainViewModel.cs` (close cancels
runs), `App.axaml`, `ClaudeIntegrationTests.cs`.

**Consumes:** Task 1 types. **Produces:**
- `ActionTabViewModel : TabViewModel` with `ObservableCollection<ActionCardViewModel> Cards`, `string Title`,
  `string? FilePath`, `ActionSheet ToSheet()`, `void CancelRuns()`.
- `MainViewModel.OpenActionSheet(ActionSheet sheet, string? filePath) : ActionTabViewModel?` (matches connections by id,
  else unique name; null + status message when none resolves).

- [ ] Tests first on real SQLite files: nothing runs on open; read card runs without confirm and fills results; write
  card asks, refusal runs nothing, approval writes; read-only connection refused; deleted connection disables the card;
  two cards on two databases; Claude request opens the tab.
- [ ] Implement per the spec's "The tab" section; `dotnet test`; commit `feat(actions): tab of buttons that run SQL`.

### Task 3: App: save and reopen

**Files:** modify `ScriptLibrary.cs`, `ScriptTreeNodes.cs` / `ConnectionTreeViewModel.Scripts.cs`, `ScriptFiles.cs`,
`IScriptFiles` and its fakes, `MainViewModel.{cs,Scripts.cs}`, `MainShortcuts.cs`, `ShortcutCatalog`,
`docs/shortcuts.md`, `MainWindow.axaml`, `ActionTabViewModel.cs`; tests in both projects.

**Consumes:** Task 2. **Produces:** `ActionTabViewModel.SaveAsync()` / `SaveAsAsync()`, commands `SaveCommand`,
`SaveAsCommand`.

- [ ] Tests first: save then reopen gives the same sheet; Ctrl+S / File menu act on the action tab; unsaved close asks;
  library lists the file; recent and open-by-path open an action tab; same file twice focuses; session restore and
  reopen closed tab bring a saved one back; a broken file opens nothing and reports.
- [ ] Implement per the spec's "Files" section; `dotnet test`; commit `feat(actions): save action tabs to files`.

### Task 4: Docs, screenshots, review

- [ ] Update `docs/claude-code.md` (tool table, safety) and `docs/scripts.md`.
- [ ] UiShots scene `action-tab`, check light and dark, save to `docs/ui/after/`.
- [ ] Code review of the whole diff, fix findings, `dotnet test`, commit, push.
