namespace DbExplorer.Core.Shortcuts;

/// <summary>
/// One command that has a keyboard shortcut. <see cref="Section"/> is the title of its F1 card section and
/// <see cref="Description"/> its F1 text. <see cref="Display"/> is the text of a fixed entry that is not a single gesture
/// (a chord, a mouse gesture): such an entry has no <see cref="Defaults"/> to bind or to clash with. <see cref="InCard"/> is
/// false for a fixed entry that only reserves a key (the editor clipboard keys, the menu mnemonics): the F1 card and the
/// script flyout leave it out.
/// </summary>
public sealed record ShortcutCommand(
    string Id,
    string Title,
    ShortcutScope Scope,
    string Section,
    IReadOnlyList<Gesture> Defaults,
    bool Rebindable = true,
    string? Display = null,
    string? Description = null,
    bool InCard = true);
