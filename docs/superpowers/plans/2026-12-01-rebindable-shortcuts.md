# Rebindable keyboard shortcuts: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Settings > Shortcuts becomes editable (several gestures per command, conflicts, reset, Visual Studio / VS Code / Rider presets) and every shortcut shown anywhere is the user's current one.

**Architecture:** Pure model in Core (`Gesture`, validator, scopes, a catalogue of rebindable and fixed commands, an immutable `KeyBindingMap` = defaults + overrides, preset data). App wraps it in `KeyBindingService` (reads `AppSettings.KeyBindings` through `SettingsService`, builds an allocation-free `(Key, KeyModifiers)` lookup lazily). `MainShortcuts`, `ScriptTabKeys`, `ZoomKeys` resolve through the service; help lists, palette, menus and tooltips are generated or bound from it.

**Tech Stack:** .NET 10, Avalonia 11 (headless tests), CommunityToolkit.Mvvm, xUnit, System.Text.Json source generation.

**Spec:** `docs/superpowers/specs/2026-12-01-rebindable-shortcuts-design.md`

## Global Constraints

- `CLAUDE.md` rules: Core has no UI and no Avalonia types; logic in view models or Core, never in code-behind; LF files; comments say why; one topic per commit (Conventional Commits, `feat(shortcuts): ...`), `dotnet build` then `dotnet test` green before each commit, commit and push to `main` (no branch, no PR), commit messages end with the session attribution lines. `QuickOpenTests.Rank_FiveThousandItems_StaysFast` is timing-sensitive: rerun it alone if it fails only in the full run.
- UI rules (`docs/ui/README.md`): no hex colour (`Dbx*` tokens), icon-only buttons have a tooltip with shortcut and `AutomationProperties.Name`, disabled controls say why, one primary button per dialog, keyboard focus stays visible, nothing heavy before first paint.
- Spec: a gesture needs Ctrl or Alt, or is an F-key; plain key or Shift+key is rejected. Ctrl+Alt + letter/digit/symbol is allowed with a warning ("on some keyboards, AZERTY for one, this combination types a character"); existing defaults are exempt; no layout detection.
- Spec: absent id = defaults, empty list = unassigned; `Normalized()` tolerates null and drops unknown ids; the config JSON is source generated (`Dictionary<string,string[]>`, no reflection).
- Spec: a gesture used by a rebindable command in an overlapping scope asks for confirmation ("also used by X"), on yes the other command loses it; a gesture used by a fixed command cannot be taken ("reserved by X"). A preset replaces all overrides, never contains a gesture reserved by a fixed command (test), and a preset gesture that is the default of an unmentioned command makes that command unassigned.
- Spec: existing tests call `MainShortcuts.Handle`, `ScriptTabKeys.Resolve`, `ZoomKeys.Resolve` with literal keys: keep those entry points and default behaviour. Ctrl+K and its second keys stay fixed. Labels are generated or bound, never copied; unassigned commands show nothing (no empty parentheses).
- Shortcuts must still agree in `docs/shortcuts.md` (default table; it says bindings can be changed).

## Task graph

Strict order inside a step; tasks marked **parallel** touch disjoint files and can run in separate sub-agents once their dependencies are merged.

| Step | Tasks | Order |
| --- | --- | --- |
| 1 Model, service, persistence | T1 -> T2 -> (T3 ‖ T4) -> T5 | T3 and T4 parallel after T2 |
| 2 Migrate handlers | T6 ‖ T7 | both after T5 |
| 3 Generated labels | T8 ‖ T9 | after T6 and T7 (T8 also edits `ScriptTabKeys.cs`) |
| 4 Editable page | T10 -> T11 | after T5 and T8 |
| 5 Presets | T12 (data, can be written any time after T3, merged last) -> T13 | T13 after T11 and T12 |

## Review Focus

- **AZERTY / AltGr:** Windows reports AltGr as Ctrl+Alt. Capturing AltGr+key gives `Ctrl+Alt+<key>` with the warning (allowed, not blocked); defaults with Ctrl+Alt (Ctrl+Alt+Up/Down, Ctrl+Alt+PageDown/Up, Ctrl+Alt+F) show no warning. Gestures are stored by virtual key name (`OemQuestion`, `D0`), never by typed character; labels go through `KeyLabels` (Ctrl+`:` on AZERTY). Presets contain no Ctrl+Alt+letter.
- **Numpad variants and Shift forms:** Ctrl+Add / Subtract / NumPad0..9, Ctrl+Shift+D0..D9, Ctrl+Shift+OemPlus, Ctrl+Pause / Ctrl+Cancel stay default entries of their commands, each removable on its own (removing Ctrl+= keeps Ctrl+Add). Alt+numpad digit is rejected (Windows types a character code there). Exact modifier equality is kept (Ctrl+Shift+T never fires Ctrl+T).
- **Unassigned commands:** menus show no gesture, tooltips and `kbd` hints show no `()` and no empty key cap, palette row has no key cap, F1 card and script flyout omit the row, the handler never resolves it. Unbinding a command must not leave AvaloniaEdit's own key alive (Ctrl+D delete-line) and the Ctrl+K chord prefix stays reserved.
- **Config round-trip with old files:** file with no `KeyBindings`, `"KeyBindings": null`, unknown ids, malformed gestures, duplicates, an empty list (must survive as unassigned), overrides equal to the defaults (dropped), a file written by a build with more ids. `SettingsService.Update` compares `AppSettings` with `==`: the section must compare by content, or every update persists.
- **Startup cost and key-press cost:** nothing parses the catalogue before first paint except the labels the visible menu bar binds; the `(Key, KeyModifiers)` lookup is built on the first key press or first label, and `Resolve` allocates nothing per key press (no `Key.ToString()`). Measure `scripts\measure-startup.ps1` before T9 and after T9; no regression beyond noise.
- Also pinned by tests: nested contexts (a result grid, plan or Claude panel lives inside the script tab, so their fixed keys overlap `ScriptEditor`), the capture box swallowing keys, and "reserved by" being refused on reset-to-default flows only for user captures, never for defaults.

## File structure

Core (`src/DbExplorer.Core/Shortcuts/`, new): `Gesture.cs` (modifiers flags, parse/format, equality), `GestureRules.cs` (key kind, validator), `ShortcutScope.cs` (enum + overlap rule), `ShortcutCommand.cs`, `ShortcutCatalogue.cs` (all entries), `KeyBindingMap.cs` (resolve, conflicts, edits), `ShortcutPresets.cs` (data, T12). Modified: `Model/AppSettings.cs` (new `KeyBindingSettings`), nothing in `ConfigStore.cs` (see T4).

App: `Settings/KeyBindingService.cs` (new), `Views/GestureKeys.cs` (new: Avalonia `Key`/`KeyModifiers`/`KeyGesture` <-> `Gesture`), `Views/ShortcutExtensions.cs` (new markup extensions, T9), `Views/ShortcutCaptureBox.cs` (new, T11); modified `Views/MainShortcuts.cs`, `Views/ScriptTabKeys.cs`, `Views/ZoomKeys.cs`, `Views/ShortcutCatalog.cs`, `Views/ScriptTabView*.cs`, `Views/MainWindow.axaml`, `Views/ScriptTabView.axaml`, `ViewModels/MainViewModel.Commands.Catalog.cs`, `ViewModels/Settings/Pages/ShortcutsSettingsPage.cs`, `Views/ShortcutsPageView.axaml`, `docs/shortcuts.md`, `tools/UiShots/Program.cs`.

Tests: Core `GestureTests.cs`, `ShortcutCatalogueTests.cs`, `KeyBindingMapTests.cs`, `ShortcutPresetTests.cs` (new); `AppSettingsTests.cs`, `ConfigStoreTests.cs` (add). App `KeyBindingServiceTests.cs`, `ShortcutLabelsTests.cs`, `ShortcutCaptureTests.cs` (new); `ShortcutTests.cs`, `ScriptEditingTests.cs`, `ScriptFoldingTests.cs`, `ScriptMultiCursorTests.cs`, `ScriptChordTests.cs`, `ScriptFormatTests.cs`, `MainAreaTests.cs`, `CommandPaletteTests.cs`, `KeyLabelsTests.cs`, `Settings/ShortcutsPageTests.cs` (adapt).

