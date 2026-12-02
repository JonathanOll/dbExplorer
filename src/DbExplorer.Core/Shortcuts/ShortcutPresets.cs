namespace DbExplorer.Core.Shortcuts;

/// <summary>
/// Ready-made bindings that mimic other editors. An entry gives a command its complete gesture list ([] = unassigned); a command
/// without an entry keeps its default, unless an entry takes its gesture (<see cref="KeyBindingMap.ApplyPreset"/> applies the
/// entries in order, with the take-over rule). So a gesture must never be listed for two commands of overlapping scopes, nor be
/// reserved by a fixed command, nor name an unknown id: ShortcutPresetTests checks all of it.
/// </summary>
public static class ShortcutPresets
{
    public static IReadOnlyList<ShortcutPreset> All { get; } = [VisualStudio(), VSCode(), Rider()];

    private static ShortcutPreset Preset(string name, params (string Id, string[] Gestures)[] entries) =>
        new(name, entries.ToDictionary(e => e.Id, e => e.Gestures, StringComparer.Ordinal));

    private static ShortcutPreset VisualStudio() => Preset("Visual Studio",
        ("app.command-palette", ["Ctrl+Q"]),
        // Ctrl+Comma is Visual Studio's "Go To All": the settings lose it.
        ("go.table", ["Ctrl+T", "Ctrl+OemComma"]),
        ("app.settings", []),
        ("tab.close", ["Ctrl+F4"]),
        ("tab.next", ["Ctrl+Tab", "Ctrl+F6"]),
        ("tab.previous", ["Ctrl+Shift+Tab", "Ctrl+Shift+F6"]),
        ("script.duplicate-down", ["Ctrl+D", "Shift+Alt+Down"]),
        ("script.delete-lines", ["Ctrl+Shift+L"]),
        ("script.next-occurrence", ["Shift+Alt+OemPeriod", "Ctrl+F3"]),
        ("script.previous-occurrence", ["Shift+Alt+OemComma", "Ctrl+Shift+F3"]),
        ("script.all-occurrences", ["Shift+Alt+OemSemicolon"]));

    private static ShortcutPreset VSCode() => Preset("VS Code",
        // F1 goes to the palette, as in VS Code: the shortcuts list has no key here.
        ("app.command-palette", ["Ctrl+Shift+P", "F1"]),
        ("app.shortcuts", []),
        ("go.table", ["Ctrl+P"]),
        ("go.table-anywhere", ["Ctrl+T"]),
        ("tab.next", ["Ctrl+Tab", "Ctrl+F6"]),
        ("tab.previous", ["Ctrl+Shift+Tab", "Ctrl+Shift+F6"]),
        ("script.format", ["Shift+Alt+F"]),
        ("script.delete-lines", ["Ctrl+Shift+K"]),
        ("script.next-occurrence", ["Ctrl+D"]));

    // The IntelliJ keymap, not the Visual Studio-compatible one.
    private static ShortcutPreset Rider() => Preset("Rider",
        ("app.command-palette", ["Ctrl+Shift+A"]),
        ("go.table", ["Ctrl+N"]),
        ("go.table-anywhere", ["Ctrl+Shift+N"]),
        ("file.new-script", ["Alt+Insert"]),
        ("tab.close", ["Ctrl+F4"]),
        ("tab.next", ["Ctrl+Tab", "Ctrl+F6"]),
        ("tab.previous", ["Ctrl+Shift+Tab", "Ctrl+Shift+F6"]),
        ("script.format", ["Ctrl+Alt+L"]),
        ("script.duplicate-down", ["Ctrl+D"]),
        ("script.duplicate-up", []),
        ("script.move-up", ["Shift+Alt+Up"]),
        ("script.move-down", ["Shift+Alt+Down"]),
        // Ctrl+Y is the redo key of the editor: no safe key for deleting lines.
        ("script.delete-lines", []),
        ("script.next-occurrence", ["Alt+J"]),
        ("script.previous-occurrence", ["Shift+Alt+J"]),
        ("script.block-comment", ["Ctrl+Shift+OemQuestion"]));
}
