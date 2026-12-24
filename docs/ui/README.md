# dbExplorer UI: design tokens and conventions

The look is calm and neutral: **one chrome tone** (window, navigator, panel headers, tab strip, status bar) around a lighter
**content area** (editor, grid, toolbars, inputs). Regions are separated by 1 px hairlines and spacing, not by five greys.
Greys are cool with a faint blue tint; a single accent (indigo blue) marks selection, focus, the primary button and the active tab.
Shapes are soft (radius 6 for controls, 10 for cards and flyouts, pill badges). Everything is defined in three files under
`src/DbExplorer.App/Styles/`, loaded at startup from `App.axaml`:

| File | Content |
| --- | --- |
| `Theme.axaml` | colour tokens (light and dark `ThemeDictionaries`), sizes, fonts, radii, and the re-pointing of the Fluent control brushes to the tokens |
| `Icons.axaml` | about 40 vector icons as `StreamGeometry` (24x24, Material-style). No icon font, no bitmaps |
| `Controls.axaml` | control themes (tool button, document tabs, sub tabs), style classes (buttons, inputs, bands, banners, badges, key caps, cards, folding toggles, empty state, spinner) |
| `Plan.axaml` | execution plan cards shared by `PlanView` and `PlanCompareView` (`Border.plannode` + `path`/`selected`, `Border.tile`, `HeatBar` + `low`/`mid`/`high`, `TextBlock.cost` + `mid`/`high`, `PathIcon.warn`/`hint`/`bad`). Not global: a plan view pulls it in with `<StyleInclude Source="avares://DbExplorer/Styles/Plan.axaml" />` |

Screenshots of every screen, light and dark: [`before/`](before) (original), [`after/`](after).
Regenerate with `dotnet run --project tools/UiShots -- <folder>` (in-process, headless, synthetic data in a temp folder,
no real window and no input). See "Screenshots" below.

## Rules

1. **No colour in a view.** Use a `Dbx*` brush with `{DynamicResource ...}` (dynamic, so a live Windows light/dark switch
   repaints). Geometries, sizes and fonts may be `StaticResource`. In code, get a brush with `GetResourceObservable` or a style
   class, never a hex value (grid cell states: use `DbxCellEdited` / `DbxCellNew` / `DbxCellDeleted` / `DbxCellError`).
2. **Icons are monochrome vectors from `Icons.axaml`**: `<PathIcon Data="{StaticResource IconTable}" />`, tinted with `Foreground`
   (`DbxIcon`, or inherit the text colour). Colour only carries meaning: run green, stop and error red, warning amber, info and
   accent blue, success green. Engine icons (`EngineIcon`) are neutral: the per-connection colour chip is the only colour identity
   of a connection. Table and view differ by shape (`IconTable` / `IconView`), not by hue.
3. **Buttons**: one primary per dialog or toolbar (`Classes="accent"` or `primary`), the rest secondary (default), `subtle` or
   `ghost`; toolbars use `Theme="{StaticResource DbxToolButton}"` with `Tag="{StaticResource IconX}"` (icon) and optional
   `Content`. Every icon-only button has a tooltip that includes its shortcut. Destructive confirmation = `Classes="danger"`.
   Default / cancel buttons are never changed by styling.
   A rebindable shortcut is never written as a literal: it comes from the key bindings (`Views/ShortcutExtensions.cs`), so a
   change in Settings repaints what is open. `InputGesture="{views:ShortcutGesture file.new-script}"` on a menu item,
   `ToolTip.Tip="{views:ShortcutText 'New SQL script', file.new-script}"` ("New SQL script (Ctrl+N)", no parentheses when
   unassigned), and a key cap `<Border Classes="kbd" IsVisible="{views:ShortcutHas id}"><TextBlock Text="{views:ShortcutKey id}" />`
   (hidden when unassigned; wrap it in a `Panel` that keeps any other visibility condition). Fixed keys (`F2`, `Delete`,
   `Enter`, `Esc`, `Alt+F4`, the grid and chord keys, `F5` of the navigator) stay literal. Test: `ShortcutLabelsTests`.
4. **Disabled means dimmed + a tooltip that says why** (`ToolTip.ShowOnDisabled="True"`).
5. **Status is coloured and has an icon**: banners use `Border.banner` + `error` / `warn` / `info` / `success` and a `PathIcon.bi`.
   Inline field validation: the input gets `Classes="error"` and a `TextBlock.fielderror` line under it.
6. **Dialogs**: header band (`DbxPanelHeaderBg`), body on `DbxContentBg`, footer band (`DbxWindowBg`) with the buttons on the
   right; the primary button has `Classes="accent"`.
7. **Keyboard focus is always visible**: Button, ToggleButton, CheckBox, RadioButton, ListBoxItem, TreeViewItem get a 2 px accent
   ring (`FocusAdorner`, keyboard only); TextBox / ComboBox get an accent border plus a soft glow; tabs an inset ring. Do not set
   `Focusable="False"` or your own focus visuals on a control a user can tab to.
8. **Keep startup lean**: no heavy templates, effects, large fonts or images. Transitions are 120 ms on Background / BorderBrush
   only. The AvaloniaEdit theme stays inside `ScriptTabView` (lazy). A drop shadow only on the overlay cards (quick open, search, command palette).
9. **Settings override tokens: views must not hard-code what a setting changes.** These values are replaced at run time by
   `AppearanceApplier` (Settings dialog, `Appearance/`): the accent family (`DbxAccent`, `DbxAccentStrong`, `DbxAccentButtonBg`,
   `DbxAccentButtonHover`, `DbxOnAccent`, `DbxAccentSoft`, `DbxAccentSoftHover`, `DbxFocusRing`, `DbxLink`, plus the tinted
   `DbxRowHover` / `DbxRowSelected` / `DbxRowSelectedInactive` / `DbxEditorSelection` / `DbxEditorCurrentLine`), `DbxGridRowHeight`,
   `DbxRowHeight`, `TreeViewItemMinHeight` (density 24 / 28 / 32), `DbxGridFontSize`, `DbxEditorFont`, `DbxEditorFontSize`,
   `DbxGridZebra` (transparent when shading is off) and `DbxUiScale`. A view reads them with `{DynamicResource ...}` and never
   writes `FontSize="13"` or a fixed row height for the SQL editor or the grids. Accent colours are changed in place on the
   existing brushes, so never copy an accent brush into a field: bind it. Every accent preset keeps 4.5:1 between `DbxOnAccent`
   and `DbxAccentButtonBg` (test `AccentContrastTests`).
