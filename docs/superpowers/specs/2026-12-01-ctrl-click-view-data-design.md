# Ctrl+click on a view opens its data (design, small change)

## Intent
In the script editor, Ctrl+click on a table or view name should open that object's data tab (what double-click in the
navigator does). Today a table already does; a view opens its definition source in a script tab instead.

## Goals
- Ctrl+click on a view name opens its table tab, like a table.
- F12 and the context menu item keep "go to definition": a view still opens its source.

## Non-goals / anti-goals
- No change for tables, columns, routines, aliases, CTEs (same target for Ctrl+click and F12).
- Ctrl+click must still not break AvaloniaEdit's word selection when the click is not on a resolvable name.

## Approaches
1. Views open data for every gesture: simplest, but loses quick access to a view's definition from the editor.
2. **Chosen (user's pick):** split the gestures. Ctrl+click = data for tables and views; F12 / menu = definition.
   Cost: one extra parameter, doc wording, tests.

## Design
- `ScriptTabViewModel.GoToDefinitionAsync(int offset, bool preferData = false)`. When `preferData` and the symbol is a view,
  call `navigation.OpenTable` instead of `OpenViewDefinition`. Everything else unchanged.
- `ScriptTabView.Hover.cs` `OnLinkPointerPressed` passes `preferData: true`; F12 and the menu item keep the default.
- Wording: `ShortcutCatalog` (F12 and Ctrl+click become two rows), the script shortcuts flyout (`ScriptTabKeys`),
  `docs/shortcuts.md:71`, and the `ScriptNavigation` / `GoToDefinitionAsync` doc comments.
- Tests (`ScriptGoToDefinitionTests`): view with `preferData` opens the table; view default still opens the definition;
  a real Ctrl+left-click pointer press through `OnLinkPointerPressed` (model: `ScriptMultiCursorTests`) opens the data of a
  table and of a view; the shortcut catalog / flyout / docs stay in agreement.

## Left to the builder
Exact row wording in the catalog; where the pointer-press test helper lives.