## Step 1: model, catalogue, service, persistence

### Task 1: Gesture and validator (Core)

**Files:**
- Create: `src/DbExplorer.Core/Shortcuts/Gesture.cs`, `GestureRules.cs`
- Test: `tests/DbExplorer.Core.Tests/GestureTests.cs`

**Interfaces:**
- Produces:
  - `[Flags] enum GestureModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Meta = 8 }`
  - `readonly record struct Gesture(string Key, GestureModifiers Modifiers)`: `Key` is an Avalonia `Key` enum name (`"OemQuestion"`, `"D0"`, `"NumPad1"`, `"Add"`); equality and hash ignore the case of `Key`. `static bool TryParse(string? text, out Gesture gesture)`, `static Gesture Parse(string)`, `ToString()` canonical `Ctrl+Shift+Alt+Win+<Key>` in that modifier order (so `Shift+Alt+A` reads as today), `+` is the separator, the key is the last segment, case-insensitive parse, rejects empty, duplicate modifier, key that is not `[A-Za-z0-9]+`.
  - `enum KeyKind { Modifier, Function, Character, Named }`; `static KeyKind GestureRules.KindOf(string key)`: `F1..F24` Function; `LeftCtrl RightCtrl LeftShift RightShift LeftAlt RightAlt LWin RWin` Modifier; single letter, `D0..D9`, `NumPad0..9`, `Add Subtract Multiply Divide Decimal`, `Space`, `Oem*` Character; everything else (Enter, Tab, arrows, PageUp, Delete, Escape, Pause, Cancel, Insert...) Named.
  - `enum GestureProblem { None, NoKey, NeedsCtrlOrAlt, AltNumpadDigit }`; `sealed record GestureCheck(GestureProblem Problem, bool AltGrWarning) { bool IsAllowed; string? Message }`; `static GestureCheck GestureRules.Validate(Gesture g)`.
  - Messages (exact): NoKey "Press a key together with Ctrl or Alt."; NeedsCtrlOrAlt "Use Ctrl or Alt with this key, or an F key."; AltNumpadDigit "Alt with a numpad digit types a character code."; warning "On some keyboards (AZERTY for one) this combination types a character."

