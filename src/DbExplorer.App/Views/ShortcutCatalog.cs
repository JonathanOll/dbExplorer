using DbExplorer.App.Settings;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

public sealed record ShortcutItem(string Keys, string Text);

public sealed record ShortcutSection(string Title, IReadOnlyList<ShortcutItem> Items);

/// <summary>
/// The keyboard shortcuts as shown to the user, generated from <see cref="ShortcutCatalogue"/> and the live key bindings: the
/// welcome page lists <see cref="Highlights"/>, the F1 card lists <see cref="Sections"/>, and the script shortcuts flyout lists
/// <see cref="ScriptTabKeys.Shortcuts"/>. One source, so a list can never show a key the command does not have. The key handling
/// itself is in MainShortcuts and ScriptTabKeys, which read the same bindings.
/// </summary>
public static class ShortcutCatalog
{
    // The card's sections in the order the user knows; a section only exists while one of its commands has a key.
    internal static readonly string[] SectionOrder =
    [
        "Navigate", "Tabs", "Table", "Script", "Action tab", "Claude panel", "Execution plan", "ER diagram", "Result and data grids",
        "Result comparison", "Linked databases", "Search box", "Command palette", "Help",
    ];

    private static readonly string[] HighlightIds =
        ["app.command-palette", "go.table", "go.table-anywhere", "file.new-script", "file.open-script", "tab.reopen"];

    // What the script flyout lists besides the keys of the editor itself: the shortcuts a script user reaches for from the
    // results and the plan.
    private static readonly string[] FlyoutExtraIds =
    [
        "file.open-script", "app.command-palette", "tab.next-database", "tab.previous-database",
        "grid.copy", "grid.copy-headers", "grid.advanced-copy", "grid.export", "plan.wheel-zoom", "plan.drag",
    ];

    // One list per service, rebuilt when its bindings change (a new map instance): the previous list is dropped with it, so a
    // settings swap (tests) never reads a stale card. Immutable snapshots: a race only builds the same list twice.
    private sealed record Snapshot<T>(KeyBindingService Service, KeyBindingMap Map, T Value);

    private static Snapshot<IReadOnlyList<ShortcutItem>>? _highlights;
    private static Snapshot<IReadOnlyList<ShortcutSection>>? _sections;
    private static Snapshot<IReadOnlyList<ScriptShortcut>>? _flyout;

    /// <summary>The shortcuts of the welcome page, with the keys in force. Computed for the six commands only.</summary>
    public static IReadOnlyList<ShortcutItem> Highlights => HighlightsFor(KeyBindingService.Current);

    /// <summary>Every shortcut of the F1 card, by section.</summary>
    public static IReadOnlyList<ShortcutSection> Sections => SectionsFor(KeyBindingService.Current);

    internal static IReadOnlyList<ShortcutItem> HighlightsFor(KeyBindingService bindings) =>
        Cached(ref _highlights, bindings, map =>
            [.. HighlightIds.Select(id => ItemOf(map, ShortcutCatalogue.Find(id)!)).OfType<ShortcutItem>()]);

    internal static IReadOnlyList<ShortcutSection> SectionsFor(KeyBindingService bindings) =>
        Cached(ref _sections, bindings, map =>
        {
            var bySection = new Dictionary<string, List<ShortcutItem>>(StringComparer.Ordinal);
            foreach (var (command, item) in Rows(map, ShortcutCatalogue.All.Where(c => c.InCard)))
            {
                if (!bySection.TryGetValue(command.Section, out var items)) bySection[command.Section] = items = [];
                items.Add(item);
            }

            var known = SectionOrder.Where(bySection.ContainsKey);
            var others = bySection.Keys.Except(SectionOrder, StringComparer.Ordinal);
            return [.. known.Concat(others).Select(title => new ShortcutSection(title, bySection[title]))];
        });

    /// <summary>The rows of the script shortcuts flyout: every script editor command, then <see cref="FlyoutExtraIds"/>.</summary>
    internal static IReadOnlyList<ScriptShortcut> FlyoutFor(KeyBindingService bindings) =>
        Cached(ref _flyout, bindings, map =>
        {
            var commands = ShortcutCatalogue.All.Where(c => c.InCard && c.Scope == ShortcutScope.ScriptEditor)
                .Concat(FlyoutExtraIds.Select(id => ShortcutCatalogue.Find(id)!));
            return [.. Rows(map, commands).Select(r => new ScriptShortcut(r.Item.Text, r.Item.Keys))];
        });

