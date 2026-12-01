using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DbExplorer.Core.Shortcuts;

[Flags]
public enum GestureModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    Meta = 8,
}

/// <summary>
/// A key combination. <see cref="Key"/> is the name of an Avalonia <c>Key</c> value: Core stays free of Avalonia, the App
/// layer maps the name to the enum.
/// </summary>
public readonly record struct Gesture(string Key, GestureModifiers Modifiers)
{
    /// <summary>Parses <c>Ctrl+Shift+Alt+Win+Key</c> in any modifier order and case; the key is the last segment.</summary>
    public static bool TryParse(string? text, out Gesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = GestureModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (!TryModifier(parts[i], out var modifier) || modifiers.HasFlag(modifier)) return false;
            modifiers |= modifier;
        }

        var key = parts[^1];
        if (key.Length == 0 || !key.All(char.IsAsciiLetterOrDigit)) return false;
        // Key names start upper-case ("a" -> "A", "f5" -> "F5"); the rest keeps what was typed and is compared ignoring case.
        gesture = new Gesture(char.ToUpperInvariant(key[0]) + key[1..], modifiers);
        return true;
    }

    public static Gesture Parse(string text) =>
        TryParse(text, out var gesture) ? gesture : throw new FormatException($"Not a valid shortcut: '{text}'.");

    public bool Equals(Gesture other) =>
        Modifiers == other.Modifiers && string.Equals(Key, other.Key, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() =>
        HashCode.Combine(Key is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Key), Modifiers);

    /// <summary>Canonical text: Ctrl, Shift, Alt, Win, then the key.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        if (Modifiers.HasFlag(GestureModifiers.Ctrl)) text.Append("Ctrl+");
        if (Modifiers.HasFlag(GestureModifiers.Shift)) text.Append("Shift+");
        if (Modifiers.HasFlag(GestureModifiers.Alt)) text.Append("Alt+");
        if (Modifiers.HasFlag(GestureModifiers.Meta)) text.Append("Win+");
        return text.Append(Key).ToString();
    }

    private static bool TryModifier(string name, [NotNullWhen(true)] out GestureModifiers modifier)
    {
        modifier = name.ToLowerInvariant() switch
        {
            "ctrl" or "control" => GestureModifiers.Ctrl,
            "shift" => GestureModifiers.Shift,
            "alt" => GestureModifiers.Alt,
            "win" or "meta" => GestureModifiers.Meta,
            _ => GestureModifiers.None,
        };
        return modifier != GestureModifiers.None;
    }
}