- [ ] **Step 1: Write failing tests** in `GestureTests`: `Parse_RoundTrips_CanonicalOrder` (`"shift+alt+a"` -> `ToString()` `"Shift+Alt+A"`; `"Ctrl+OemQuestion"`), `Parse_Rejects` (theory: `""`, `"Ctrl+"`, `"Ctrl+Ctrl+A"`, `"Ctrl+A+B"`, `"Ctrl+?"`), `Equality_IgnoresKeyCase`, `Validate_Allows` (theory: `F5`, `Shift+F5`, `Ctrl+Enter`, `Alt+Up`, `Ctrl+Shift+Tab`, `Ctrl+D0`, `Ctrl+NumPad0`), `Validate_Rejects` (`A`, `Shift+A`, `Enter`, `Shift+Tab`, `D1`, `Alt+NumPad5` -> `AltNumpadDigit`, `Ctrl` alone -> `NoKey`), `Validate_WarnsOnCtrlAlt_LetterDigitSymbol` (`Ctrl+Alt+E`, `Ctrl+Alt+D2`, `Ctrl+Alt+OemPlus`, `Ctrl+Shift+Alt+L` warn; `Ctrl+Alt+Up`, `Ctrl+Alt+PageDown`, `Ctrl+Alt+F5` do not).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter GestureTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** the types above. `Validate` order: no key / modifier key -> NoKey; Alt (without Ctrl) + NumPad digit -> AltNumpadDigit; Function key -> allowed; no Ctrl and no Alt -> NeedsCtrlOrAlt; Ctrl and Alt together + Character key (numpad digits included) -> warning.
- [ ] **Step 4: Run** the same filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): gesture model and validator`.

### Task 2: Scopes and catalogue (Core)

**Files:**
- Create: `src/DbExplorer.Core/Shortcuts/ShortcutScope.cs`, `ShortcutCommand.cs`, `ShortcutCatalogue.cs`
- Test: `tests/DbExplorer.Core.Tests/ShortcutCatalogueTests.cs`

**Interfaces:**
- Consumes: `Gesture`, `GestureRules` (T1).
- Produces:
  - `enum ShortcutScope { Global, ScriptEditor, TableTab, Grid, Navigator, Diagram, Plan, Compare, ClaudePanel, Popup }`; `static bool ShortcutScopes.Overlaps(ShortcutScope a, ShortcutScope b)`: `Global` and `Popup` overlap everything, a scope overlaps itself, `ScriptEditor` also overlaps `Grid`, `Plan`, `ClaudePanel` (they sit inside the script tab), `TableTab` also overlaps `Grid`; symmetric. This refines the spec's "two non-global scopes never conflict": the results grid, a plan tab and the Claude panel are children of the script tab and its tunnelling handler sees their keys.
  - `sealed record ShortcutCommand(string Id, string Title, ShortcutScope Scope, string Section, IReadOnlyList<Gesture> Defaults, bool Rebindable = true, string? Display = null, string? Description = null)`. `Section` is the F1 card section title; `Description` the F1 text (today's wording); `Display` is the text of a fixed entry that is not one gesture (`"Ctrl+K, Ctrl+L"`, `"Alt+click / middle-click"`, `"Mouse wheel"`).
  - `static class ShortcutCatalogue { IReadOnlyList<ShortcutCommand> All; ShortcutCommand? Find(string id); bool IsKnown(string id); IEnumerable<ShortcutCommand> Rebindable; IEnumerable<ShortcutCommand> Fixed; }`.
- Rebindable entries (57), id, scope, defaults (US text; `Key` names per T1). Reuse the palette ids (`MainViewModel.Commands.Catalog.cs`); new ids are marked *new*:

| Scope | Ids and defaults |
| --- | --- |
| Global | `app.command-palette` *new* Ctrl+Shift+K; `view.navigator` Ctrl+B; `app.shortcuts` F1; `app.settings` Ctrl+OemComma; `go.table` Ctrl+T; `go.table-anywhere` Ctrl+Shift+P; `go.history` Ctrl+Shift+H; `go.search` Ctrl+Alt+F; `tab.reopen` Ctrl+Shift+T; `file.new-script` Ctrl+N; `file.open-script` Ctrl+O; `tab.close` Ctrl+W; `tab.next` Ctrl+Tab; `tab.previous` Ctrl+Shift+Tab; `tab.next-database` Ctrl+Alt+PageDown; `tab.previous-database` Ctrl+Alt+PageUp |
| TableTab | `table.jump-column` Ctrl+L; `table.reload` F5 |
| ScriptEditor | `script.run-statement` Ctrl+Enter; `script.run-all` F5; `script.run-statement-group` Ctrl+Shift+Enter; `script.run-all-group` Ctrl+Shift+F5; `file.save-script` Ctrl+S; `script.stop` Ctrl+Pause, Ctrl+Cancel; `script.toggle-comment` Ctrl+OemQuestion, Ctrl+Divide; `script.switch-pane` *new* F6; `script.complete` *new* Ctrl+Space; `script.estimated-plan` Ctrl+L; `script.actual-plan` Ctrl+M; `script.format` Ctrl+Shift+F; `script.block-comment` *new* Shift+Alt+A; `script.duplicate-down` *new* Shift+Alt+Down; `script.duplicate-up` *new* Shift+Alt+Up; `script.move-up` *new* Alt+Up; `script.move-down` *new* Alt+Down; `script.delete-lines` *new* Ctrl+D; `script.next-occurrence` *new* Ctrl+F3; `script.previous-occurrence` *new* Ctrl+Shift+F3; `script.all-occurrences` *new* Ctrl+Shift+L; `script.cursor-above` *new* Ctrl+Alt+Up; `script.cursor-below` *new* Ctrl+Alt+Down; `script.cursors-at-line-ends` *new* Shift+Alt+I; `script.go-to-definition` *new* F12; `script.fold` *new* Ctrl+Shift+OemOpenBrackets, Ctrl+Shift+Subtract; `script.unfold` *new* Ctrl+Shift+OemCloseBrackets, Ctrl+Shift+Add; `script.zoom-in` *new* Ctrl+OemPlus, Ctrl+Add, Ctrl+Shift+OemPlus; `script.zoom-out` *new* Ctrl+OemMinus, Ctrl+Subtract; `script.zoom-reset` *new* Ctrl+D0, Ctrl+NumPad0, Ctrl+Shift+D0; `script.result-tab-1` ... `script.result-tab-9` *new* Ctrl+D<n>, Ctrl+Shift+D<n>, Ctrl+NumPad<n> |

- Fixed entries (`Rebindable = false`, about 70, display only; the builder reads the code named in brackets and registers one entry each, with the same `Section` and wording as today's `ShortcutCatalog`). The set to register: **Global** Alt+F4, one `Alt+<letter>` per menu mnemonic of `MainWindow.axaml`, Escape (shortcuts card); **ScriptEditor** Ctrl+F, Ctrl+C/X/V/Z/Y/A, Ctrl+Insert, Ctrl+Back, Ctrl+Delete, Ctrl+Home, Ctrl+End, Tab, Shift+Tab, Escape (stop / back to one cursor / signature card), Ctrl+K (chord prefix, so no user gesture can take it), the chords as `Display`-only entries (Ctrl+K Ctrl+D / C / U / L / 0 / J), Alt+click, middle-click, Alt+drag [`ScriptTabView.MultiCursor.cs:262-340`, `ScriptTabKeys.ResolveChord`]; **TableTab** Ctrl+S, Ctrl+F, Ctrl+Shift+F, Alt+Right, Alt+Left, F2, Ctrl+0, Alt+Enter, Delete, Insert [`TableTabView.axaml.cs:39-58`, `ResultGrid.axaml.cs:964-1010`]; **Grid** Ctrl+C, Ctrl+Shift+C, Ctrl+Alt+C, Ctrl+E, Ctrl+Space; **Navigator** Ctrl+F, F5, F2, Delete, Enter [`MainWindow.axaml.cs:OnWindowKeyDown`]; **Diagram** Ctrl+F, Enter and the zoom gestures of `ZoomKeys` (`diagram.zoom-in/out/fit`); **Plan** `plan.zoom-in/out/zoom-reset` with the same gestures as `ZoomKeys`; **Compare** F8, Shift+F8; **ClaudePanel** Ctrl+Enter, Escape; **Popup** Alt+D1..Alt+D5 (quick open type chips), Enter, Escape, Tab, Backspace, Home, End.
  `ShortcutCatalogue` statics are plain arrays built at type initialisation (no reflection, no LINQ over files).

- [ ] **Step 1: Write failing tests** in `ShortcutCatalogueTests`: `Ids_AreUnique_AndLowerCaseDotted`; `EveryRebindableDefault_IsAllowedByTheValidator_WithoutWarning_ExceptTheExemptDefaults` (defaults are exempt from the AltGr warning: assert only `Validate(...).Problem == None`); `NoTwoDefaults_CollideInOverlappingScopes_ExceptTheFocusDisambiguatedPairs` with an explicit allowlist `[(script.complete, grid select-columns), (script.zoom-reset, table set-null)]` each with a comment; `Overlaps_IsSymmetric_AndMatchesTheRule` (`Global`/`Popup` with all, `ScriptEditor` with `Grid`/`Plan`/`ClaudePanel`, `TableTab` with `Grid`, `ScriptEditor` not with `TableTab`, `Diagram`, `Compare`, `Navigator`); `EveryRebindableId_OfThePalette_ExistsInTheCatalogue` (ids `script.run-statement`, `go.table`, ... listed explicitly); `FixedEntries_IncludeTheChordPrefix_AndTheEditorClipboardKeys`; `Find_IsCaseSensitive_AndNullForUnknown`.
- [ ] **Step 2: Run** `--filter ShortcutCatalogueTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the three files and the entries above. Compare each default against `MainShortcuts.cs`, `ScriptTabKeys.Resolve`, `ZoomKeys.Resolve`, and the `Shortcuts` / `Sections` lists so no default alternate is lost.
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): shortcut catalogue with rebindable and fixed commands`.

### Task 3: KeyBindingMap (Core), parallel with T4

**Files:**
- Create: `src/DbExplorer.Core/Shortcuts/KeyBindingMap.cs`
- Test: `tests/DbExplorer.Core.Tests/KeyBindingMapTests.cs`

**Interfaces:**
- Consumes: T1, T2.
- Produces `sealed class KeyBindingMap` (immutable; every edit returns a new map):
  - `KeyBindingMap(IReadOnlyDictionary<string, string[]>? overrides)`: unknown ids and unparsable gestures ignored; a command whose list equals its defaults is treated as not overridden.
  - `IReadOnlyDictionary<string, string[]> Overrides` (only real overrides, canonical gesture strings; empty list kept = unassigned).
  - `IReadOnlyList<Gesture> GesturesOf(string id)`; `bool IsCustomised(string id)`.
  - `string? Resolve(ShortcutScope scope, Gesture g)`: the command (rebindable or fixed) whose scope is exactly `scope` and has `g`; O(1), built once in the constructor.
  - `record Conflict(ShortcutCommand With, bool Reserved)`; `IReadOnlyList<Conflict> Conflicts(string id, Gesture g)`: every other command with `g` in an overlapping scope (`Reserved` = fixed). The command itself is never its own conflict.
  - Edits: `KeyBindingMap Add(string id, Gesture g)` (no duplicate), `Remove(string id, Gesture g)`, `Set(string id, IReadOnlyList<Gesture> gestures)`, `TakeOver(string id, Gesture g)` (adds `g` to `id`, removes it from every rebindable conflicting command; throws `InvalidOperationException` when a conflict is `Reserved`), `Reset(string id)`, `ResetAll()`, `ApplyPreset(ShortcutPreset preset)` (clears overrides, then applies each entry through `TakeOver`, in the preset's order). `sealed record ShortcutPreset(string Name, IReadOnlyDictionary<string, string[]> Entries)` lives in the same file (data comes in T12).
  - Edits never validate (`GestureRules` is the caller's job); `Reset` and defaults ignore conflicts.

- [ ] **Step 1: Write failing tests** in `KeyBindingMapTests`: `NoOverrides_GivesTheDefaults`; `AbsentIsDefault_EmptyListIsUnassigned` (`GesturesOf` empty, `Resolve` null for the old gesture); `OverrideEqualToDefaults_IsNotKept` (`Overrides` empty); `UnknownIdsAndBadGestures_AreDropped`; `Resolve_IsPerScope` (`Ctrl+L` resolves `table.jump-column` in `TableTab` and `script.estimated-plan` in `ScriptEditor`); `Conflicts_Global_OverlapsEveryScope` (adding `Ctrl+L` to a `Global` command reports both); `Conflicts_FixedKey_IsReserved` (`Ctrl+C` on `go.table` -> `Reserved` with `grid.copy`; `Ctrl+K` on a script command -> reserved by the chord prefix; `Ctrl+Space` on a script command -> reserved by `grid.select-columns` because `ScriptEditor` overlaps `Grid`); `Conflicts_IgnoresNonOverlappingScopes` (`Ctrl+L` for another `ScriptEditor` command conflicts with `script.estimated-plan` only); `TakeOver_RemovesFromTheOther_AndMayLeaveItUnassigned` (`go.table` takes `Ctrl+Shift+P` from `go.table-anywhere`, which now has none); `TakeOver_OnAReservedKey_Throws`; `Remove_OneOfSeveralGestures_KeepsTheOthers` (`script.zoom-in` minus `Ctrl+OemPlus` keeps `Ctrl+Add`, `Ctrl+Shift+OemPlus`); `Reset_And_ResetAll`; `ApplyPreset_ClearsPreviousOverrides_ThenAppliesWithTakeOver` (with a two-entry test preset, an unmentioned command whose default is stolen ends unassigned); `Edits_DoNotMutateTheOriginal`.
- [ ] **Step 2: Run** `--filter KeyBindingMapTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `KeyBindingMap` with per-scope dictionaries `Dictionary<Gesture, string>` (gesture equality from T1).
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): key binding map with conflicts, take-over and presets`.

### Task 4: AppSettings.KeyBindings persistence (Core), parallel with T3

**Files:**
- Modify: `src/DbExplorer.Core/Model/AppSettings.cs` (new section record, property, `Normalized()` line)
- Test: `tests/DbExplorer.Core.Tests/AppSettingsTests.cs`, `tests/DbExplorer.Core.Tests/ConfigStoreTests.cs`

**Interfaces:**
- Consumes: `ShortcutCatalogue.IsKnown`, `Gesture.TryParse` (T1, T2).
- Produces: `sealed record KeyBindingSettings { Dictionary<string, string[]> Overrides { get; set; } = new(); KeyBindingSettings Normalized(); }` with **content-based** `Equals` / `GetHashCode` (a record compares dictionaries by reference, and `SettingsService.Update` uses `next == Current`), and `AppSettings.KeyBindings` (`KeyBindingSettings`, default `new()`), copied in `AppSettings.Normalized()` as `KeyBindings = (KeyBindings ?? new()).Normalized()`. `Normalized()` tolerates null dictionary, null lists, drops unknown ids, malformed gestures and duplicates, keeps empty lists, returns a new dictionary with ordinal keys.
- Note on `ConfigStore.Load`: it already copies the whole section (`Settings = (config.Settings ?? new()).Normalized()`), so the field-by-field rule is satisfied by the `Normalized()` line; no `ConfigStore.cs` edit. `StartupJsonContexts.cs` needs none either (`AppConfig` already reaches `AppSettings`, and the source generator covers `Dictionary<string,string[]>`); the test below proves it.

- [ ] **Step 1: Write failing tests.** `AppSettingsTests`: `KeyBindings_DefaultToNoOverrides`; `KeyBindings_Normalized_DropsUnknownIds_BadGestures_Duplicates_KeepsEmptyList`; `KeyBindings_Equality_IsByContent` (two instances with the same overrides are `==`; `SettingsService.Update` returning an equal copy does not raise `Changed` is covered in T5). `ConfigStoreTests`: `KeyBindings_RoundTripThroughTheFile` (save with `{"go.table": ["Ctrl+P"], "app.shortcuts": []}`, load, same content, empty list still present); `OldConfigWithoutKeyBindings_LoadsNoOverrides`; `ConfigWithNullKeyBindings_LoadsNoOverrides` (`"KeyBindings": null` and `"Overrides": null`); `SavingKeyBindings_DoesNotTouchTheOtherConfigFields` (model on the existing `SavingSettings_DoesNotTouchTheOtherConfigFields`).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.Core.Tests --filter "AppSettingsTests|ConfigStoreTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the record, property and `Normalized()` line in `AppSettings.cs`.
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): persist key binding overrides in the settings`.

