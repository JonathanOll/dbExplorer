# Rebindable keyboard shortcuts (design)

## Intent and why
A colleague asked: people do not share the same shortcut habits, so shortcuts should be customisable, "a bit like in
Visual Studio". Users come from Visual Studio, VS Code and Rider. Today shortcuts are hard-coded in ~15 files and nothing
can be changed. The page Settings > Shortcuts is read-only.

## Goals
- Settings > Shortcuts becomes editable, VS style: a row per command with one or several gestures. Press a key to set one,
  "+" adds another gesture, per-gesture remove, per-row reset, page reset, filter.
- Conflicts: binding a gesture already used by another rebindable command in an overlapping scope asks for confirmation
  ("also used by X"); on yes the other command loses that gesture (it may end up **unassigned**). A gesture used by a fixed
  command cannot be taken: the page says "reserved by X".
- Three one-click presets, "Visual Studio", "VS Code" and "Rider". A preset **replaces all the user's overrides**
  (confirmation lists how many custom settings are replaced and which commands lose their key). Rows stay editable after.
- Every place that shows a shortcut shows the user's current one (first gesture, or none): menus (`InputGesture`), tooltips,
  `kbd` hints, F1 card, welcome page, script shortcuts flyout, command palette.
- Bindings persist in the user config and survive restarts; old config files load with the defaults.

## Non-goals (v1)
- Rebinding grid, table tab, navigator tree, diagram, plan, compare, Claude panel keys, AvaloniaEdit editing gestures
  (Ctrl+C/V/X/Z/Y/A, Ctrl+Backspace/Delete, Home/End, arrows), keys inside popups and overlays (palette, quick open,
  completion list), Enter/Esc in dialogs. They stay hard-coded but are **registered in the catalogue as fixed** (below).
- General multi-step chords. The existing Ctrl+K prefix and its second keys stay fixed in v1 (registered as fixed).
- Import/export of a keybindings file; per-connection or per-workspace bindings.
- A remembered "active preset": applying a preset is an action, not a state.

## Anti-goals
- A gesture that breaks typing. Validator: a gesture needs Ctrl or Alt, or is an F-key; a plain key or Shift+key is rejected.
  Ctrl+Alt + letter/digit/symbol is **allowed with a warning** ("on some keyboards, AZERTY for one, this combination types a
  character"): Windows reports AltGr as Ctrl+Alt. No keyboard-layout detection. Existing defaults are exempt from the warning.
- Silently showing a wrong key anywhere (labels are generated or bound, never copied).
- A user binding silently shadowing a fixed key (the reason fixed keys are in the catalogue).
- Slower start-up: the binding table is built cheaply and lazily.

## Constraints
- Repo rules in `CLAUDE.md`: Core has no UI; logic in view models; a new setting goes in config **and** the explicit field
  copy in `ConfigStore.Load`; old files must load; shortcuts agree in code, help and `docs/shortcuts.md`.
- The config JSON is source-generated: new types must be public/internal and AOT friendly (`Dictionary<string,string[]>`).
- Existing tests call `MainShortcuts.Handle` and `ScriptTabKeys.Resolve` with literal keys: keep those entry points working
  with default bindings.

## Approaches
1. **Central table "command id -> gestures + scope" (chosen by the user).** A binding service merges defaults with user
   overrides; the handlers resolve through it; labels are generated. Cost 7-10 days (more with several gestures and the
   fixed entries); conflict detection per scope; presets are plain data.
2. Translation layer in front of the existing switches: fast, but labels and per-scope conflicts end up hacked and defaults
   stay active under the new key. Rejected.
3. Palette commands only: leaves fold, multi-cursor and Ctrl+1..9 (no ids) fixed. Rejected as incomplete.

## Design
- **Model (Core, no Avalonia types):** `Gesture` (key name + modifiers, parse/format, equality) and a `ShortcutCommand`
  catalogue: stable id, title, scope, default gestures (a list), `Rebindable`. Default alternates that are baked into today's
  patterns (numpad variants, AZERTY forms, Shift variants of Ctrl+digit, Ctrl+Cancel/Pause) become ordinary entries of the
  command's gesture list, each editable and removable like any other.
- **Scopes:** `Global`, `ScriptEditor`, plus one per context that has fixed keys (`TableTab`, `Grid`, `Navigator`,
  `Diagram`, `Plan`, `Compare`, `ClaudePanel`, `Popup`, ...). Overlap rule: `Global` conflicts with every scope, a scope with
  itself; two different non-global scopes never conflict. About 50 fixed entries are registered (display only,
  `Rebindable = false`), so the validator and the page know what is reserved and the page lists them greyed with a tooltip.
- **Service:** `KeyBindingService` (defaults + overrides): `Resolve(scope, gesture) -> commandId?`, `GesturesOf(commandId)`
  (empty when unassigned), `Conflicts(commandId, gesture)`, `Validate(gesture)`, `TakeOver(commandId, gesture)` (removes it from
  the other command), `ApplyPreset(preset)` (clears all overrides, then applies the preset with the same take-over rule),
  `Reset(commandId)`. Reads overrides from `AppSettings.KeyBindings` (new section, `Dictionary<string,string[]>` of command id
  -> gestures; **absent id = defaults, empty list = unassigned**; `Normalized()` tolerates null and drops unknown ids) and
  reacts to `SettingsService.Changed`.
- **Handlers:** `MainShortcuts.Handle`, `ScriptTabKeys.Resolve` / `ResolveChord` and `ZoomKeys` look the gesture up through the
  service. Context guards (`!overlay`, script vs table tab) stay as per-command predicates in code. Commands without a gesture
  are simply never resolved; labels, menus and tooltips show nothing for them (no empty parentheses).
- **Labels:** `ShortcutCatalog`, the script flyout (`ScriptTabKeys.Shortcuts`), the F1 card and the palette entries
  (`AppCommand.Shortcut`) are generated from the service; menu `InputGesture` and tooltip/`kbd` literals are bound to the service
  (`KeyLabels` keeps layout-aware printing). The three hand-synced help lists and their agreement tests are replaced by one test
  that the generated lists contain every default. `docs/shortcuts.md` stays the default table and says bindings can be changed.
- **Settings UI:** `ShortcutsSettingsPage` + `ShortcutsPageView.axaml` become editable (capture row, "+" per row, remove per
  gesture, per-row and page Reset, preset picker, warnings, conflict confirmation through `ConfirmAsync`). Fixed rows greyed.
- **Presets:** "Visual Studio", "VS Code" and "Rider" as override sets (data in Core). Rider means its default (IntelliJ-style)
  keymap, not the Visual Studio-compatible one: my call, to confirm when the lists are reviewed. VS Code is close to today's
  defaults. A preset never contains a gesture reserved by a fixed command (a test enforces it); a preset gesture that is the
  default of a command the preset does not mention makes that command unassigned. The builder proposes the mapping lists; the
  user reviews them before merge.
- **Config:** `AppSettings.KeyBindings` section, persisted through `SettingsService`; defaults when absent.
- **Order of work:** (1) Gesture model, catalogue with fixed entries, service, validator, persistence, tests. (2) Migrate
  `MainShortcuts`, `ScriptTabKeys`, `ZoomKeys` to the service. (3) Generated labels. (4) Editable page. (5) Presets. Each step
  ships green.

## Left to the builder
Exact command ids (reuse palette ids where one exists; new ids for fold, multi-cursor, result-tab keys and the fixed entries);
gesture string format; the capture control's look (follow `docs/ui/README.md`); preset contents (proposed, reviewed by the
user); UiShots scene update.