10. **UI scale is a layout transform around each window's content** (`UiScaleHost`, `LayoutTransformControl` bound to
   `DbxUiScale`, inserted around the window's content presenter). Chosen over scaling the font tokens because hard-coded sizes,
   icons and row heights would not follow a font change, and over a render transform because that does not re-measure
   (clipping). Popups (menus, combo lists, tooltips) are separate top-levels and stay at 100 %. Check a new view at 125 %
   (`main-table-settings`, `script-settings` scenes).

## Sizes and shapes

UI font 13 px (Segoe UI, the system font), small 11.5, grid 12.5 px in Consolas, h1 20, h2 15. Tree row pitch 28, grid row 28,
toolbar 40, document tab strip 38, sub tab strip 36, text box / combo 32, button 30.

| Token | Value | Use |
| --- | --- | --- |
| `DbxRadius` (`ControlCornerRadius`) | 6 | buttons, inputs, menu items, tree and list rows, tooltips |
| `DbxRadiusXs` | 2 | tiny marks: bars, swatches, indicators |
| `DbxRadiusSm` | 4 | key caps, small chips |
| `DbxRadiusMd` | 8 | `Border.surface`, plan operator cards |
| `DbxCardRadius` (`OverlayCornerRadius`) | 10 | cards, dialogs, flyouts, menus, combo popups, quick-open card |
| `DbxPillRadius` | 99 | badges |
| `DbxRowHeight`, `DbxGridRowHeight` | 28 (**configurable**: 24 / 28 / 32) | tree pitch, data grid rows |
| `DbxToolbarHeight` / `DbxTabHeight` / `DbxSubTabHeight` / `DbxControlHeight` | 40 / 38 / 36 / 32 | |
| `DbxFontSize` / `DbxSmallFontSize` / `DbxGridFontSize` / `DbxH1FontSize` / `DbxH2FontSize` | 13 / 11.5 / 12.5 / 20 / 15 | `DbxGridFontSize` is **configurable** and also sizes the grid column headers. Dialog titles use `TextBlock.h2` (no separate token) |
| `DbxBadgeFontSize` | 11.5 | text of a `Border.badge`, set by the style: views do not set `FontSize` on badge text |
| `DbxMonoFontSize` | 12 | code, identifiers and SQL snippets in `DbxMonoFont` outside the editor (the editor uses `DbxEditorFontSize`) |
| `DbxMonoFont`, `DbxCardShadow`, `DbxFocusGlow`, `DbxFocusGlowError`, `DbxFocusInset` | | font and box shadows (focus glow of inputs, inset ring of tabs) |
| `DbxEditorFont`, `DbxEditorFontSize`, `DbxUiScale` | Cascadia Mono (else Consolas), 13, 1.0 | **configurable** (Settings > Editor / Appearance), see rule 9 and 10 |

## Tokens

| Token | Light | Dark | Use |
| --- | --- | --- | --- |
| `DbxWindowBg` | `#F3F5F8` | `#181A1F` | window, status bar, dialog footers (chrome) |
| `DbxNavBg` / `DbxPanelHeaderBg` / `DbxTabStripBg` | = `DbxWindowBg` | = `DbxWindowBg` | navigator, panel headers, document tab strip: same chrome family, kept as separate names |
| `DbxContentBg` | `#FFFFFF` | `#1F2228` | editor / grid area, active tab, dialog body |
| `DbxToolbarBg` | `#FFFFFF` | `#1F2228` | toolbars, sub tab strip (= content on purpose; a hairline separates) |
| `DbxInputBg` | `#FFFFFF` | `#1A1D22` | text boxes, combo boxes |
| `DbxSurface` | `#FFFFFF` | `#262A32` | raised: cards, tooltips, menus, flyouts, combo popups |
| `DbxBorder` / `DbxBorderSubtle` / `DbxBorderStrong` | `#D3D8E0` / `#E5E8EE` / `#8992A1` | `#343841` / `#2A2E35` / `#6D7685` | control borders / hairlines between regions / check box and radio outlines (3:1) |
| `DbxSplitter` | `#F3F5F8` | `#181A1F` | splitter (chrome, accent on hover) |
| `DbxText` / `DbxTextDim` / `DbxTextFaint` | `#1B222C` / `#556070` / `#5E6877` | `#E6E9EE` / `#A4ACB9` / `#949DAB` | text levels. Dim and faint are at least 4.5:1 on window, content, input, toolbar and surface in both themes |
| `DbxAccent` / `DbxAccentStrong` | `#3E63DD` / `#3354C5` | `#7C97F5` / `#9BB0F8` | accent strip, links, selection marks / pressed |
| `DbxAccentButtonBg` / `DbxAccentButtonHover` / `DbxOnAccent` | `#3E63DD` / `#3556CC` / `#FFFFFF` | `#4565E0` / `#4C6BE3` / `#FFFFFF` | primary button |
| `DbxAccentSoft` / `DbxAccentSoftHover` | `#E4EAFD` / `#D8E1FB` | `#29335E` / `#313D70` | selected tree / list row, selected choice, hovered card |
| `DbxFocusRing` | `#3E63DD` | `#8CA3F7` | keyboard focus ring (4.8:1 or more on the backgrounds) |
| `DbxHover` / `DbxPressed` / `DbxButtonBg` | `#E9ECF1` / `#DEE2E9` / `#FCFCFD` | `#2B2F37` / `#343942` / `#2A2E36` | hover / pressed / secondary button fill |
| `DbxLink` | `#3556C4` | `#8AA3F7` | foreign-key values, links |
| `DbxGridHeaderBg` / `DbxGridFilterBg` | `#F5F7FA` / `#FBFCFD` | `#252930` / `#1D2025` | name band over the lighter filter band |
| `DbxGridLine` / `DbxGridZebra` | `#EDEFF3` / `#FAFBFD` | `#2B2F36` / `#22252C` | row lines, alternate rows |
| `DbxColumnFlash` / `DbxColumnFlashHeader` | `#FFE27A` / `#FFC933` | `#6E5B12` / `#9A7F10` | short highlight of a result grid column (`DataGridCell.flash` / `StackPanel.flashHeader` in `ResultGrid`) when it is jumped to |
| `DbxRowHover` / `DbxRowSelected` / `DbxRowSelectedInactive` | `#F1F4FA` / `#DCE5FD` / `#E8EDF8` | `#262A33` / `#2C3A6E` / `#2A3050` | grid rows |
| `DbxCellEdited` / `DbxCellNew` / `DbxCellDeleted` / `DbxCellError` | `#55F2B600` / `#4429A329` / `#44D32F2F` / `#C8372D` | `#66E8901A` / `#5538C26A` / `#4DE5534B` / `#F2766E` | grid cell states: edited amber, new row green, deleted row red (with strike-through), error border. Translucent, so they read over zebra and selection; `DbxCellError` is opaque (border) |
| `DbxEditorSelection` / `DbxEditorCurrentLine` / `DbxEditorGutterText` / `DbxEditorGutterBorder` | `#C9D7FB` / `#F5F7FC` / `#8892A2` / `#E5E8EE` | `#34437F` / `#252931` / `#687180` / `#2A2E35` | SQL editor, read by `ScriptTabView` (not the grid tokens). The current line is a fill only, no outline; line numbers stay dim |
| `DbxSyntaxKeyword` / `Function` / `Type` / `Number` / `String` / `Comment` / `Operator` / `Variable` / `Identifier` | `#2F4FC2` / `#7A5A1E` / `#137480` / `#0C7552` / `#A8381C` / `#667080` / `#5A6472` / `#8B3FA8` / `#305F8A` | `#7EA6F7` / `#DDCB8E` / `#4EC9B0` / `#B5CEA8` / `#E39A7A` / `#8A94A3` / `#B4BCC8` / `#C9A0F0` / `#9CDCFE` | SQL syntax colours (`SqlColorizer`, per engine through `SqlHighlighter`): keywords take the accent's blue, functions ochre, types teal, numbers green, strings (and `$$` bodies) brick, comments grey, operators dim, `@var` / `$1` / `:name` purple, quoted identifiers steel blue. Plain names and punctuation keep `DbxText`. Each is at least 4.5:1 on `DbxContentBg` and `DbxEditorCurrentLine`; switched live with the theme |
| `DbxError` + `Bg` / `Border` / `Text` | `#C8372D` `#FDEDEB` `#F3C2BD` `#8F2A22` | `#F2766E` `#3A1F1E` `#6E3631` `#FFA39B` | error banner, badge, icon, `fielderror`; `DbxError` also draws the wavy underline under the token a failed statement points at (`ErrorSquiggleRenderer`) |
| `DbxWarn` + `Bg` / `Border` / `Text` | `#B45F06` `#FFF5DC` `#EFD595` `#6B4200` | `#E8B04C` `#3A2E14` `#6E5A2A` `#F2C46D` | warning banner, read-only badge |
| `DbxInfo` + `Bg` / `Border` / `Text` | `#3E63DD` `#EAEFFD` `#C5D2F8` `#243B8F` | `#8CA3F7` `#222B52` `#3B4A8A` `#B3C2FB` | info banner |
| `DbxSuccess` + `Bg` / `Border` / `Text` | `#1A8044` `#E8F6EC` `#BCE0C9` `#165F36` | `#4CC27A` `#17301F` `#2A5C3A` `#85DDA5` | success banner and badge, connected dot |
| `DbxRun`, `DbxStop` | `#1A8044`, `#C8372D` | `#4CC27A`, `#F2766E` | run, cancel icons |
| `DbxDanger` / `DbxDangerHover` | `#C8372D` / `#B32F26` | `#C9382F` / `#CC3C33` | `Button.danger` fill (white text, 5:1) |
| `DbxIcon` | `#5F6B7B` | `#9AA3B2` | default icon colour |
| `DbxIconFolder` / `Table` / `View` / `Key` | `#A98B57` `#5E7391` `#7F70AE` `#B08718` | `#BBA371` `#8CA0BD` `#A196CC` `#D1AE4A` | muted icon tints (tables and views are told apart by shape) |
| `DbxThumb` / `DbxThumbHover` / `DbxThumbPressed` | `#C2C8D2` / `#98A1AF` / `#76808F` | `#4A505B` / `#6B7380` / `#8A92A0` | scroll bar thumb (not used by views) |
| `DbxScrim` | `#4D0F1626` | `#B8000000` | quick-open backdrop |