### Task 5: KeyBindingService (App)

**Files:**
- Create: `src/DbExplorer.App/Settings/KeyBindingService.cs`, `src/DbExplorer.App/Views/GestureKeys.cs`
- Test: `tests/DbExplorer.App.Tests/KeyBindingServiceTests.cs` (collection `GlobalSettingsCollection`: it swaps `SettingsService.Instance`)

**Interfaces:**
- Consumes: T3 `KeyBindingMap`, T4 `AppSettings.KeyBindings`, `SettingsService` (`Current`, `Update`, `Changed`).
- Produces:
  - `static class GestureKeys` (namespace `DbExplorer.App.Views`): `Gesture From(Key key, KeyModifiers mods)` (Control->Ctrl, Meta->Meta), `bool TryToAvalonia(Gesture g, out Key key, out KeyModifiers mods)` (`Enum.TryParse<Key>`, ignore case, rejects `Key.None`), `KeyGesture? ToKeyGesture(Gesture g)`.
  - `sealed class KeyBindingService`: `static KeyBindingService Current { get; set; }` (lazily created over `SettingsService.Instance`; re-created when `SettingsService.Instance` was replaced, so tests that swap it stay correct), `KeyBindingService(SettingsService settings)`, `KeyBindingMap Map` (rebuilt on `settings.Changed`, lazily on first use), `event Action? Changed` (only when the overrides changed), `string? Resolve(ShortcutScope scope, Key key, KeyModifiers mods)` (allocation free: per-scope `Dictionary<(Key, KeyModifiers), string>` built at (re)build from `Map`), `IReadOnlyList<Gesture> GesturesOf(string id)`, `string? Label(string id)` (first gesture as US text, e.g. `"Ctrl+Shift+K"`, null when unassigned), `IReadOnlyList<string> Labels(string id)` (all, for the page), `string? this[string id]` through a nested `INotifyPropertyChanged` object `LabelSource Labels`... (name left to the builder: the contract is "an indexer bindable as `[id]` that raises `Item` on `Changed` (Avalonia ignores WPF's `Item[]` for an indexer binding)"), mutators `Add`, `Remove`, `TakeOver`, `Reset`, `ResetAll`, `ApplyPreset` that compute the new map and write `AppSettings.KeyBindings` through `settings.Update(s => s with { KeyBindings = new KeyBindingSettings { Overrides = new(map.Overrides) } })` (copy on write, never mutate the old dictionary).
  - US text of a gesture uses `KeyLabels.UsText` rules (`Key.Pause` -> "Break", `D0` -> "0", `Add` -> "Num +"): add `public static string UsText(Gesture g)` to `GestureKeys` that builds a `KeyGesture` and calls `KeyLabels.UsText`, falling back to `g.ToString()`.

