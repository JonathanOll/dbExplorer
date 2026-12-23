using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

/// <summary>
/// The window-level keyboard shortcuts, as a pure key-to-command mapping so it can be tested without a window. A key press is
/// resolved to a command id by the <see cref="KeyBindingService"/> (the defaults with the user's overrides), then run by the
/// switch below, which keeps the guard of each command. Modifiers are compared for equality, so Ctrl+Shift+T does not also fire
/// Ctrl+T. The gestures a user may bind are checked when they are assigned (the validator), not here: whatever resolves runs.
/// </summary>
public static class MainShortcuts
{
    /// <summary>
    /// Runs the command bound to the key and returns true (the key is then handled), or returns false when the key has no
    /// meaning here, or the command's guard says no (the key then reaches the focused control). Table-tab commands belong to
    /// the window only outside a script tab: there the key is the editor's (F5 is "run script", Ctrl+L "estimated plan"). The
    /// commands that leave or close the tab do nothing while the quick-open overlay is showing.
    /// </summary>
    /// <param name="commitOpenEdit">Ends a cell edit in progress (so its text is staged, and prompted about, before the
    /// command leaves the tab); false when the text was refused. Called only for the commands that leave the tab or reload it
    /// (close, next / previous tab or database, reload) and the command palette; a refused commit swallows the key and does nothing.</param>
    public static bool Handle(MainViewModel main, Key key, KeyModifiers modifiers, Func<bool>? commitOpenEdit = null) =>
        Handle(KeyBindingService.Current, main, key, modifiers, commitOpenEdit);

    /// <summary>
    /// True when releasing <paramref name="key"/> ends a Ctrl+Tab walk: no Ctrl / Alt / Meta is held any more (Shift does not
    /// count, so Ctrl held with Shift pressed and released goes on). The released key's own flag is ignored, as some
    /// platforms still report it on the key-up.
    /// </summary>
    public static bool EndsTabCycle(Key key, KeyModifiers modifiers)
    {
        var held = modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta);
        if (key is Key.LeftCtrl or Key.RightCtrl) held &= ~KeyModifiers.Control;
        if (key is Key.LeftAlt or Key.RightAlt) held &= ~KeyModifiers.Alt;
        if (key is Key.LWin or Key.RWin) held &= ~KeyModifiers.Meta;
        return held == KeyModifiers.None;
    }

    /// <summary>The same over the given bindings (tests pass their own, so they need no global settings).</summary>
    public static bool Handle(KeyBindingService bindings, MainViewModel main, Key key, KeyModifiers modifiers, Func<bool>? commitOpenEdit = null)
    {
        // Fixed, never rebound: Escape closes the shortcuts card while it is shown.
        if (key == Key.Escape && modifiers == KeyModifiers.None && main.IsShortcutsVisible)
        {
            main.HideShortcutsCommand.Execute(null);
            return true;
        }

        var id = bindings.Resolve(ShortcutScope.Global, key, modifiers);
        // An action tab has no editor to see Ctrl+S first.
        if (id is null && main.ActiveTab is ActionTabViewModel actions && bindings.Resolve(ShortcutScope.ScriptEditor, key, modifiers) == "file.save-script")
        {
            actions.SaveCommand.Execute(null);
            return true;
        }
        if (id is null && main.ActiveTab is not (ScriptTabViewModel or PartiQlTabViewModel)) id = bindings.Resolve(ShortcutScope.TableTab, key, modifiers);
        if (id is null) return false;

        var overlay = main.QuickOpen is not null || main.SearchOverlay is not null || main.CommandPalette is not null;
        bool Ready() => commitOpenEdit?.Invoke() ?? true;
        switch (id)
        {
            // The command palette (also closes it). A cell edit is staged first: the command may leave or reload the tab.
            case "app.command-palette":
                if (main.CommandPalette is not null || Ready()) main.ToggleCommandPaletteCommand.Execute(null);
                return true;
            case "view.navigator":
                main.ToggleNavigatorCommand.Execute(null);
                return true;
            case "app.shortcuts":
                main.ShowShortcutsCommand.Execute(null);
                return true;
            case "app.settings":
                main.OpenOptionsCommand.Execute(null);
                return true;
            case "go.table":
                main.ShowTablePickerCommand.Execute(null);
                return true;
            case "tab.reopen":
                main.ReopenClosedTabCommand.Execute(null);
                return true;
            case "go.table-anywhere":
                main.ShowAllTablesPickerCommand.Execute(null);
                return true;
            case "go.history":
                main.OpenHistoryCommand.Execute(null);
                return true;
            // Also while the overlay is open: it refocuses.
            case "go.search":
                main.ShowSearchCommand.Execute(null);
                return true;
            case "file.new-script":
                main.NewScriptTabCommand.Execute(null);
                return true;
            case "file.open-script":
                main.OpenScriptFileCommand.Execute(null);
                return true;
            // In a script tab the jump key belongs to the editor (Ctrl+L is "estimated plan"), which sees the key first.
            case "table.jump-column" when main.ActiveTab is not ScriptTabViewModel:
                main.JumpToColumnCommand.Execute(null);
                return true;
            case "tab.close" when !overlay && main.ActiveTab is not null:
                if (Ready()) main.CloseActiveTabCommand.Execute(null);
                return true;
            case "tab.next" when !overlay && main.Tabs.Count > 0:
                if (Ready()) main.WalkTab(+1);
                return true;
            case "tab.previous" when !overlay && main.Tabs.Count > 0:
                if (Ready()) main.WalkTab(-1);
                return true;
            // Next / previous database of the tab's group.
            case "tab.next-database" when !overlay && main.ActiveTab is not null:
                if (Ready()) main.NextGroupMemberCommand.Execute(null);
                return true;
            case "tab.previous-database" when !overlay && main.ActiveTab is not null:
                if (Ready()) main.PreviousGroupMemberCommand.Execute(null);
                return true;
            case "table.reload" when !overlay && main.CanReloadActiveTab:
                if (Ready()) main.RefreshActiveTableCommand.Execute(null);
                return true;
            // Everything else that resolves is a fixed key handled elsewhere (menus, the editor, a control).
            default:
                return false;
        }
    }
}