The `DbxEnginePostgres` / `SqlServer` / `Sqlite` tokens are gone: engines are not colour coded.

## Vocabulary (classes and themes)

Themes (`Theme="{StaticResource ...}"`): `DbxToolButton`, `DbxDocTabControl` + `DbxDocTabItem`, `DbxSubTabControl` + `DbxSubTabItem`.

| Class | On | What it does |
| --- | --- | --- |
| *(none)* | `Button` | secondary: soft fill, thin border, rounded 6, min height 30 |
| `accent` (alias `primary`) | `Button`, `DbxToolButton` | primary: filled accent, white text |
| `danger` | `Button`, `DbxToolButton` | destructive confirmation: filled red, white text |
| `subtle` | `Button` | quiet filled, no border |
| `ghost` | `Button` | transparent, no border, rounded hover (plain text button in a toolbar) |
| `link` | `Button` | link colour text |
| `card` | `Button` | whole clickable card (welcome actions), hover = accent soft |
| `run` `stop` `link` `tint` `close` | `DbxToolButton` | coloured icon (green / red / link / accent) or 10 px close glyph |
| `segment` | `ToggleButton` | option chip, checked = accent soft fill + accent border. Put several in a horizontal `StackPanel` (Spacing 6) |
| `fold` (+ `header`) | `ToggleButton` | folding toggle with a chevron (`IconChevronRight` closed, `IconChevronDown` open). `fold`: quiet dim 11.5 "Details" link; `fold header`: the whole header strip of a card (full width, padding 12,10). Checked paints no accent, hover = `DbxHover` |
| `choice` | `ListBoxItem` | selectable card (engine picker): selected = accent soft fill + accent border. Use a horizontal `ListBox` |
| `error` | `TextBox`, `ComboBox` | error border and error focus glow; add `TextBlock.fielderror` under it |
| `bare` | `TextBox` | no frame, no glow (search box inside a card; `search` is also accepted) |
| `fielderror` | `TextBlock` | 11.5 px error text for an inline validation line |
| `fieldwarn` | `TextBlock` | the same in `DbxWarn`: a change that was applied with a warning |
| `h1` `h2` `title` `section` `dim` `faint` `small` | `TextBlock` | 20 semi-bold / 15 semi-bold / semi-bold / 11.5 dim semi-bold label, written in sentence case / dim / faint / 11.5 |
| `panelHeader` | `Border` | panel title strip: chrome, hairline below, 40 high |
| `toolbar` | `Border` | toolbar band: content colour, hairline below, 40 high, padding 8,4 |
| `vsep` | `Border` | 1 px vertical separator between toolbar groups |
| `banner` + `error` `warn` `info` `success` | `Border` | status band; its icon is a `PathIcon` with `Classes="bi"` |
| `badge` (+ `warn` `error` `info`/`ok` `success`) | `Border` | pill chip; its `TextBlock` (direct child, or in a `StackPanel`) gets `DbxBadgeFontSize`: do not set `FontSize` locally |
| `kbd` | `Border` > `TextBlock` | key cap; also fine inside a tooltip (`ToolTip.Tip` = horizontal `StackPanel` of a text and a `Border.kbd`) |
| `surface` | `Border` | raised panel: surface colour, hairline, radius 8 (`DbxRadiusMd`), no padding |
| `card` | `Border` | `surface` + padding 16 + radius 10: standard container for a group of content |
| `empty` | `StackPanel` | empty state: centered, max width 380; children: `PathIcon` (36 px, faint), `TextBlock.h2` title, `TextBlock.dim` hint, optional `Button.accent` |
| `spin` | `PathIcon` | rotates while its own `IsVisible` is true (bind `IsVisible` on the icon itself, not on a parent) |
| `thin` | `ProgressBar` | 3 px bar |
| `danger` | `MenuItem` | error-coloured text and icon (Delete). Gesture text is already dim, right-aligned |
| `dim` | `PathIcon` | `DbxIcon` colour |

