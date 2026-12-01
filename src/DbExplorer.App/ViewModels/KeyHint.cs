using DbExplorer.App.Settings;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The key of a command inside a message or a tooltip, written from the live key bindings. A command the user unbound adds
/// nothing, so no message ends in "()" or tells to press a key that does nothing.
/// </summary>
public static class KeyHint
{
    /// <summary>" (Ctrl+L)", or an empty text when the command has no key.</summary>
    public static string Suffix(string id) => Suffix(KeyBindingService.Current, id);

    internal static string Suffix(KeyBindingService bindings, string id) => bindings.Label(id) is { } key ? $" ({key})" : "";

    /// <summary>", then press Ctrl+L to jump." with the key, a plain "." without; <paramref name="to"/> is what the key does.</summary>
    public static string ThenPress(string id, string to = "") => ThenPress(KeyBindingService.Current, id, to);

    internal static string ThenPress(KeyBindingService bindings, string id, string to = "") =>
        bindings.Label(id) is { } key ? $", then press {key}{to}." : ".";
}