- [ ] **Step 1: Write failing tests** in `KeyBindingServiceTests`: `Resolve_UsesTheDefaults` (`Key.B` + `Control`, `ShortcutScope.Global` -> `"view.navigator"`; `Key.B` + `Control|Shift` -> null); `Resolve_FollowsAnOverride_AndTheOldGestureIsFree`; `Unassigned_ResolvesNothing_AndLabelIsNull`; `Label_IsTheFirstGesture_InUsText` (`script.stop` -> `"Ctrl+Break"`, `script.zoom-reset` -> `"Ctrl+0"`); `Mutators_PersistThroughSettings` (a `Persist` delegate on `SettingsService` receives the new overrides; `Changed` raised once); `SettingsChangeFromElsewhere_RebuildsTheLookup`; `UnrelatedSettingsChange_DoesNotRaiseChanged`; `Resolve_DoesNotAllocate` (`GC.GetAllocatedBytesForCurrentThread` delta is 0 over 1000 calls after a warm-up call); `Current_FollowsASwappedSettingsInstance`; `GestureKeys_RoundTrip` (theory over `Ctrl+OemQuestion`, `Ctrl+NumPad0`, `Shift+Alt+A`; unknown key name -> `TryToAvalonia` false and the gesture is skipped in the lookup).
- [ ] **Step 2: Run** `dotnet test tests/DbExplorer.App.Tests --filter KeyBindingServiceTests`. Expected: FAIL.
- [ ] **Step 3: Implement** both files. Nothing here runs at start-up: the service is first touched by the first key press or label.
- [ ] **Step 4: Run** the filter. Expected: PASS. Then `dotnet build` and `dotnet test` on the whole solution: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): key binding service over the settings`.

## Step 2: handlers resolve through the service

### Task 6: MainShortcuts (parallel with T7)

**Files:**
- Modify: `src/DbExplorer.App/Views/MainShortcuts.cs`
- Test: `tests/DbExplorer.App.Tests/ShortcutTests.cs`

**Interfaces:**
- Consumes: `KeyBindingService.Current.Resolve` (T5), ids of T2.
- Produces: `MainShortcuts.Handle(MainViewModel main, Key key, KeyModifiers modifiers, Func<bool>? commitOpenEdit = null)` (unchanged signature) plus an overload taking a `KeyBindingService` first for tests. The `switch (key, modifiers)` becomes: `Resolve(Global, ...)` then, when `main.ActiveTab is TableTabViewModel`, `Resolve(TableTab, ...)`; a `switch` on the command id keeps today's guards as predicates: `!overlay` for `tab.close`, `tab.next`, `tab.previous`, `tab.next-database`, `tab.previous-database` (plus `ActiveTab is not null` / `Tabs.Count > 0`), `Ready()` before the chords that leave or reload the tab, palette toggle (`CommandPalette is not null || Ready()`), `table.jump-column` only when `ActiveTab is not ScriptTabViewModel` (today's behaviour kept: it runs and sets the status message when there is no table tab), `table.reload` only for `TableTabViewModel` and `!overlay`. The fixed `Escape` while `IsShortcutsVisible` stays a literal case. A command that resolves but whose guard is false returns false.

- [ ] **Step 1: Write failing tests** in `ShortcutTests`: `MainShortcuts_Rebound_RunsTheCommandOnTheNewGesture_AndNotTheOld` (bind `tab.close` to `Ctrl+F4` through a `KeyBindingService` over a throw-away `SettingsService`: `Handle(main, Key.F4, Control)` true and closes, `Handle(main, Key.W, Control)` false); `MainShortcuts_Unassigned_ReturnsFalse`; `MainShortcuts_TwoGesturesOnOneCommand_BothWork` (`tab.next` gets `Ctrl+F6` besides `Ctrl+Tab`); `MainShortcuts_KeepsItsGuards_WhenRebound` (rebound `tab.close` does nothing while the quick-open overlay is up, same for `table.reload` in a script tab); all existing `ShortcutTests`, `GroupSwitchTests`, `CommandPaletteTests`, `HistoryShellTests`, `ReopenAndQuickOpenMemoryTests` assertions stay unchanged and green.
- [ ] **Step 2: Run** `--filter "ShortcutTests|GroupSwitchTests|CommandPaletteTests"`. Expected: the new tests FAIL, the rest PASS.
- [ ] **Step 3: Implement** the resolution and guard `switch`; update the class summary ("every shortcut is a Ctrl chord or F5" is no longer a property of the code, the validator enforces it).
- [ ] **Step 4: Run** the filter, then full `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): window shortcuts follow the key bindings`.

### Task 7: ScriptTabKeys, ZoomKeys and the editor's own keys (parallel with T6)

**Files:**
- Modify: `src/DbExplorer.App/Views/ScriptTabKeys.cs`, `ZoomKeys.cs`, `ScriptTabView.axaml.cs` (editor setup for Ctrl+D), `ScriptTabView.Editing.cs` if the zoom path needs it
- Test: `tests/DbExplorer.App.Tests/ScriptEditingTests.cs`, `ScriptFoldingTests.cs`, `ScriptMultiCursorTests.cs`, `ScriptChordTests.cs`, `ScriptFormatTests.cs`, `KeyLabelsTests.cs`

**Interfaces:**
- Consumes: T5, ids of T2.
- Produces:
  - `ScriptTabKeys.Resolve(Key key, KeyModifiers modifiers)` (unchanged) delegating to a new `Resolve(KeyBindingService service, Key key, KeyModifiers modifiers)`: literal fixed cases first (`Escape` -> `CancelIfBusy`, `Ctrl+K` -> `StartChord`), then `service.Resolve(ShortcutScope.ScriptEditor, ...)` mapped by a private `Dictionary<string, ScriptKeyAction>` (id -> action; `script.result-tab-N` are not mapped here). `IsEditorCommand`, `KeepsCursors`, `IsModifier`, `CollapseSelection`, `DigitOf` unchanged. `ResolveChord` stays literal (fixed, per the spec); a test proves overrides do not affect it.
  - `ScriptTabKeys.ResultTabIndex(Key, KeyModifiers)` (unchanged signature) resolves `script.result-tab-1..9` through the service and returns `n - 1`.
  - `ZoomKeys.Resolve(Key, KeyModifiers)` stays the **fixed** resolver used by `PlanView`, `PlanCompareView`, `DiagramView` (their zoom keys are non-goals and registered as fixed `plan.zoom-*` / `diagram.zoom-*`); new `ZoomKeys.Resolve(KeyBindingService, Key, KeyModifiers)` reads the three rebindable editor commands `script.zoom-in/out/reset` and is what `ScriptTabKeys` calls. (The spec says `ZoomKeys` reads the service; the code shares one resolver between the editor and the fixed plan and diagram, so it is split.)
  - Editor setup: when `script.delete-lines` does not own `Ctrl+D` (moved or unassigned), remove AvaloniaEdit's own `Ctrl+D` delete-line key binding from `Editor.TextArea.DefaultInputHandler` so the old key does not keep working; re-evaluated on `KeyBindingService.Changed`. Same check for any other default AvaloniaEdit key a rebindable command used to override (none expected besides Ctrl+D; Ctrl+Enter is verified in the test below).

- [ ] **Step 1: Write failing tests:** `ScriptTabKeys_Rebound_ResolvesTheNewGesture_AndNotTheOld` (`script.format` -> `Shift+Alt+F`: `Resolve(F, Shift|Alt)` is `FormatSql`, `Resolve(F, Control|Shift)` is `None`); `ScriptTabKeys_EveryDefaultStillResolves` (theory over every `ScriptKeyAction` default of the old switch, written as literal key/modifier pairs copied from the old code, including `Ctrl+Pause`, `Ctrl+Cancel`, `Ctrl+Divide`, numpad fold and zoom, `Ctrl+Shift+OemPlus`, `Ctrl+Shift+D0`); `ResultTabIndex_UsesTheBindings_AndKeepsShiftAndNumpadForms` (Ctrl+Shift+D3 and Ctrl+NumPad3 -> 2; rebinding `script.result-tab-3` to `Ctrl+F9` -> `Ctrl+F9` gives 2 and `Ctrl+D3` gives null); `ResolveChord_IsNotAffectedByOverrides` (bind `script.format` to `Ctrl+K`-free gesture; `Ctrl+K, Ctrl+D` still formats); `ZoomKeys_Fixed_IsUnchanged_WhateverTheBindings` (plan and diagram); `Zoom_Editor_FollowsTheBindings` (`[AvaloniaFact]`: rebind `script.zoom-in` to `Alt+OemPlus`, press it in the editor, the editor font size grows; `Ctrl+OemPlus` no longer does); `DeleteLines_Unassigned_CtrlD_DoesNothingInTheEditor` and `DeleteLines_Moved_OldKeyDoesNothing_NewKeyDeletes` (`[AvaloniaFact]`, model on the existing Ctrl+D test of `ScriptEditingTests`); `Run_Unbound_CtrlEnter_DoesNotRun` (check what AvaloniaEdit does with the freed Ctrl+Enter and pin that behaviour in the assertion). Existing tests asserting `ScriptTabKeys.Resolve` literals stay unchanged and green.
- [ ] **Step 2: Run** `--filter "ScriptEditingTests|ScriptFoldingTests|ScriptMultiCursorTests|ScriptChordTests|ScriptFormatTests|KeyLabelsTests"`. Expected: new tests FAIL.
- [ ] **Step 3: Implement** as above. Context guards (`IsEditorCommand` only with the editor focused, chord pending, Claude panel keys ignored) stay in the code-behind untouched.
- [ ] **Step 4: Run** the filter then full `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): script editor and zoom keys follow the key bindings`.

## Step 3: generated labels

### Task 8: generated help lists, palette, one agreement test (parallel with T9)

**Files:**
- Modify: `src/DbExplorer.App/Views/ShortcutCatalog.cs`, `ScriptTabKeys.cs` (`Shortcuts`), `src/DbExplorer.App/ViewModels/MainViewModel.Commands.Catalog.cs` (`Entry` and its callers), `src/DbExplorer.App/ViewModels/Commands/AppCommand.cs` (doc only)
- Test: create `tests/DbExplorer.App.Tests/ShortcutLabelsTests.cs`; adapt `MainAreaTests.cs`, `CommandPaletteTests.cs`, `ScriptChordTests.cs`, `ScriptEditingTests.cs`, `ScriptFoldingTests.cs`, `ScriptMultiCursorTests.cs`, `ScriptFormatTests.cs`, `ScriptGoToDefinitionTests.cs`, `Settings/ShortcutsPageTests.cs`

**Interfaces:**
- Consumes: T5 `Label(id)`, `GesturesOf`, catalogue `Section` / `Description` / `Display`.
- Produces:
  - `ShortcutCatalog.Sections` and `Highlights` keep their types (`IReadOnlyList<ShortcutSection>`, `ShortcutItem(Keys, Text)`) but become properties computed from `KeyBindingService.Current` (cached, invalidated on `Changed`). One `ShortcutItem` per command: `Keys` = all gestures joined with `" / "` in US text, or `Display` for display-only fixed entries; `Text` = `Description`. Unassigned commands are omitted. Non-key hints that are not catalogue gestures today (Mouse wheel, Drag, Tab / Shift+Tab, Right-click, Esc rows) become `Display` fixed entries so the F1 card keeps them. Section order and titles are today's.
  - `ScriptTabKeys.Shortcuts` is generated the same way from the `ScriptEditor` and the shared entries it lists today (same labels via `Description`).
  - The palette: the `shortcut:` string parameter of `Entry(...)` is replaced by the command id lookup, `AppCommand.Shortcut = KeyBindingService.Current.Label(id)` (null when unassigned; the palette view already hides an empty key cap through `HasShortcut`). Messages that embed a key ("Show an execution plan first (Ctrl+L)", `table.jump-column` status text) use `Label(id)` and drop the parenthesis when unassigned.
- [ ] **Step 1: Write failing tests** in `ShortcutLabelsTests`: **one agreement test replaces the three-list ones**: `GeneratedLists_ContainEveryDefault` (for every catalogue command with defaults and not `Display`-only: the F1 `Sections` contain a row whose `Keys` contains each default's US text, `ScriptTabKeys.Shortcuts` does for `ScriptEditor` commands, and `docs/shortcuts.md` contains `` `<first default>` ``; `RepoRoot()` helper as in the old tests); `Rebound_ShowsInTheCardTheFlyoutAndThePalette` (rebind `go.table` to `Ctrl+P`: card row, `Highlights`, palette `AppCommand.Shortcut` all say `Ctrl+P`); `Unassigned_IsOmittedFromTheCardAndFlyout_AndHasNoPaletteKeyCap`; `StatusMessages_DropTheParenthesis_WhenUnassigned`; `Highlights_AreAllInTheFullList` (replaces `MainAreaTests.ShortcutCatalog_ListsEveryHighlightInTheFullList`). Delete `TheChords_AreInTheHelp`, `TheNewKeys_AreInTheThreeHelpLists`, `TheFoldKeys_AreInTheThreeHelpLists`, `TheCursorKeys_AreInTheThreeHelpLists` and the literal-list asserts of `Shortcut_IsCtrlShiftF_AndDoesNotClash`, `F12_IsGoToDefinition_InTheFlyoutToo`; keep their `Resolve` assertions.
- [ ] **Step 2: Run** `--filter "ShortcutLabelsTests|MainAreaTests|CommandPaletteTests|ShortcutsPageTests"`. Expected: new tests FAIL.
- [ ] **Step 3: Implement** the generators; adapt `GridCommands_RunOnTheActiveGrid_WithTheirShortcuts` only if a label text changed (grid ids are fixed entries and keep `Ctrl+C`, `Ctrl+Shift+C`, `Ctrl+Alt+C`, `Ctrl+E`). Update `docs/shortcuts.md` intro: "the defaults; every binding can be changed in Settings > Shortcuts".
- [ ] **Step 4: Run** full `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): help lists and palette show the current bindings`.

### Task 9: bound menus, tooltips and kbd hints (parallel with T8)

**Files:**
- Create: `src/DbExplorer.App/Views/ShortcutExtensions.cs`
- Modify: `src/DbExplorer.App/Views/MainWindow.axaml`, `ScriptTabView.axaml`, `src/DbExplorer.App/Views/FoldMargin.cs`, `docs/ui/README.md` (rule 3: "tooltip includes its shortcut" now through the extension)
- Test: `tests/DbExplorer.App.Tests/ShortcutLabelsTests.cs` (add; coordinate: new test methods only), `KeyLabelsTests.cs`

**Interfaces:**
- Consumes: T5 label indexer.
- Produces three `MarkupExtension`s returning live bindings to the service's label source (so a change in Settings repaints open menus and tooltips):
  - `{views:ShortcutGesture file.new-script}` for `MenuItem.InputGesture`: a `KeyGesture?` (null hides the gesture text; the existing `PART_InputGestureText` style and `KeyLabelConverter` keep drawing layout-aware text). Replaces the 25 literal `InputGesture` of commands in `MainWindow.axaml` and the rebindable ones in `ScriptTabView.axaml` (menus `MenuRun`, run all, plan, go to definition, format, comment, block comment, group runs, save). Fixed gestures (`F2`, `Delete`, `Enter`, `Alt+F4`, grid and export menus) stay literal.
  - `{views:ShortcutText 'New SQL script', file.new-script}` for `ToolTip.Tip`: text plus ` (Ctrl+N)`, no parentheses when unassigned.
  - `{views:ShortcutKey file.new-script}` for `Border.kbd > TextBlock.Text` (hint chips on welcome page, toolbar, empty states) with the `Border` hidden when unassigned (bind `IsVisible` through a second `{views:ShortcutHas id}` or a converter on the same source).
  - The two-key chord menu texts in `ScriptTabView.axaml` (`MenuFoldAll`, `MenuUnfoldAll`) stay literal (fixed). The `MenuLineComment` style and `Text="Ctrl+Enter"` setter on `MenuRun` are replaced by the extension. `FoldMargin` tooltips read `script.fold` / `script.unfold` labels.
- [ ] **Step 1: Write failing tests** `[AvaloniaFact]` in `ShortcutLabelsTests`: `MenuItem_ShowsTheCurrentGesture_AndUpdatesLive` (open the main window menu, rebind `file.new-script` to `Ctrl+Shift+N`, the item's `PART_InputGestureText` reads `KeyLabels.Show("Ctrl+Shift+N")`, no reopen needed); `MenuItem_Unassigned_ShowsNoGestureText`; `ToolTip_Unassigned_HasNoParentheses`; `KbdHint_Unassigned_IsHidden`; `EveryBoundId_ExistsInTheCatalogue` (scan the two axaml files for `views:Shortcut*` ids and `ShortcutCatalogue.IsKnown`); `NoRebindableDefault_RemainsALiteralInTheViews` (scan `MainWindow.axaml` and `ScriptTabView.axaml` for `InputGesture="..."` / `Text="Ctrl+..."` literals equal to a rebindable default and fail on any).
- [ ] **Step 2: Run** `--filter ShortcutLabelsTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the extensions and convert the views. Before editing, run `scripts\measure-startup.ps1` and note the numbers; run it again after: no regression beyond noise (5 runs each).
- [ ] **Step 4: Run** full `dotnet test`; render `dotnet run --project tools/UiShots -- <outDir> main-table,script,empty light` and `dark`, open the PNGs: menus, tooltips and hints look unchanged with defaults. Expected: PASS and identical look.
- [ ] **Step 5: Commit** `feat(shortcuts): menus, tooltips and key hints are bound to the key bindings`.