Stock controls that are restyled without a class: `TextBox`, `ComboBox` (+ popup), `CheckBox`, `RadioButton`, `ToggleButton`,
`ListBoxItem`, `TreeViewItem` (rounded rows with 2 px side margin), `MenuItem` / `ContextMenu` / `MenuFlyout`, `ToolTip`,
`ScrollBar` (slim, no arrows, thumb grows on hover), `ProgressBar`, `GridSplitter`, `DataGrid` (header, rows, selection,
current-cell frame: 2 px accent, inside the cell).

## Components

- **Navigator**: header "Connections" (normal case) with one "+" menu (connection, folder, group, DBeaver import), Refresh and
  Collapse; a filter box under it (clear button, `Esc` clears, `Down` enters the tree, `Ctrl+F` focuses it). `TreeView` with 28 px
  rows and rounded accent-soft selection. A connection row is the shared `ConnectionRow` (colour chip chosen by the user, a neutral
  engine icon with a state dot: green connected, ring disconnected, red failed; a trailing lock, spinner or failure icon; a
  tooltip with host, database and state). Folders and schemas show counts. The Groups section comes last. Empty state ("No
  connections yet") and "No match" state. Context menus are state-aware (Connect / Retry / Disconnect) with icons and gestures;
  `Delete` is `MenuItem.danger`. Drag a connection onto a folder or a group (the target is highlighted). Drag a folder before or
  after another folder (a 2 px accent insertion line; no nesting); the folder menu also has "Move up" / "Move down".
  A document connection (DynamoDB) has the `IconDocumentDb` engine icon (braces; `EngineIcon` picks it by family through
  `EngineCapabilities`), one "Tables (n)" node and its tables (`IconTable`, menu: **Open** in a document tab, `Enter`, and "Copy name"); a table opens on a "Keys" node (`IconKey`: `pk (S)`, partition first) and an "Indexes" node (`IconIndex`: `gsi1 · global · gk (S), gs (N) · ALL`, ellipsis and tooltip when long), each described on first expansion only (one cached describe per table, an error row with the stage message on failure); its tooltip reads
  "Amazon DynamoDB · eu-west-3 · profile dev-sso" (or the endpoint). Its menu says "New PartiQL script" (enabled, `NewScriptLabel`) and dims "ER diagram" and "Add to group…"
  with the reason as tooltip ("Not available for DynamoDB.", "No foreign keys in DynamoDB."; `NoNewScriptTip` is the reason of a connection with neither SQL nor PartiQL); the same
  commands reached another way (shortcut, palette, drag onto a group) refuse with that message in the status bar.
  "Go to table…" stays enabled: a DynamoDB table opens in a tab, so the table picker lists the tables.
  Everywhere else a relational feature is offered for a DynamoDB connection or tab it is dimmed with one of the spec's sentences,
  all from `ConnectionNodeViewModel` (`NotAvailableTip`, `NoDiagramTipFor`, `NoPlanTipFor`, `NoSqlExportTipFor`, `NoEditTipFor`,
  `NoDataSearchTip`): the palette rows (connection rows use the engine icon), File > New SQL script / Open script file, Upgrade
  database, the welcome "New SQL script" card, the plan and statistics entries while a document tab is active, and the data search
  connection combo (the DynamoDB row stays listed, dimmed, "Would require a full Scan of every table."). A read-only DynamoDB row's
  tooltip says only "Read-only".
  Double-click, `Enter` or the menu's "Open" on a table opens its document tab; the menu also has "Copy name".
  Scenes: `navigator-dynamodb`, `navigator-dynamodb-tooltip`, `navigator-dynamodb-keys`.
- **Environment** ([docs/environments.md](../environments.md)): always `views:EnvironmentBadge` (a word on a status-tinted pill:
  success, info, warn, error for DEV, TEST, PRE-PROD, PROD), wherever a connection is named. Script and table tabs of a
  production connection add a `banner error` line. The write confirmation (`ProductionDialog`) focuses Cancel. Scenes: `environment-*`.
- **Document tabs**: `DbxDocTabControl` / `DbxDocTabItem` (main window: `MainDocTabControl`, with a "+" new script button and a tab
  context menu: close, close others, close to the right, close all, reopen). Chrome strip with a hairline; tabs have rounded top
  corners; the active tab takes the content colour and a short accent bar on top. Header = colour chip, type icon
  (`TabViewModel.IconKey`), title, dirty dot (`HasUnsavedWork`), lock, close button. Drag a tab sideways to reorder it: past a
  6 px threshold the dragged tab dims (`TabItem.dragging`) and a 2 px accent line (`TabDropMarker`, in `MainDocTabControl`'s
  template) shows where it lands; the tabs move once, on release (`MainViewModel.MoveTab`, `MainWindow.TabDrag.cs`). Releasing
  far above or below the strip cancels. A click, the close button, middle-click and the context menu are unchanged.
- **Secondary tabs** (Data / Structure, script results): `DbxSubTabControl` / `DbxSubTabItem`, clean underline with a rounded
  accent bar under the active tab and a soft hover pill.
- **Table tab**: banners, the Data / Structure tabs, then an actions-only toolbar (reload, Filters toggle with a count | add row,
  delete (becomes "Delete 3 rows") | define key and the read-only badge docked right), the WHERE row (autocomplete under the box as a name is typed or on `Ctrl+Space`, clear button, "Apply filters",
  "Not applied yet"), filter chips with "Clear all", the grid, a **pending-changes bar** (counts, "Revert", "Review and save…")
  and a **status strip** (paging `Alt+Left` / `Alt+Right`, "Rows 1–200 of N", "Count rows", elapsed time, "N rows selected").
  Overlays for loading, empty, no match and failed loads; a warning strip when the rows shown are from the previous query.
  The grid header is a name band (type-aware, sort in accent, context menu) over a lighter filter band with typed hints. Edited
  cells are bold with a "Was: …" tooltip; empty cells of a new row say `DEFAULT`. `Ctrl+C` / `Ctrl+Shift+C` copy, `Delete`, `Insert`,
  `Alt+Enter` opens the value viewer (full text, JSON indented, hex for binary).
- **Document table tab** (`DocumentTabView`, a DynamoDB table): one tab per connection and table (opening it again shows it).
  The production banner (`Production · name · region or endpoint`, plus "Read-only: writes are refused." when read-only), the
  error banner with Reload, the Data / Structure sub-tabs, then on Data an actions-only toolbar (Reload | the item viewer
  toggle, `IconItem`, "Show the selected item", no shortcut), then the key bar: "Read from" (the table or an index, picked by
  position; shown only when the table has an index), the partition value box labelled with the key attribute (blank = Scan),
  the sort key operator and its value boxes (shown only when the chosen key schema has a sort key; two boxes for between), each
  with its `fielderror` line, and **Read**, the one accent button (`Enter` in any box). Under it the filter rows (attribute,
  operator, type, value, remove; "Add filter"), whose section says and tooltips "Applied after reading: ...". A `banner info`
  line explains a short or empty page. The grid is a plain `ResultGrid`: no filter row, no header sort, no in-grid edit; its cell menu
  copies whole items with "Copy as > JSON", dims "SQL INSERT / UPDATE", and has **Edit…**, **New item** and **Delete item**
  (danger class), each dimmed with the reason as tooltip (delete also for several rows). The toolbar has the matching icon
  buttons (tooltips and `AutomationProperties.Name`). Edits go through the **item editor** (`DocumentItemEditorDialog`):
  header (title, table), read-only key strip, the JSON editor, the error list (`Line n, column m: ...`), change summary and
  size line, a banner area (`banner warn` / `banner err`: conflict with "Load the current item", missing item, failure,
  unknown result) and the footer, where **Save** is the only accent button (its tooltip says why it is disabled).
  `Ctrl+Enter` saves; `Esc` cancels and asks "Discard your changes?" only when the text changed. A delete asks with a danger
  `ConfirmRequest` (red "Delete", Cancel focused); on production the write confirmation replaces it. Scenes: `document-edit`,
  `document-edit-error`, `document-edit-conflict`, `document-delete-confirm`, `document-edit-production`, `document-edit-menu`. The status strip pages by
  cursor (Previous / "Page N" / Next, no last page, no page jump; a dimmed Next says why), then the status text (mode, page,
  items, read / returned with filters, RCU) and, right, the estimate ("about N (AWS estimate)") or "N items so far". A tab
  restored or reopened shows the "Not loaded" state with a secondary Reload and reads nothing until F5. A Scan of a big table
  asks first (`ConfirmRequest`, danger tone: red "Scan", Cancel is the default and focused).
  The **item viewer** is a side panel right of the grid (a `GridSplitter`, 360 px, keeps the dragged width while closed) that
  follows the grid's selected row: a header with "Copy as JSON" (the whole item, numbers as written), then a `TreeView` of
  `name (TYPE) value` rows (type code faint, value in mono, wraps). Lists, maps and sets open one level at a time: a node
  builds its children when it opens, so a deep or huge item costs its attributes only. Strings up to 4,000 characters show in
  full, longer ones are cut with "…" (copy gives all of it); binary shows as base64; an empty string or set says "empty". A
  node's menu has "Copy value" and "Copy as JSON". No row selected: "Select an item to read its attributes." `Alt+Enter` on a
  cell still opens the value viewer. The **Structure** sub-tab shows the tab's cached describe as plain text (Table, Keys,
  Indexes, Capacity, Items and size with the AWS estimate note, Stream and TTL; `unknown` / `Off` when absent), an error
  banner when the describe failed, "Not described yet" before the first read; its Reload is F5 (describe and read page 1).
  The Stream and TTL section reads, in the same two-column rows: Stream (`On: <view type> · ...` or `Off`), Stream ARN with an icon
  copy button (tooltip "Copy the stream ARN", automation name), Label, a dim note "dbExplorer does not read stream records.",
  TTL (`On: <attribute> (epoch seconds)`, `Off`, or `unknown (...)`, never `Off` for a read that failed) and, when it is on, a dim
  48-hour note. The toolbar of the sub-tab has **Sample 50 items** (a secondary button, never accent; the tooltip says it is one
  Scan, billed like a read, and after a refusal that it needs `dynamodb:Scan`). A sample adds an "Attributes seen in the first N
  items read" section at the end (name, types, percentage, `key`) and a dim footnote that it is not the whole table.
  **Export** of a document grid opens the same export dialog as a table, with CSV, TSV, JSON and Markdown only (SQL `INSERT` and
  Excel are hidden, not dimmed), a one-sentence note under the format list, and "All rows" (re-reads every page; a big Scan asks
  first) or, when nothing remains to read, dimmed with the reason.
  The **connection dialog** of a DynamoDB connection has, in its Advanced fold (opened by itself when one of its fields is in
  error), the Endpoint and the **Role ARN** field (shown for every source but a local emulator; label "Role ARN", watermark
  `arn:aws:iam::123456789012:role/name`, hint "Assumed with the credentials above. Leave empty to use them directly."). A
  malformed ARN gets the `error` class and a `fielderror` line once a test or a save was asked for. Scenes:
  `connection-dialog-dynamodb`, `connection-dialog-role`.
  Scenes: `document-tab`, `document-scan-confirm`, `document-structure`, `document-structure-ttl` (stream on, TTL on),
  `document-structure-ttl-unknown` (TTL denied), `document-sample`, `document-export`, `document-item`.
