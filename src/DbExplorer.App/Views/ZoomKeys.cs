using Avalonia.Input;

namespace DbExplorer.App.Views;

public enum ZoomKey
{
    None,
    In,
    Out,
    Reset,
}

/// <summary>
/// Ctrl+= / Ctrl++ / Ctrl+- / Ctrl+0 of the editor, the plans and the ER diagram, in one place. The numpad keys count too:
/// French AZERTY has no "-" key of its own (it is on the 6 key), and its "0" is the unshifted "à" key, so Ctrl+Shift+0 is
/// accepted as well.
/// </summary>
public static class ZoomKeys
{
    public static ZoomKey Resolve(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.OemPlus or Key.Add, KeyModifiers.Control) or (Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift) => ZoomKey.In,
        (Key.OemMinus or Key.Subtract, KeyModifiers.Control) => ZoomKey.Out,
        (Key.D0 or Key.NumPad0, KeyModifiers.Control) or (Key.D0, KeyModifiers.Control | KeyModifiers.Shift) => ZoomKey.Reset,
        _ => ZoomKey.None,
    };
}