## Step 4: editable page

### Task 10: page view model

**Files:**
- Modify: `src/DbExplorer.App/ViewModels/Settings/Pages/ShortcutsSettingsPage.cs`, `src/DbExplorer.App/ViewModels/Settings/SettingsPages.cs` (`SettingsContext` gains `KeyBindingService? Keys` and `Func<string, string, Task<bool>>? Confirm`, wired where `SettingsContext` is built)
- Test: `tests/DbExplorer.App.Tests/Settings/ShortcutsPageTests.cs`

**Interfaces:**
- Consumes: T5 mutators, T1 `GestureRules.Validate`, T3 `Conflicts`, `IDialogService.ConfirmAsync(string title, string message)` (reached through `SettingsContext.Confirm`).
- Produces: `ShortcutRowViewModel` (`Command` : `ShortcutCommand`, `Gestures` : `ObservableCollection<GestureChipViewModel>` (`Text`, `Remove` command), `IsFixed`, `ReservedTooltip`, `IsCustomised`, `IsUnassigned`, `Message` / `MessageIsWarning`, commands `BeginCapture`, `Reset`) and on the page: `VisibleSections : IReadOnlyList<ShortcutGroupViewModel>` (now holding rows), `Task<bool> AssignAsync(string commandId, Gesture gesture)` (validates -> `Message` on rejection; warning kept and the gesture still applied; `Conflicts`: reserved -> refused with message "Reserved by <title>"; rebindable conflicts -> `Confirm("Shortcut already used", "<gesture> is also used by <titles>. Use it here? <titles> will lose it.")`, on yes `TakeOver`, on no nothing; no conflict -> `Add`), `RemoveGesture(commandId, gesture)`, `ResetRow(commandId)`, `ResetToDefaults()` (page reset: `ResetAll`; `CanReset` true when any override exists), `SearchText` filter over title, description and every gesture's text (US and layout label, as today), `ToMarkdown()` listing current gestures (unassigned rows "not assigned"). Rows listed per section: every catalogue command (rebindable editable, fixed greyed with tooltip "Fixed: <why>" and their `Display` / gestures). Subtitle: "Click a key box and press the keys to change a shortcut. Fixed shortcuts cannot be changed."
- [ ] **Step 1: Write failing tests** (adapt `ListsEveryShortcutOfTheCatalog` to count catalogue commands and keep section titles): `Assign_NoConflict_AddsTheGesture_AndPersists`; `Assign_Rejected_ByTheValidator_SetsTheMessage_AndChangesNothing` (`A`, `Shift+Tab`); `Assign_CtrlAlt_AppliesWithTheWarning`; `Assign_UsedByAnotherCommand_AsksThenTakesOver` (confirm true: other row becomes `IsUnassigned`; confirm false: nothing changed, confirm text names the other command); `Assign_ReservedByAFixedCommand_IsRefused_WithoutAsking` (`Ctrl+C` -> message contains "Reserved by"); `Assign_SameGestureOnSameCommand_IsIgnored`; `RemoveGesture_LeavesTheOthers`; `RemoveLastGesture_MakesTheRowUnassigned`; `ResetRow_And_PageReset_RestoreDefaults` (page `CanReset` false with no overrides); `Search_FindsByTypedLabel_AndByGesture`; `FixedRows_AreListedGreyed_AndNotEditable`; `CopyAsMarkdown_ListsCurrentBindings`; `PageFollowsChangesFromElsewhere` (settings changed externally -> rows refresh).
- [ ] **Step 2: Run** `--filter ShortcutsPageTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the view models; the page subscribes to `KeyBindingService.Changed` and unsubscribes with the dialog (no leak: `IDisposable`, called where pages are disposed today, or weak event if there is no hook; check `SettingsViewModel`).
- [ ] **Step 4: Run** the filter, then full `dotnet test`. Expected: PASS (the view still renders the old template until T11: keep `ShortcutsPageView.axaml` compiling by binding to the same member names, or land T10 and T11 in one push).
- [ ] **Step 5: Commit** `feat(shortcuts): editable shortcuts page model`.

### Task 11: page view, capture box, UiShots scene, docs

**Files:**
- Create: `src/DbExplorer.App/Views/ShortcutCaptureBox.cs`
- Modify: `src/DbExplorer.App/Views/ShortcutsPageView.axaml` (+ `.cs` if present), `src/DbExplorer.App/Styles/Controls.axaml` (a `Border.keycap.capturing` style with tokens only), `tools/UiShots/Program.cs` (scene `settings-shortcuts` shows custom, unassigned, conflict message and warning rows; add `settings-shortcuts-capture`), `docs/shortcuts.md`, `docs/ui/README.md` (Settings dialog and scenes list), `docs/ui/after/` (final PNGs)
- Test: `tests/DbExplorer.App.Tests/ShortcutCaptureTests.cs`, `Settings/SettingsViewTests.cs` (adapt if it asserts the old read-only template)

**Interfaces:**
- Consumes: T10 rows; `GestureKeys.From`.
- Produces: `ShortcutCaptureBox : Control` (focusable key cap): on focus and click it shows "Press keys..."; `KeyDown` ignores modifier-only keys (waits), then raises `Captured(Gesture)` and leaves capture; `Escape` cancels (never closes the dialog), `Tab` / `Shift+Tab` keep moving focus unless capturing, every other key is handled so it never reaches shortcuts; loses focus -> cancels. Per row: gesture chips with a remove button (`AutomationProperties.Name` "Remove <gesture>", tooltip), a "+" button (tooltip "Add another shortcut"), a per-row Reset ghost button (disabled with tooltip "Already the default" when untouched), warning/error `TextBlock` line using `fielderror` / warn tokens, greyed fixed rows (`Opacity` via `IsEnabled` style, tooltip). Page header: filter box, "Copy as markdown", "Reset all" (via the generic "Reset to defaults" of the dialog, `CanReset`). One primary button rule: none added.
- [ ] **Step 1: Write failing tests** `[AvaloniaFact]`: `CaptureBox_RaisesTheGesture_OnCtrlShiftK` (modifier keys alone do not raise it); `CaptureBox_Escape_Cancels_AndDoesNotCloseTheDialog`; `CaptureBox_AltGrLikeCtrlAlt_Key_RaisesCtrlAltGesture`; `Page_ClickingAChip_CapturesAndAssigns` (end to end through the real `ShortcutsPageView`: press `Ctrl+Alt+E` shows the AltGr warning text and the gesture is added); `Page_FixedRow_HasNoCaptureBox`; `Page_EveryIconOnlyButton_HasANameAndATooltip`.
- [ ] **Step 2: Run** `--filter "ShortcutCaptureTests|SettingsViewTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** control, view, styles (no hex), scene. Render `settings-shortcuts,settings-shortcuts-capture` light and dark, plus at 125 % (`settings-appearance-125` pattern), open the PNGs, copy finals to `docs/ui/after/`. Docs: say bindings are editable and where the defaults live.
- [ ] **Step 4: Run** full `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): editable Settings > Shortcuts page`.