- **PartiQL tab** (`PartiQlTabView`, a script tab of a DynamoDB connection): the script toolbar (Run, the one accent button,
  Run all, Stop), the editor (AvaloniaEdit with `PartiQlHighlighter` and the completion popup), an amber scan band under it
  ("This SELECT has no condition on the partition key: it scans the whole table.") and the results strip. It is its own view,
  not a mode of `ScriptTabView`, and loads lazily with the first PartiQL tab. Its result template (`PartiQlResultTab`: statement
  card, `ResultGrid` of items, page note `n items · x ms · r RCU · more available`, the **Load more** button, error and
  `Refused:` cards) lives in `PartiQlTabView.axaml`, not in `ScriptTabView.axaml`. A scan of a big table asks first (danger
  `ConfirmRequest`, red "Scan", Cancel focused). Keys are the script tab's (`ScriptTabKeys`); its flyout lists those that apply.
  A run that contains a write on a production connection asks first (Cancel focused).
  Scenes: `partiql-tab`, `partiql-scan-warning`, `partiql-load-more`, `partiql-error`, `partiql-scan-confirm`, `partiql-write-confirm`.
- **Structure sub-tab**: columns, foreign keys and indexes share the height (`SharedHeightPanel`): a short section takes
  what it needs, the long ones split the rest and scroll their own rows (`ContentHeightDataGrid`). Never give a `DataGrid`
  an unbounded height (inside a `StackPanel` or a `ScrollViewer`): rows become unreachable and the scroll jumps.
  A filter box sits above them (`StructureFilterBox`, `Ctrl+F` focuses it while this sub-tab is open, `Esc` or its cross clears
  it): case-insensitive, every word must match the same row's visible text (name, type, key, references, nullability; an index
  also "unique"). Titles read "COLUMNS (3 of 12)", a section with no match is hidden, and nothing matching shows the "No match"
  empty state with a "Clear the filter" button. The text survives a refresh. Scenes: `table-structure-filter`, `table-structure-nomatch`.
