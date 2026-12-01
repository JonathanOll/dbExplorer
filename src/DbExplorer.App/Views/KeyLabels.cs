using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;

namespace DbExplorer.App.Views;

/// <summary>
/// Turns a shortcut written for the US layout ("Ctrl+/", "Ctrl+Shift+[ / ]") into what the user presses on the active
/// keyboard layout ("Ctrl+:" on French AZERTY). The key handling is by virtual key (Avalonia's <see cref="Key"/>), the
/// same key whatever the layout prints on it: only the punctuation keys change their label. Letters, digits and named
/// keys are left as they are (the top-row digit keys of AZERTY carry their digit too).
/// </summary>
public sealed class KeyLabels
{
    // The US character of each punctuation key, and its Windows virtual key code.
    private static readonly Dictionary<char, int> UsKeys = new()
    {
        ['/'] = 0xBF, ['['] = 0xDB, [']'] = 0xDD, ['='] = 0xBB, ['-'] = 0xBD, [','] = 0xBC, ['.'] = 0xBE,
        [';'] = 0xBA, ['\''] = 0xDE, ['`'] = 0xC0, ['\\'] = 0xDC,
    };

    // A key the layout does not have: the numpad key that does the same job, when there is one.
    private static readonly Dictionary<char, string> NumpadStandIns = new() { ['-'] = "Num -", ['/'] = "Num /" };

    private readonly Func<int, char> _charOf;

    /// <param name="charOf">The unshifted character the active layout gives a virtual key, or '\0' when no key of the
    /// layout has that virtual key.</param>
    public KeyLabels(Func<int, char> charOf) => _charOf = charOf;

    /// <summary>The labels of the keyboard layout of the calling thread (the US labels off Windows or when it cannot be read).</summary>
    public static KeyLabels Current { get; } = new(Win32Layout.CharOf);

    /// <summary><see cref="Localize(string)"/> with the active layout.</summary>
    public static string Show(string usGesture) => Current.Localize(usGesture);

    /// <summary>The label of a key gesture (a menu's InputGesture) as the user's keyboard prints it.</summary>
    public static string Show(KeyGesture gesture) => Current.Localize(UsText(gesture));

    /// <summary>
    /// Replaces each punctuation key of a US shortcut text by the character of the same key on this layout. A character is
    /// a key when it follows a '+' ("Ctrl+/") or a " / " ("[ / ]"), and ends the text or comes before a space, ')' or ','.
    /// </summary>
    public string Localize(string usGesture)
    {
        if (string.IsNullOrEmpty(usGesture)) return usGesture;
        var sb = new StringBuilder(usGesture.Length);
        for (var i = 0; i < usGesture.Length; i++)
        {
            var c = usGesture[i];
            if (UsKeys.TryGetValue(c, out var vk) && IsKeyPosition(usGesture, i)) sb.Append(LabelOf(c, vk));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private string LabelOf(char us, int vk)
    {
        var ch = _charOf(vk);
        if (ch == '\0') return NumpadStandIns.TryGetValue(us, out var numpad) ? numpad : us.ToString();
        return ch.ToString();
    }

    private static bool IsKeyPosition(string text, int i)
    {
        var after = i + 1 == text.Length || text[i + 1] is ' ' or ')' or ',';
        if (!after) return false;
        if (i >= 1 && text[i - 1] == '+') return true;
        return i >= 3 && text[i - 1] == ' ' && text[i - 2] == '/' && text[i - 3] == ' ';
    }

    /// <summary>The US text of a gesture, with the names the key caps use ("Enter", "Esc", "0", "Num +").</summary>
    public static string UsText(KeyGesture gesture)
    {
        var sb = new StringBuilder();
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Control)) sb.Append("Ctrl+");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Shift)) sb.Append("Shift+");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Alt)) sb.Append("Alt+");
        if (gesture.KeyModifiers.HasFlag(KeyModifiers.Meta)) sb.Append("Win+");
        return sb.Append(UsName(gesture.Key)).ToString();
    }

    private static string UsName(Key key) => key switch
    {
        Key.Enter => "Enter",
        Key.Escape => "Esc",
        Key.Back => "Backspace",
        Key.Delete => "Delete",
        Key.Insert => "Insert",
        Key.Pause or Key.Cancel => "Break",
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.Add => "Num +",
        Key.Subtract => "Num -",
        Key.Multiply => "Num *",
        Key.Divide => "Num /",
        Key.OemQuestion => "/",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemTilde => "`",
        Key.OemPipe => "\\",
        _ => key.ToString(),
    };

    /// <summary>Reads the active layout through user32; one lookup per layout and key, then cached.</summary>
    private static class Win32Layout
    {
        private const uint MapVkToChar = 2;
        private static readonly Dictionary<(nint Layout, int Vk), char> Cache = new();

        public static char CharOf(int vk)
        {
            if (!OperatingSystem.IsWindows()) return UsChar(vk);
            try
            {
                // The layout of the calling thread: it changes when the user switches the input language.
                var layout = GetKeyboardLayout(0);
                lock (Cache)
                {
                    if (Cache.TryGetValue((layout, vk), out var cached)) return cached;
                    // The high bit marks a dead key (the '^' of AZERTY): its character is in the low word.
                    var ch = (char)(MapVirtualKeyEx((uint)vk, MapVkToChar, layout) & 0xFFFF);
                    Cache[(layout, vk)] = ch;
                    return ch;
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return UsChar(vk);
            }
        }

        private static char UsChar(int vk) => UsKeys.FirstOrDefault(p => p.Value == vk).Key;

        [DllImport("user32.dll")]
        private static extern nint GetKeyboardLayout(uint threadId);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint code, uint mapType, nint layout);
    }
}