## Step 5: presets

### Task 12: preset data (Core), written after T3, merged last

**Files:**
- Create: `src/DbExplorer.Core/Shortcuts/ShortcutPresets.cs`
- Test: `tests/DbExplorer.Core.Tests/ShortcutPresetTests.cs`

**Interfaces:**
- Consumes: T3 `ShortcutPreset`, `KeyBindingMap.ApplyPreset`, T2 catalogue.
- Produces: `static class ShortcutPresets { IReadOnlyList<ShortcutPreset> All; }` = "Visual Studio", "VS Code", "Rider", with the contents of the table below **once the user has reviewed it**. `[]` means unassigned. Gestures are only the entries that differ from the defaults; everything else keeps its default unless a gesture below steals it (the take-over rule).

**Proposed preset contents (to review before merge):**

| Command | Default | Visual Studio | VS Code | Rider (IntelliJ keymap) |
| --- | --- | --- | --- | --- |
| `app.command-palette` | Ctrl+Shift+K | Ctrl+Q | Ctrl+Shift+P, F1 | Ctrl+Shift+A |
| `app.shortcuts` | F1 | F1 | [] (F1 goes to the palette) | F1 |
| `go.table` | Ctrl+T | Ctrl+T, Ctrl+OemComma | Ctrl+P | Ctrl+N |
| `go.table-anywhere` | Ctrl+Shift+P | Ctrl+Shift+P | Ctrl+T | Ctrl+Shift+N |
| `app.settings` | Ctrl+OemComma | [] (Ctrl+, goes to go.table) | Ctrl+OemComma | Ctrl+OemComma |
| `go.search` | Ctrl+Alt+F | Ctrl+Shift+F | Ctrl+Shift+F | Ctrl+Shift+F |
| `file.new-script` | Ctrl+N | Ctrl+N | Ctrl+N | Alt+Insert |
| `tab.close` | Ctrl+W | Ctrl+F4 | Ctrl+W | Ctrl+F4 |
| `tab.next` / `tab.previous` | Ctrl+Tab / Ctrl+Shift+Tab | + Ctrl+F6 / Ctrl+Shift+F6 | same | same |
| `script.format` | Ctrl+Shift+F | [] (chord Ctrl+K, Ctrl+D still formats) | Shift+Alt+F | Ctrl+Alt+L (AltGr warning on AZERTY) |
| `script.duplicate-down` | Shift+Alt+Down | Ctrl+D, Shift+Alt+Down | Shift+Alt+Down | Ctrl+D |
| `script.duplicate-up` | Shift+Alt+Up | Shift+Alt+Up | Shift+Alt+Up | [] |
| `script.move-up` / `script.move-down` | Alt+Up / Alt+Down | same | same | Shift+Alt+Up / Shift+Alt+Down |
| `script.delete-lines` | Ctrl+D | Ctrl+Shift+L | Ctrl+Shift+K | [] (Ctrl+Y is redo here: no safe key) |
| `script.next-occurrence` | Ctrl+F3 | Shift+Alt+OemPeriod, Ctrl+F3 | Ctrl+D | Alt+J |
| `script.previous-occurrence` | Ctrl+Shift+F3 | Shift+Alt+OemComma, Ctrl+Shift+F3 | Ctrl+Shift+F3 | Shift+Alt+J |
| `script.all-occurrences` | Ctrl+Shift+L | Shift+Alt+OemSemicolon | Ctrl+Shift+L | Ctrl+Shift+L |
| `script.block-comment` | Shift+Alt+A | Shift+Alt+A | Shift+Alt+A | Ctrl+Shift+OemQuestion |