- **Copy and export** (both grids, [docs/export.md](../export.md)): drag, `Alt+click` or `Shift+arrows` select a rectangle,
  `Ctrl+click` on a header or `Ctrl+Space` whole columns (cells lit like selected rows). The cell menu starts with Copy, Copy with
  headers, Advanced copy, "Copy as", Export and Select column. `ExportDialog` and `AdvancedCopyDialog` have the options on the
  left and a monospace preview on the right. Scenes: `grid-selection`, `export-dialog`, `export-dialog-sql`, `advanced-copy`.
- **Result comparison** (`CompareView`, [docs/compare.md](../compare.md)): a document tab. Toolbar (wraps): previous / next
  difference (`Shift+F8` / `F8`) with "2 of 6", "Only differences", the Key / Position segments, a Columns flyout, the text
  options and "Swap A and B". Under it the two sides, count badges, the matching rule, then warning banners (loaded rows only,
  duplicate keys) and an info banner (columns of one side). The grid marks rows through `IMarkedRow`: the first column says
  what happened in words, changed cells are bold and read "old → new", removed rows are struck through. Scenes: `compare`,
  `compare-differences`.
- **Script tab**: one-row toolbar: Run (accent) and Run all, "Run on group" menu, row-limit dropdown with presets, Statistics
  toggle, icon-only Open and Save, progress + elapsed time + Stop only while running, connection badge (+ read-only badge) and a
  shortcuts flyout. Editor with find (`Ctrl+F`), `Ctrl+/` comments, gutter marks per statement that ran. Results: a run summary
  line, result tabs titled `1 · SELECT … FROM orders`, a result line (`N rows · X ms`, "Showing first 1,000 rows" with
  "Raise limit"), a failed statement gets an **error card** (no result line under it): title, a `line 3, col 15` badge
  when the engine says where, the duration, the message, the failing lines in a code well (error line on `DbxErrorBg`, the token
  underlined) and "Go to error" (or "Go to statement" without a position), "Copy", "Explain with Claude". The editor underlines
  the token with a red wave (tooltip = the message) until that text is edited. Where each engine puts the position:
  `IDbDriver.TryLocateError`. A statement the read-only guard blocks keeps an amber band with a lock.
  Statements with nothing to show get no tab; a run made only of them shows a check mark with the outcome instead.
  Chords: `Ctrl+Enter` / `F5` run here, `Ctrl+Shift+Enter` / `Ctrl+Shift+F5` run on the group, `Esc` stops a run, `F6` switches pane,
  `Ctrl+1…9` pick a result tab (`ScriptTabKeys`).
  Editing: a right-click menu (run, run all, explain plan | format, line and block comment | cut, copy, paste | select all;
  gestures on the right, disabled items say why), line commands (`Alt+Up/Down` move, `Shift+Alt+Up/Down` duplicate, `Ctrl+D`
  delete, `Shift+Alt+A` block comment, `Ctrl+F3` next occurrence; text logic in Core `LineEdits`, one undo step each) and font
  zoom (`Ctrl+wheel`, `Ctrl+=` / `Ctrl+-` / `Ctrl+0`: the Editor font size setting). Caret highlights (`CaretHighlights`, from
  Core `SqlTextMap`, so strings and comments never count): the bracket pair at the caret gets a `DbxPressed` box with a
  `DbxBorderStrong` hairline; the other occurrences of the identifier under the caret a quiet `DbxHover` fill, after a 250 ms
  pause, never for keywords nor for more than 200 hits. No new colour tokens: both stay neutral whatever the accent preset.
  While the editor is empty a faint hint at its bottom right names `Ctrl+Space` and right-click (the run keys are only in the
  results' empty state, never twice). Before a run, an UPDATE / DELETE without WHERE opens a `banner warn` band over the
  editor: "Don't run" is the accent button and has the focus (`Enter` / `Esc`), then "Run anyway" and the ghost "Run, don't
  ask again here" (per tab). A read-only connection and an estimated plan are never asked. Scenes: `script-empty`, `script-write-check`.
  After it, a run with query parameters opens a `banner info` band (icon `IconParameter`): one row per parameter, its name
  in mono, a mono value box (focused, text selected), a type dropdown and a NULL check box; a wrong value gets a `fielderror`
  under its row. "Run" is the accent button (`Enter`), "Cancel" `Esc`; the editor menu's "Parameters…" opens it with
  "Save". Scene: `script-parameters`.
  Several cursors (`Ctrl+F3` adds the next occurrence, `Ctrl+Shift+L` all of them, `Alt+click`, `Ctrl+Alt+Up/Down`,
  `Shift+Alt+I`, `Alt+drag`; `Esc` or a click goes back to one): AvaloniaEdit keeps the primary caret and selection,
  `MultiCaretRenderer` paints the others with the same selection brush and caret (blinking with it); the edits come from
  Core `MultiEdits` / `MultiLineEdits` (one undo step each; undo and redo bring the cursors back through `MultiCursorHistory`).
  While there are several, a faint "3 cursors" / "3 selections" with an `Esc` key cap sits at the editor's bottom right (where
  the empty-editor hint goes); the completion list opens only when every cursor typed the same word. Scene: `script-multicursor`.
  Hover and go to definition (Core `SqlNameResolver`, read like the completion, from the loaded schema only): a 400 ms pause
  on a name opens a card in the completion detail style (`SqlHoverCard`, styles in `SqlHoverStyles.axaml`, loaded on first use):
  a table lists its first 12 columns with types, the key icon and `→ target` of foreign keys; a column its type, nullability,
  keys and table; an alias or a CTE what it stands for; a function its signature. On the red underline of a failed statement
  the card shows the error first (no second tooltip). Moving off the name, scrolling or typing hides it. While `Ctrl` is held a
  name that can be gone to is underlined in `DbxLink` with a hand cursor; `Ctrl+click` opens the data of a table or view, `F12` and
  the menu's "Go to definition" (disabled with the reason) open the table, the column's table, a view's or routine's
  definition, or select an alias's or CTE's declaration (`Ctrl+click` goes there too for all but views). Scene: `script-hover`.
