namespace DbExplorer.Core.Shortcuts;

public enum KeyKind
{
    Modifier,
    Function,
    /// <summary>Types something: letters, digits, numpad digits and operators, Space, Oem symbols.</summary>
    Character,
    Named,
}

public enum GestureProblem
{
    None,
    NoKey,
    NeedsCtrlOrAlt,
    AltNumpadDigit,
}

public sealed record GestureCheck(GestureProblem Problem, bool AltGrWarning)
{
    public bool IsAllowed => Problem == GestureProblem.None;

    /// <summary>Why the gesture is refused, or the AltGr warning when it is allowed but risky; null when all is fine.</summary>
    public string? Message => Problem switch
    {
        GestureProblem.NoKey => "Press a key together with Ctrl or Alt.",
        GestureProblem.NeedsCtrlOrAlt => "Use Ctrl or Alt with this key, or an F key.",
        GestureProblem.AltNumpadDigit => "Alt with a numpad digit types a character code.",
        _ => AltGrWarning ? "On some keyboards (AZERTY for one) this combination types a character." : null,
    };
}

public static class GestureRules
{
    private static readonly HashSet<string> ModifierKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "LeftCtrl", "RightCtrl", "LeftShift", "RightShift", "LeftAlt", "RightAlt", "LWin", "RWin",
        // Names a typed shortcut can end on ("Ctrl" alone): still no key.
        "Ctrl", "Control", "Shift", "Alt", "Win", "Meta",
    };

    private static readonly HashSet<string> OperatorKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Add", "Subtract", "Multiply", "Divide", "Decimal", "Space",
    };

    public static KeyKind KindOf(string key)
    {
        if (string.IsNullOrEmpty(key)) return KeyKind.Named;
        if (ModifierKeys.Contains(key)) return KeyKind.Modifier;
        if (IsFunction(key)) return KeyKind.Function;
        if (key.Length == 1 && char.IsAsciiLetter(key[0])) return KeyKind.Character;
        if (IsDigitKey(key, "D") || IsNumPadDigit(key)) return KeyKind.Character;
        if (OperatorKeys.Contains(key) || key.StartsWith("Oem", StringComparison.OrdinalIgnoreCase)) return KeyKind.Character;
        return KeyKind.Named;
    }

    /// <summary>Checks a gesture can be bound: it must not steal typing, and warns where AltGr makes Ctrl+Alt type.</summary>
    public static GestureCheck Validate(Gesture g)
    {
        var kind = KindOf(g.Key);
        if (kind == KeyKind.Modifier || string.IsNullOrEmpty(g.Key)) return new(GestureProblem.NoKey, false);

        var ctrl = g.Modifiers.HasFlag(GestureModifiers.Ctrl);
        var alt = g.Modifiers.HasFlag(GestureModifiers.Alt);
        if (alt && !ctrl && IsNumPadDigit(g.Key)) return new(GestureProblem.AltNumpadDigit, false);
        if (kind == KeyKind.Function) return new(GestureProblem.None, false);
        if (!ctrl && !alt) return new(GestureProblem.NeedsCtrlOrAlt, false);
        // AltGr is reported as Ctrl+Alt: on those layouts such a gesture also types the AltGr character.
        return new(GestureProblem.None, ctrl && alt && kind == KeyKind.Character);
    }

    private static bool IsFunction(string key) =>
        key.Length is 2 or 3 && (key[0] is 'F' or 'f') && key.Skip(1).All(char.IsAsciiDigit)
        && int.Parse(key.AsSpan(1)) is >= 1 and <= 24;

    private static bool IsNumPadDigit(string key) => IsDigitKey(key, "NumPad");

    private static bool IsDigitKey(string key, string prefix) =>
        key.Length == prefix.Length + 1 && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(key[^1]);
}
