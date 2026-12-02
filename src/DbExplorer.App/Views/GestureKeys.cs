using Avalonia.Input;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

/// <summary>
/// The bridge between Core's <see cref="Gesture"/> (a key <i>name</i>, Core has no Avalonia) and Avalonia's <see cref="Key"/>.
/// Core cannot know the real key names, so every gesture read from a settings file is checked here before it is used.
/// </summary>
public static class GestureKeys
{
    // Avalonia's Key has several names for one value, and Enum.ToString picks one of them: Key.Enter prints "Return",
    // Key.OemOpenBrackets "Oem4", Key.OemTilde "Oem3". The catalogue spells Enter, OemOpenBrackets and OemTilde, and Gesture
    // equality compares the name, so a captured key must be written the catalogue's way or it would never meet the gesture it
    // stands for (no conflict found, a removed default re-added as a phantom override). The others are pinned so a change of
    // Avalonia's name order cannot move them.
    private static readonly Dictionary<Key, string> PreferredNames = new()
    {
        [Key.Enter] = "Enter",
        [Key.OemOpenBrackets] = "OemOpenBrackets",
        [Key.OemTilde] = "OemTilde",
        [Key.CapsLock] = "CapsLock",
        [Key.PrintScreen] = "PrintScreen",
    };

    /// <summary>The name a key is written with in a <see cref="Gesture"/>: the catalogue's spelling when the key has aliases.</summary>
    public static string NameOf(Key key) => PreferredNames.TryGetValue(key, out var name) ? name : key.ToString();

    /// <summary>The gesture for a key press, with the canonical key name (<see cref="NameOf"/>).</summary>
    public static Gesture From(Key key, KeyModifiers mods)
    {
        var modifiers = GestureModifiers.None;
        if (mods.HasFlag(KeyModifiers.Control)) modifiers |= GestureModifiers.Ctrl;
        if (mods.HasFlag(KeyModifiers.Shift)) modifiers |= GestureModifiers.Shift;
        if (mods.HasFlag(KeyModifiers.Alt)) modifiers |= GestureModifiers.Alt;
        if (mods.HasFlag(KeyModifiers.Meta)) modifiers |= GestureModifiers.Meta;
        return new Gesture(NameOf(key), modifiers);
    }

    /// <summary>
    /// False when the key name is not a member of <see cref="Key"/>. Digits-only names are refused on purpose: the enum parser
    /// would turn "5" into whichever key has that number.
    /// </summary>
    public static bool TryToAvalonia(Gesture gesture, out Key key, out KeyModifiers mods)
    {
        mods = KeyModifiers.None;
        key = Key.None;
        var name = gesture.Key;
        if (string.IsNullOrEmpty(name) || char.IsAsciiDigit(name[0])) return false;
        if (!Enum.TryParse<Key>(name, ignoreCase: true, out var parsed) || parsed == Key.None || !Enum.IsDefined(parsed)) return false;

        key = parsed;
        if (gesture.Modifiers.HasFlag(GestureModifiers.Ctrl)) mods |= KeyModifiers.Control;
        if (gesture.Modifiers.HasFlag(GestureModifiers.Shift)) mods |= KeyModifiers.Shift;
        if (gesture.Modifiers.HasFlag(GestureModifiers.Alt)) mods |= KeyModifiers.Alt;
        if (gesture.Modifiers.HasFlag(GestureModifiers.Meta)) mods |= KeyModifiers.Meta;
        return true;
    }

    public static KeyGesture? ToKeyGesture(Gesture gesture) =>
        TryToAvalonia(gesture, out var key, out var mods) ? new KeyGesture(key, mods) : null;

    /// <summary>The same gesture written with the canonical key name ("oemquestion" becomes "OemQuestion"); unchanged when the key is unknown.</summary>
    public static Gesture Canonical(Gesture gesture) =>
        TryToAvalonia(gesture, out var key, out _) ? gesture with { Key = NameOf(key) } : gesture;

    /// <summary>The gesture as a US key cap text ("Ctrl+Break", "Ctrl+0"), see <see cref="KeyLabels.UsText(KeyGesture)"/>; the plain text when the key is unknown.</summary>
    public static string UsText(Gesture gesture) =>
        ToKeyGesture(gesture) is { } keyGesture ? KeyLabels.UsText(keyGesture) : gesture.ToString();
}
