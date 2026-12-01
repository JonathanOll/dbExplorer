# Ctrl+click on a view opens its data: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. Steps use checkbox syntax.

**Goal:** Ctrl+click on a view name in the script editor opens the view's data tab; F12 and the menu keep opening its definition.

**Architecture:** One optional parameter on `ScriptTabViewModel.GoToDefinitionAsync`; the Ctrl+click handler in the view passes it.

**Tech Stack:** .NET 10, Avalonia 11 (headless tests), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-01-ctrl-click-view-data-design.md`

## Global Constraints

- Repo rules in `CLAUDE.md`: logic in the view model, code-behind only for visuals; LF files; comments say why.
- Shortcuts agree in three places: `ShortcutCatalog`, the script shortcuts flyout (`ScriptTabKeys`), `docs/shortcuts.md`.
- Build/test from repo root: `dotnet build` then `dotnet test` (`QuickOpenTests.Rank_FiveThousandItems_StaysFast` is timing-sensitive: rerun alone if it fails only in the full run).

## Review Focus

- Ctrl+click on a name that does not resolve (keyword, whitespace): must still fall through to AvaloniaEdit word selection.
- Ctrl+click on a column, routine, alias, CTE: unchanged (same target as F12).
- Ctrl+click on a view when the script tab has no session yet: still connects, then opens the data.

## Task 1: Ctrl+click opens a view's data

**Files:**
- Modify: `src/DbExplorer.App/ViewModels/ScriptTabViewModel.Navigate.cs` (signature, routing switch, doc comments)
- Modify: `src/DbExplorer.App/Views/ScriptTabView.Hover.cs` (`OnLinkPointerPressed` passes `preferData: true`)
- Modify: `src/DbExplorer.App/Views/ShortcutCatalog.cs:60`, `src/DbExplorer.App/Views/ScriptTabKeys.cs:255`, `docs/shortcuts.md:71`
- Test: `tests/DbExplorer.App.Tests/ScriptGoToDefinitionTests.cs`

**Interfaces:**
- Produces: `Task ScriptTabViewModel.GoToDefinitionAsync(int offset, bool preferData = false)`. `preferData` only changes the `{ Table.IsView: true }` case: it calls `navigation.OpenTable(session, view.Ref)` instead of `OpenViewDefinition`.

- [ ] **Step 1: Write failing tests** in `ScriptGoToDefinitionTests` (reuse the SQLite fixture with `customers`, `orders`, view `big_orders` and the recording `ScriptNavigation`):
  - `View_WithPreferData_OpensItsData`: `GoToDefinitionAsync(offset, preferData: true)` on `big_orders` records the table open, not `"view big_orders"`.
  - `View_ByDefault_StillOpensItsDefinition`: existing `View_OpensItsDefinition` stays green (do not change it).
  - `CtrlClick_OnATable_OpensItsData` and `CtrlClick_OnAView_OpensItsData` (`[AvaloniaFact]`): synthesize a real Ctrl+left-click pointer press at the name through the editor's text area (model: pointer tests in `ScriptMultiCursorTests.cs`) and assert the recorded navigation.
  - `CtrlClick_OnAKeyword_DoesNotNavigate`: same press on a keyword records nothing.
  - Run `dotnet test --filter ScriptGoToDefinitionTests`: new tests FAIL.
- [ ] **Step 2: Implement** the signature and the routing in `ScriptTabViewModel.Navigate.cs`; the handler change in `ScriptTabView.Hover.cs`. Update the doc comments on `ScriptNavigation` and `GoToDefinitionAsync` ("Ctrl+click opens a view's data, F12 its source").
- [ ] **Step 3: Wording.** `ShortcutCatalog` and `ScriptTabKeys` flyout: `F12` = "Go to the definition of the name: table data, view source, ..." and `Ctrl+click` = "Open the data of a table or view; else same as F12". Same two rows in `docs/shortcuts.md`. Check any test that asserts catalog / flyout / docs agreement.
- [ ] **Step 4: Run** `dotnet build` then `dotnet test`: all green.
- [ ] **Step 5: Look.** UI wording only changed in a flyout: no screenshot needed.
- [ ] **Step 6: Commit** (with spec and plan files) to `main`: `feat(editor): Ctrl+click on a view opens its data, F12 keeps its definition`, ending with the session's attribution line.