Everything else (run keys, plan keys, save, folds, zoom, cursors, result tabs, group switching, history, navigator) stays at the default in all three. Rider is its own IntelliJ-style keymap, not the Visual Studio-compatible one (spec: the author's call, to confirm). Gestures the validator cannot or should not take (Ctrl+Y, Alt+Left/Right, Alt+1, Ctrl+B for go-to-definition) are deliberately not used.

- [ ] **Step 1: Write failing tests** in `ShortcutPresetTests`: `ThreePresets_AreNamed_VisualStudio_VSCode_Rider`; `NoPresetGesture_IsReservedByAFixedCommand` (each entry gesture: `Conflicts(...)` has no `Reserved` item, on a map that applied the preset); `EveryPresetId_IsAKnownRebindableCommand`; `EveryPresetGesture_IsAllowedByTheValidator_WithoutWarning` (no Ctrl+Alt+letter, except `Ctrl+Alt+L` in Rider listed in an explicit allowlist with its comment); `Applying_EachPreset_LeavesNoTwoCommandsOnOneGesture_InOverlappingScopes`; `VSCodePreset_StealingDefaults_LeavesUnmentionedCommandsUnassigned_NotDuplicated`; `Applying_ThenResetAll_GivesTheDefaults`.
- [ ] **Step 2: Run** `--filter ShortcutPresetTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `ShortcutPresets` from the reviewed table; the gesture strings use the T1 key names.
- [ ] **Step 4: Run** the filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): Visual Studio, VS Code and Rider presets`. Do not push before the user has confirmed the table.

### Task 13: preset picker in the page

**Files:**
- Modify: `src/DbExplorer.App/ViewModels/Settings/Pages/ShortcutsSettingsPage.cs`, `src/DbExplorer.App/Views/ShortcutsPageView.axaml`, `tools/UiShots/Program.cs` (scene `settings-shortcuts-presets`), `docs/shortcuts.md`, `docs/ui/after/`
- Test: `tests/DbExplorer.App.Tests/Settings/ShortcutsPageTests.cs`

**Interfaces:**
- Consumes: T12 `ShortcutPresets.All`, T5 `ApplyPreset`, T10 page.
- Produces: `IReadOnlyList<string> PresetNames`; `Task ApplyPresetAsync(string name)`: builds the preview with `KeyBindingMap.ApplyPreset` on a copy, computes `replaced` = number of customised commands now (override count) and `losing` = titles of commands that end unassigned, asks `Confirm("Apply preset", "<name> replaces your <N> custom shortcut(s). These commands will have no shortcut: <titles>.")` (when no custom shortcuts and nobody loses a key the text is just "Apply <name>?"), on yes `KeyBindingService.ApplyPreset`. A preset is an action: no remembered "active preset", rows stay editable. View: a `ComboBox` "Preset" plus an "Apply" secondary button next to the filter box (tooltip "Replace all your shortcuts with a preset"); the generic page "Reset to defaults" is unchanged.
- [ ] **Step 1: Write failing tests:** `ApplyPreset_AsksWithTheCountAndTheLosers` (two customised commands, VS Code: message contains "2 custom" and "Keyboard shortcuts" as losing `F1`); `ApplyPreset_No_ChangesNothing`; `ApplyPreset_Yes_ReplacesAllOverrides_AndRowsStayEditable`; `ApplyPreset_WithNothingCustom_AsksTheShortForm`; `ApplyPreset_ThenAssign_Works`; `Preset_DoesNotRemainSelected_AfterApplying`.
- [ ] **Step 2: Run** `--filter ShortcutsPageTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the VM members and the XAML (no hex; icon-less text buttons, no new primary button). Render the scene light and dark, open the PNGs, copy to `docs/ui/after/`.
- [ ] **Step 4: Run** full `dotnet build` and `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shortcuts): preset picker in Settings > Shortcuts`.

## Self-review

- **Spec coverage:** model/catalogue/fixed entries/scopes T1-T2; service, conflicts, take-over, preset apply, reset T3, T5; persistence and old files T4; handlers T6-T7; generated labels, flyout, F1, palette T8; menus, tooltips, kbd T9; editable page, capture, warnings, conflict confirm T10-T11; presets and their review T12-T13; `docs/shortcuts.md` T8, T11, T13; UiShots T11, T13.
- **Type consistency:** `Gesture`, `GestureModifiers`, `GestureCheck`, `ShortcutScope`, `ShortcutCommand`, `KeyBindingMap`, `ShortcutPreset`, `KeyBindingSettings`, `KeyBindingService` are defined once (T1-T5) and used with the same member names after.
- **Spec vs code points the plan resolves** (flag at review): (1) the overlap rule is refined, because the results grid, plan tabs and Claude panel sit inside the script tab; (2) `ZoomKeys` is shared with the fixed plan and diagram keys, so the editor zoom reads the service through a new overload; (3) `ConfigStore.Load` needs no edit (it copies `Settings` whole), the rule is met in `AppSettings.Normalized()`; (4) `AppSettings` compares by `==`, so the section is a record with content equality instead of a bare `Dictionary` property; (5) AvaloniaEdit's own Ctrl+D delete-line must be removed when the command moves; (6) `ResolveChord` stays fixed (the spec keeps the chords fixed).
- **Proportion:** tasks list signatures, test names and values; no method bodies.