- **Action tab** (`ActionTabView`, steps in `ActionStepView`): a short, typeset runbook, never a dashboard. A toolbar
  without title (the "Nothing runs until you press Run." hint or "Proposed by Claude Code...", **Show all SQL**, minimise
  all, Save, "Save as…") over a `DbxWindowBg` page with one centred column (880 px at most). The document header scrolls
  with it: the tab's icon in a `DbxAccentSoft` square, the title (20 semibold), the introduction, a chip per connection
  used (colour bar, engine, name, environment badge, lock) and the run summary with one bar segment per step (state colour,
  tooltip in words). Consecutive steps of a `section` share one heading with a hairline. A step is a 48 px timeline gutter
  (round marker: the step's icon, spinner, green check, red cross or amber warning, with tooltip and automation name; a
  2 px line to the next step of the section) and a `DbxSurface` card (radius 10): faint number, title, `badge warn`
  "Writes" or `badge error` "Destructive", change mark, the small buttons (SQL, Open in script, enlarge, minimise) and
  **Run** (outlined, never accent: several per tab; the play icon is green, amber or red) / Stop; then the connection (only
  when the tab has several; else just the production badge or the lock), the description, the note as an info callout, the
  SQL well, and only once there is something: verdict, status, filters, errors and results (bounded height; a grid is as
  wide as its columns, with no filler). The small buttons have opacity 0 until the pointer or the focus is in the step (still
  tabbable); a toggled-on one stays visible. Never a "not run" text. Dragging the title row shows a 3 px accent insertion
  line and dims the step; the bottom edge of the card changes its height. A new icon goes in `ActionIcons` (Core),
  `ActionIconKeys` and `Icons.axaml`. Scenes: `action-tab`, `action-tab-narrow`, `action-tab-enlarged`,
  `action-tab-claude`, `action-tab-checks`, `action-tab-minimised`.
- **Claude panel** (`ClaudePanelView`, right of the editor and results: 400 px, resized with its splitter down to 300,
  the width saved with the window, double-click resets; 380 in the Upgrade dialog; only while the integration is on): chrome
  background with cards on content colour; a header with an accent-soft icon tile, title and access level, close; the request box (Generate), or what will be sent with its exact text
  (first question of a connection), then the proposed change (removed on error tint, added on success tint) above the answer, whose code blocks have a copy button and wrap.
  One primary button per step (Continue, Send to Claude, Apply). Scenes: `claude-preview`, `claude-diff`,
  `claude-generate`, `claude-plan`, `claude-upgrade`.
- **Group run panel** (below the editor, replaces the result tabs while a group run is shown): a header with a summary and a
  Close button; one clickable state chip per database (spinner while running, check, error, stop); info and warning banners
  split by severity; an "All rows | Differences" segmented control with a "N differ" / "Identical" chip, and one tab per database.
- **Database selector** (`GroupSwitcher`, in table and script tabs): group icon, a group picker (only when the connection is in
  several groups), previous / next chevrons and a combo of the group's databases. Shown only when the tab's connection is in a
  group with other members. Ctrl+Alt+PageDown / PageUp switch to the next / previous member.
- **Status bar**: severity icon + message (ellipsis; info and success fade after 8 s; warnings and errors stay with a dismiss
  button; click for the last 30 messages), busy spinner + Cancel only when the operation can be cancelled, the active connection
  with its state dot and a tooltip, a shortcuts button (`F1`, one list shared with the welcome page: `ShortcutCatalog`) and Settings.
- **ER diagram** (`DiagramView`): one-row toolbar (wraps in a narrow tab): zoom and Fit, the Columns segments, the schema
  filter flyout or the Depth stepper with "Show all"; on the right the table search with its "2 of 5" counter, Arrange,
  reload and "Export PNG…". The canvas is `FreeCanvas`, shared with the execution plan; `DiagramSurface` paints the cards
  (surface fill, header band, key icon, `FK` in link colour) from the theme tokens, accent for the selection and the hovered
  relations, the others dimmed. A footer counts tables and relations and says how to move and open them.