    // The script keys a PartiQL tab honours: run, stop, complete, comments, panes, result tabs and the edits that only touch text.
    private static readonly HashSet<string> PartiQlFlyoutIds = new(StringComparer.Ordinal)
    {
        "script.run-statement", "script.run-all", "script.stop", "script.complete", "script.toggle-comment", "script.block-comment",
        "script.switch-pane", "script.move-up", "script.move-down", "script.duplicate-up", "script.duplicate-down",
        "script.zoom-in", "script.zoom-out", "script.zoom-reset", "script.find",
        "script.result-tab-1", "script.result-tab-2", "script.result-tab-3", "script.result-tab-4", "script.result-tab-5",
        "script.result-tab-6", "script.result-tab-7", "script.result-tab-8", "script.result-tab-9",
    };

    private static Snapshot<IReadOnlyList<ScriptShortcut>>? _partiQlFlyout;

    /// <summary>The rows of the PartiQL tab's shortcuts flyout: the script keys that also apply to a PartiQL statement.</summary>
    internal static IReadOnlyList<ScriptShortcut> PartiQlFlyoutFor(KeyBindingService bindings) =>
        Cached(ref _partiQlFlyout, bindings, map =>
        {
            var commands = ShortcutCatalogue.All.Where(c => c.Scope == ShortcutScope.ScriptEditor && PartiQlFlyoutIds.Contains(c.Id));
            return [.. Rows(map, commands).Select(r => new ScriptShortcut(r.Item.Text, r.Item.Keys))];
        });

    private static T Cached<T>(ref Snapshot<T>? slot, KeyBindingService bindings, Func<KeyBindingMap, T> build)
    {
        var map = bindings.Map;
        if (slot is { } hit && ReferenceEquals(hit.Service, bindings) && ReferenceEquals(hit.Map, map)) return hit.Value;
        var value = build(map);
        slot = new Snapshot<T>(bindings, map, value);
        return value;
    }

    // One row per command with a key to show: the keys joined, or the text of a display-only entry. Unassigned commands have
    // no row. The nine result tab commands are one row while they all have their default keys (Ctrl+1 to 9).
    private static IEnumerable<(ShortcutCommand Command, ShortcutItem Item)> Rows(KeyBindingMap map, IEnumerable<ShortcutCommand> commands)
    {
        var collapse = ResultTabsAreDefault(map);
        foreach (var command in commands)
        {
            if (collapse && ResultTabNumber(command.Id) is { } number)
            {
                if (number == 1) yield return (command, ResultTabRow(map, command));
                continue;
            }
            if (ItemOf(map, command) is { } item) yield return (command, item);
        }
    }

    private static ShortcutItem? ItemOf(KeyBindingMap map, ShortcutCommand command)
    {
        var text = command.Description ?? command.Title;
        if (command.Display is { } display) return new ShortcutItem(display, text);
        var gestures = map.GesturesOf(command.Id);
        return gestures.Count == 0 ? null : new ShortcutItem(string.Join(" / ", gestures.Select(GestureKeys.UsText).Distinct()), text);
    }

    private const string ResultTabPrefix = "script.result-tab-";

    private static int? ResultTabNumber(string id) =>
        id.StartsWith(ResultTabPrefix, StringComparison.Ordinal) && int.TryParse(id.AsSpan(ResultTabPrefix.Length), out var n) ? n : null;

    private static bool ResultTabsAreDefault(KeyBindingMap map)
    {
        for (var n = 1; n <= 9; n++)
            if (map.IsCustomised(ResultTabPrefix + n)) return false;
        return true;
    }

    private static ShortcutItem ResultTabRow(KeyBindingMap map, ShortcutCommand first)
    {
        var from = GestureKeys.UsText(map.GesturesOf(first.Id)[0]);
        var to = GestureKeys.UsText(map.GesturesOf(ResultTabPrefix + 9)[0]);
        return new ShortcutItem($"{from} to {to[(to.LastIndexOf('+') + 1)..]}", "Open result tab 1 to 9");
    }
}
