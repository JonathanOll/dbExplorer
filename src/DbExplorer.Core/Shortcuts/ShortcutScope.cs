namespace DbExplorer.Core.Shortcuts;

/// <summary>Where a shortcut is live. Two commands can only clash when their scopes overlap (see <see cref="ShortcutScopes.Overlaps"/>).</summary>
public enum ShortcutScope
{
    Global,
    ScriptEditor,
    TableTab,
    Grid,
    Navigator,
    Diagram,
    Plan,
    Compare,
    ClaudePanel,
    Popup,
    ActionTab,
}

public static class ShortcutScopes
{
    /// <summary>
    /// True when a key pressed in one scope can also reach a command of the other. Global and Popup (the overlays) see every
    /// key; the results grid, a plan tab and the Claude panel sit inside the script tab, whose tunnelling key handler sees
    /// their keys first; a table tab holds a grid too. Any other two scopes are separate screens.
    /// </summary>
    public static bool Overlaps(ShortcutScope a, ShortcutScope b)
    {
        if (a == b || a is ShortcutScope.Global or ShortcutScope.Popup || b is ShortcutScope.Global or ShortcutScope.Popup) return true;
        return Contains(a, b) || Contains(b, a);
    }

    // `outer` holds `inner` on screen.
    private static bool Contains(ShortcutScope outer, ShortcutScope inner) => outer switch
    {
        ShortcutScope.ScriptEditor => inner is ShortcutScope.Grid or ShortcutScope.Plan or ShortcutScope.ClaudePanel,
        ShortcutScope.TableTab => inner is ShortcutScope.Grid,
        _ => false,
    };
}