- **Quick open**: shadowed card, search box, table name (matched letters in bold) + schema, a connection badge ("connection /
  database" when they differ), an empty state, a result counter ("50 of 1,284"), keyboard-hint footer. Every typed word is
  marked on its own, in the name and in the context (`HighlightText`; the context chip marks only words it contains).
  `Ctrl+T` connects first when needed; when its search extends to the other connections, a `banner info` above the list says
  why and the rows of this connection get the badge too. Scenes: `quick-open`, `quick-open-extended`, `quick-open-words`.
- **Command palette** (`Ctrl+Shift+K`, `CommandPaletteOverlay`): a card like quick open (660 wide): search box (with the
  chosen command as a "back" chip on a second step), section captions (Recently used, Commands, Not available here), 34 px rows
  with icon, title (matched letters bold), a faint detail or the reason a command is greyed, category, key cap, chevron when a
  choice follows; keyboard-hint footer with a count. Commands live in `MainViewModel.Registry`
  (`MainViewModel.Commands.Catalog.cs`): a feature adds an `AppCommand` there or calls `Registry.Add`; providers read memory only.
  Scenes: `command-palette`, `command-palette-search`, `command-palette-matches`, `command-palette-choices`.
- **Search** (`Ctrl+Alt+F`, `SearchOverlay`): a card like quick open that stays up while a search runs: search box with the `Aa` /
  `ab` / `.*` toggles (scripts) or the match-mode combo (data), one accent Search button that becomes Stop while running, scope
  chips (Scripts | Data), the data filters (connection, schema, table name) and an info banner about long searches, a thin progress
  bar, results grouped under file / table headers (unsaved badge, match count), the hit in bold, a status line with spinner and key
  hints, a warn band when results are capped. Scenes: `search`, `search-data`.
- **Settings dialog** (`SettingsDialog`, Tools > Settings, `Ctrl+,`): a left list of category pages with a search box, the page on
  the right (title, subtitle, "Reset to defaults"), one "Close" button, no OK / Cancel (changes apply and save at once). A page is
  a `SettingsPageViewModel` listed in `SettingsPages.Create`; its rows are `SettingItemViewModel`s (toggle = check box, choice =
  segmented chips or a combo box, number = spin box that clamps) built with `Make.Toggle` / `Make.Choice` / `Make.Number`, which
  read and write through `SettingsService`. A generic page needs no XAML; a page with its own layout adds a `DataTemplate` before the
  generic one in `SettingsDialog.axaml`. The persisted values are sections of `AppSettings` (Core). Do not add an empty page.
  The Shortcuts page (`ShortcutsPageView`) has a filter box and "Copy as markdown" over one `Border.shortcutRow` per command:
  the action, its keys as `Border.kbd.chip` key caps (layout-aware text, a 16 px remove cross named "Remove Ctrl+T"), the
  `ShortcutCaptureBox` (a "+" key cap: click, `Enter` or `Space` records, "Press keys..." on `DbxAccentSoft` with an accent
  frame) and an undo button (disabled with "Already the default"); a refused key gets a `fielderror` line, a warning a
  `fieldwarn` line. Fixed rows are disabled (dimmed) with a tooltip and have no key box. While the box records, it handles every
  key and the dialog's own `Esc` / `Ctrl+F` stand aside. "Reset all" is the page's "Reset to defaults". A second line under the
  filter box has the "Preset" combo (Visual Studio, VS Code, Rider) and a secondary "Apply" button, disabled with a tooltip until a
  preset is picked; applying confirms first, replaces all custom shortcuts and clears the combo. Scenes:
  `settings-shortcuts`, `settings-shortcuts-capture`, `settings-shortcuts-presets`, `settings-shortcuts-125`.
- **What's new window** (`WhatsNewDialog`, opened through `IUpgradeDialogs.ShowWhatsNewAsync`, after an update and from Help > What's new): header band with the version, a scrollable list under the group titles New / Fixed / Faster (empty groups hidden), each entry a sentence with its scope as a muted `Border.badge` on the right, an "N older changes" ghost link line after 40 entries, one accent "Close" button (`Enter` / `Esc`, has the focus; arrows, `PageUp` / `PageDown`, `Home` / `End` scroll). Scenes: `whats-new`, `whats-new-cap`.
- **Dialogs**: shared `DialogHeader` / `DialogFooter` (`DialogParts.cs`): icon tile, title, subtitle; footer with verb buttons
  ("Add connection", "Create group", "Save"). Inline field errors (`TextBox.error` + `TextBlock.fielderror`). Destructive
  confirmations use `ConfirmRequest` with `DialogTone.Danger`: a red verb button, a red icon, Cancel is the default and focused.

## Screenshots

`tools/UiShots` is a dev tool outside the solution. It starts the real `App` on Avalonia's headless platform with Skia,
builds a synthetic data folder in the temp directory (two folders, seven connections, a SQLite file with a 500 row table and
foreign keys), renders each scene and writes a PNG. Nothing is sent to the desktop and no real config is read.

```powershell
dotnet run --project tools/UiShots -- <outDir> [scene,scene...|all] [light|dark]
dotnet run --project tools/UiShots -- --scroll 3        # scroll benchmark of a 200 x 20 grid, prints ms per frame
```

Scenes: `er-diagram`, `er-diagram-focus`, `er-diagram-hover`, `er-diagram-large`, `er-diagram-export`, `empty`, `main-table`, `table-edit`, `table-where`, `table-structure`, `table-structure-wide`, `table-structure-filter`, `table-structure-nomatch`, `script`, `script-error`, `script-empty`, `script-hover`, `script-write-check`, `action-tab`, `action-tab-narrow`, `action-tab-enlarged`, `action-tab-claude`, `action-tab-checks`, `action-tab-minimised`, `quick-open`, `quick-open-extended`, `quick-open-words`, `connection-dialog`, `connection-dialog-entra`, `connection-dialog-ssh`, `connection-dialog-tls`, `connection-dialog-dynamodb`, `connection-dialog-role`, `host-key-dialog`,
`sql-preview`, `virtual-key`, `history` (the Query history window), `search`, `search-data`, `format-sql`, `confirm-dialog`, `live-theme-switch` (flips the theme while the window shows),
`main-table-125` (1024x640 DIP, the 1280x800 window at 125 percent scaling), the Settings dialog (`settings-appearance`,
`settings-editor`, `settings-results`, `settings-history`, `settings-format`, `settings-shortcuts`, `settings-shortcuts-capture`, `settings-shortcuts-presets`, `settings-upgrade`, `settings-search`, `settings-appearance-125`, `settings-shortcuts-125`), `settings-claude`, `settings-claude-activity`, `script-claude`,
`claude-preview`, `claude-diff`, `claude-generate`, `claude-plan`, `claude-upgrade`,
`main-table-settings` and `script-settings` (UI scale 125 %, purple accent, Compact density), the script preview of the Upgrade
dialog (`upgrade-scripts`, `upgrade-scripts-filter`, `upgrade-scripts-nomatch`), and for linked groups `groups-tree` (the Groups
section of the navigator), `group-editor`, `group-editor-warning` (one member + a name clash: warning and error bands) and
`group-schema-diff` (schema-difference report with an unreachable member), `group-switch-table` and `group-switch-script`
(the database selector in a table and a script tab), `group-run` and `group-run-differences` (a read-only run of one statement on
three databases: status panel and All / Differences), `navigator-dynamodb` (a DynamoDB connection's tables, its menu with the
dimmed relational items and one reason tooltip) and `navigator-dynamodb-tooltip` (its row tooltip) and `navigator-dynamodb-keys` (a table open on its keys and indexes), `document-tab` (a DynamoDB table queried by
key with a filter: map, list, binary and NULL cells, a short page) and `document-scan-confirm` (the confirmation before a
full Scan of a big table, Cancel focused), `document-structure` (its Structure sub-tab), `document-structure-ttl`, `document-structure-ttl-unknown`, `document-sample` (the attribute sample, scrolled to its end), `document-export` (the export dialog on three selected items, JSON) and `document-item` (the item viewer on
the first row: an empty string and an empty set reading "empty", its address and geo maps open, "Copy as JSON" with the keyboard focus ring). The `group-*` scenes use a demo config with three
groups; the Group icon is `IconGroup` / `IconGroupAdd` in `Icons.axaml`. The navigator is 304 px wide by default.
The "before" images were made from the same tool at the original UI (commit `024c5ff`, with the one grid fix of commit `a5d3399`,
without which a second table tab showed no grid). If writing a PNG straight into the repository folder fails on your machine,
render into another folder and copy.
