using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

public enum ZoomKey
{
    None,
    In,
    Out,
    Reset,
}

/// <summary>
/// Ctrl+= / Ctrl++ / Ctrl+- / Ctrl+0 of the editor, the plans and the ER diagram. The numpad keys count too: French AZERTY has
/// no "-" key of its own (it is on the 6 key), and its "0" is the unshifted "à" key, so Ctrl+Shift+0 is accepted as well. The
/// plans and the diagram keep these keys fixed; the editor's zoom follows the key bindings (<c>script.zoom-*</c>).
/// </summary>
public static class ZoomKeys
{
    /// <summary>The fixed zoom keys of the plans and the ER diagram (<c>plan.zoom-*</c>, <c>diagram.zoom-*</c>).</summary>
    public static ZoomKey Resolve(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.OemPlus or Key.Add, KeyModifiers.Control) or (Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift) => ZoomKey.In,
        (Key.OemMinus or Key.Subtract, KeyModifiers.Control) => ZoomKey.Out,
        (Key.D0 or Key.NumPad0, KeyModifiers.Control) or (Key.D0, KeyModifiers.Control | KeyModifiers.Shift) => ZoomKey.Reset,
        _ => ZoomKey.None,
    };

    /// <summary>The editor's zoom keys, as the bindings have them.</summary>
    public static ZoomKey Resolve(KeyBindingService bindings, Key key, KeyModifiers modifiers) =>
        OfCommand(bindings.Resolve(ShortcutScope.ScriptEditor, key, modifiers));

    /// <summary>The zoom step of an editor command id, or None for any other command.</summary>
    internal static ZoomKey OfCommand(string? id) => id switch
    {
        "script.zoom-in" => ZoomKey.In,
        "script.zoom-out" => ZoomKey.Out,
        "script.zoom-reset" => ZoomKey.Reset,
        _ => ZoomKey.None,
    };
}
