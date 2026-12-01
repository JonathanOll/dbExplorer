using System.Text.RegularExpressions;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.Core.Tests;

public partial class ShortcutCatalogueTests
{
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*(\.[a-z0-9]+(-[a-z0-9]+)*)+$")]
    private static partial Regex IdShape();

    [Fact]
    public void Ids_AreUnique_AndLowerCaseDotted()
    {
        var ids = ShortcutCatalogue.All.Select(c => c.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Matches(IdShape(), id));
    }

    [Fact]
    public void Rebindable_HasTheFiftySevenCommands_EachWithAtLeastOneDefault()
    {
        var rebindable = ShortcutCatalogue.Rebindable.ToList();
        Assert.Equal(57, rebindable.Count);
        Assert.All(rebindable, c => Assert.NotEmpty(c.Defaults));
        Assert.All(ShortcutCatalogue.Fixed, c => Assert.False(c.Rebindable));
        Assert.Equal(ShortcutCatalogue.All.Count, rebindable.Count + ShortcutCatalogue.Fixed.Count());
    }

    [Fact]
    public void EveryRebindableDefault_IsAllowedByTheValidator_WithoutWarning_ExceptTheExemptDefaults()
    {
        // The AltGr warning is only for what the user types: a default is exempt (Ctrl+Alt+F is the shipped search shortcut).
        foreach (var command in ShortcutCatalogue.Rebindable)
            foreach (var gesture in command.Defaults)
                Assert.True(GestureRules.Validate(gesture).Problem == GestureProblem.None, $"{command.Id}: {gesture}");
    }

    // Pairs of defaults in overlapping scopes that share a gesture, yet never compete in the running app: the keys go to
    // whichever control has the focus, or the other side returns early. One group per reason; every pair of a group is allowed.
    private static readonly (string Why, string[] Ids)[] FocusDisambiguated =
    [
        // MainShortcuts only takes Escape while IsShortcutsVisible (the card covers the tabs); the quick open, palette and search
        // overlays (QuickOpenOverlay/CommandPaletteOverlay/SearchOverlay.OnKeyDown) handle it while they have the focus;
        // ClaudePanelView.OnPanelKeyDown owns it inside the panel, and ScriptTabView.OnKeyDown returns early for keys typed
        // in the Claude panel.
        ("Escape", ["app.close-shortcuts", "script.escape", "claude.stop-or-close", "popup.close"]),

        // The overlays are modal and take the key in their own handler; the navigator (TreeView.KeyDown in MainWindow) and
        // the diagram (DiagramView.OnKeyDown) only see Enter while they have the focus.
        ("Enter", ["popup.confirm", "navigator.open", "diagram.open-table"]),

        // The quick open and the palette handle Tab while open; AvaloniaEdit indents with it while the editor has the focus.
        ("Tab", ["popup.switch-scope", "script.indent"]),

        // ScriptTabView.OnKeyDown returns early for any key typed inside ClaudePanelView ("Ctrl+Enter there must never run
        // the script"); the panel's OnRequestKeyDown takes it.
        ("Ctrl+Enter", ["claude.prepare", "script.run-statement"]),

        // The editor's ScriptKeyAction.Complete needs Editor.IsKeyboardFocusWithin; the grid's HandleSelectionKey needs the
        // focus in the grid (ResultGrid.OnGridKeyDown).
        ("Ctrl+Space", ["script.complete", "grid.select-columns"]),

        // The editor's own copy runs while the editor has the focus; ResultGrid.HandleCopyKey while a grid has it.
        ("Ctrl+C", ["script.copy", "grid.copy"]),

        // Editor zoom is an IsEditorCommand: ScriptTabView.OnKeyDown runs it only when Editor.TextArea.IsFocused, while
        // PlanView.OnKeyDown zooms the plan when the plan has the focus.
        ("Plan zoom in", ["script.zoom-in", "plan.zoom-in"]),
        ("Plan zoom out", ["script.zoom-out", "plan.zoom-out"]),
        ("Plan zoom reset", ["script.zoom-reset", "plan.zoom-reset"]),
    ];

    [Fact]
    public void NoTwoDefaults_CollideInOverlappingScopes_ExceptTheFocusDisambiguatedPairs()
    {
        var allowed = new HashSet<(string, string)>();
        foreach (var (_, ids) in FocusDisambiguated)
            foreach (var a in ids)
                foreach (var b in ids)
                    if (a != b) allowed.Add((a, b));

        var found = new HashSet<(string, string)>();
        var unexpected = new List<string>();
        var all = ShortcutCatalogue.All;
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++)
            {
                var (a, b) = (all[i], all[j]);
                if (!ShortcutScopes.Overlaps(a.Scope, b.Scope)) continue;
                var shared = a.Defaults.FirstOrDefault(g => b.Defaults.Contains(g));
                if (shared == default) continue;
                found.Add((a.Id, b.Id));
                if (!allowed.Contains((a.Id, b.Id))) unexpected.Add($"{a.Id} ({a.Scope}) and {b.Id} ({b.Scope}) both use {shared}");
            }

        Assert.Empty(unexpected);
        // An allowlisted id that no longer collides with anything is a stale entry: remove it.
        var colliding = found.SelectMany(p => new[] { p.Item1, p.Item2 }).ToHashSet();
        var stale = FocusDisambiguated.SelectMany(g => g.Ids).Where(id => !colliding.Contains(id)).ToList();
        Assert.Empty(stale);
    }

    [Fact]
    public void Overlaps_IsSymmetric_AndMatchesTheRule()
    {
        var scopes = Enum.GetValues<ShortcutScope>();
        foreach (var a in scopes)
            foreach (var b in scopes)
                Assert.Equal(ShortcutScopes.Overlaps(a, b), ShortcutScopes.Overlaps(b, a));

        foreach (var scope in scopes)
        {
            Assert.True(ShortcutScopes.Overlaps(ShortcutScope.Global, scope));
            Assert.True(ShortcutScopes.Overlaps(ShortcutScope.Popup, scope));
            Assert.True(ShortcutScopes.Overlaps(scope, scope));
        }

        Assert.True(ShortcutScopes.Overlaps(ShortcutScope.ScriptEditor, ShortcutScope.Grid));
        Assert.True(ShortcutScopes.Overlaps(ShortcutScope.ScriptEditor, ShortcutScope.Plan));
        Assert.True(ShortcutScopes.Overlaps(ShortcutScope.ScriptEditor, ShortcutScope.ClaudePanel));
        Assert.True(ShortcutScopes.Overlaps(ShortcutScope.TableTab, ShortcutScope.Grid));
        foreach (var other in new[] { ShortcutScope.TableTab, ShortcutScope.Diagram, ShortcutScope.Compare, ShortcutScope.Navigator })
            Assert.False(ShortcutScopes.Overlaps(ShortcutScope.ScriptEditor, other));
        Assert.False(ShortcutScopes.Overlaps(ShortcutScope.Navigator, ShortcutScope.Grid));
        Assert.False(ShortcutScopes.Overlaps(ShortcutScope.Diagram, ShortcutScope.Plan));
    }

    [Theory]
    [InlineData("app.command-palette", "Ctrl+Shift+K")]
    [InlineData("view.navigator", "Ctrl+B")]
    [InlineData("app.shortcuts", "F1")]
    [InlineData("app.settings", "Ctrl+OemComma")]
    [InlineData("go.table", "Ctrl+T")]
    [InlineData("go.table-anywhere", "Ctrl+Shift+P")]
    [InlineData("go.history", "Ctrl+Shift+H")]
    [InlineData("go.search", "Ctrl+Alt+F")]
    [InlineData("tab.reopen", "Ctrl+Shift+T")]
    [InlineData("file.new-script", "Ctrl+N")]
    [InlineData("file.open-script", "Ctrl+O")]
    [InlineData("tab.close", "Ctrl+W")]
    [InlineData("tab.next", "Ctrl+Tab")]
    [InlineData("tab.previous", "Ctrl+Shift+Tab")]
    [InlineData("tab.next-database", "Ctrl+Alt+PageDown")]
    [InlineData("tab.previous-database", "Ctrl+Alt+PageUp")]
    [InlineData("table.jump-column", "Ctrl+L")]
    [InlineData("table.reload", "F5")]
    [InlineData("script.run-statement", "Ctrl+Enter")]
    [InlineData("script.run-all", "F5")]
    [InlineData("script.run-statement-group", "Ctrl+Shift+Enter")]
    [InlineData("script.run-all-group", "Ctrl+Shift+F5")]
    [InlineData("file.save-script", "Ctrl+S")]
    [InlineData("script.stop", "Ctrl+Pause")]
    [InlineData("script.estimated-plan", "Ctrl+L")]
    [InlineData("script.actual-plan", "Ctrl+M")]
    [InlineData("script.format", "Ctrl+Shift+F")]
    public void EveryRebindableId_OfThePalette_ExistsInTheCatalogue(string id, string firstDefault)
    {
        var command = ShortcutCatalogue.Find(id);
        Assert.NotNull(command);
        Assert.True(command.Rebindable);
        Assert.True(ShortcutCatalogue.IsKnown(id));
        Assert.Equal(Gesture.Parse(firstDefault), command.Defaults[0]);
    }

    [Fact]
    public void Defaults_KeepTodaysAlternates()
    {
        void Has(string id, params string[] gestures) =>
            Assert.Equal(gestures.Select(Gesture.Parse), ShortcutCatalogue.Find(id)!.Defaults);

        Has("script.stop", "Ctrl+Pause", "Ctrl+Cancel");
        Has("script.toggle-comment", "Ctrl+OemQuestion", "Ctrl+Divide");
        Has("script.fold", "Ctrl+Shift+OemOpenBrackets", "Ctrl+Shift+Subtract");
        Has("script.unfold", "Ctrl+Shift+OemCloseBrackets", "Ctrl+Shift+Add");
        Has("script.zoom-in", "Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus");
        Has("script.zoom-out", "Ctrl+OemMinus", "Ctrl+Subtract");
        Has("script.zoom-reset", "Ctrl+D0", "Ctrl+NumPad0", "Ctrl+Shift+D0");
        Has("script.result-tab-3", "Ctrl+D3", "Ctrl+Shift+D3", "Ctrl+NumPad3");
        Has("plan.zoom-in", "Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus");
        Has("diagram.zoom-fit", "Ctrl+D0", "Ctrl+NumPad0", "Ctrl+Shift+D0");
        for (var n = 1; n <= 9; n++) Assert.NotNull(ShortcutCatalogue.Find($"script.result-tab-{n}"));
        Assert.Null(ShortcutCatalogue.Find("script.result-tab-0"));
        Assert.Null(ShortcutCatalogue.Find("script.result-tab-10"));
    }

    [Fact]
    public void Scopes_AreTheOnesOfTheBrief()
    {
        Assert.Equal(ShortcutScope.Global, ShortcutCatalogue.Find("go.table")!.Scope);
        Assert.Equal(ShortcutScope.TableTab, ShortcutCatalogue.Find("table.reload")!.Scope);
        Assert.Equal(ShortcutScope.ScriptEditor, ShortcutCatalogue.Find("script.run-all")!.Scope);
        Assert.Equal(ShortcutScope.Plan, ShortcutCatalogue.Find("plan.zoom-reset")!.Scope);
        Assert.Equal(ShortcutScope.Diagram, ShortcutCatalogue.Find("diagram.zoom-in")!.Scope);
    }

    [Fact]
    public void FixedEntries_IncludeTheChordPrefix_AndTheEditorClipboardKeys()
    {
        var fixedEntries = ShortcutCatalogue.Fixed.ToList();
        bool Has(ShortcutScope scope, string gesture) =>
            fixedEntries.Any(c => c.Scope == scope && c.Defaults.Contains(Gesture.Parse(gesture)));

        Assert.Contains(fixedEntries, c => c.Scope == ShortcutScope.ScriptEditor && c.Defaults.Contains(Gesture.Parse("Ctrl+K")));
        foreach (var key in new[] { "Ctrl+C", "Ctrl+X", "Ctrl+V", "Ctrl+Z", "Ctrl+Y", "Ctrl+A", "Ctrl+F", "Tab", "Shift+Tab" })
            Assert.True(Has(ShortcutScope.ScriptEditor, key), key);
        Assert.True(Has(ShortcutScope.Global, "Alt+F4"));
        Assert.True(Has(ShortcutScope.Compare, "F8"));
        Assert.True(Has(ShortcutScope.Compare, "Shift+F8"));
        Assert.True(Has(ShortcutScope.Popup, "Alt+D5"));

        // The chords and the mouse gestures are shown, not bound: no gesture to take, only a text.
        var chords = fixedEntries.Where(c => c.Display is not null).ToList();
        Assert.All(chords, c => Assert.Empty(c.Defaults));
        Assert.Contains(chords, c => c.Display == "Ctrl+K, Ctrl+L");
        Assert.Contains(chords, c => c.Display == "Alt+click / middle-click");
        Assert.Contains(chords, c => c.Display == "Mouse wheel");
    }

    [Fact]
    public void EveryEntry_HasATitle_ASection_AndShowsSomething()
    {
        foreach (var command in ShortcutCatalogue.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(command.Title), command.Id);
            Assert.False(string.IsNullOrWhiteSpace(command.Section), command.Id);
            Assert.True(command.Defaults.Count > 0 || command.Display is not null, command.Id);
        }
    }

    [Fact]
    public void OnlyFixedEntries_AreLeftOutOfTheCard()
    {
        var hidden = ShortcutCatalogue.All.Where(c => !c.InCard).ToList();

        Assert.All(hidden, c => Assert.False(c.Rebindable, c.Id));
        Assert.All(ShortcutCatalogue.Rebindable, c => Assert.True(c.InCard, c.Id));
        foreach (var id in new[] { "script.undo", "script.chord-prefix", "script.find", "file.exit", "menu.file", "table.insert-row" })
            Assert.False(ShortcutCatalogue.Find(id)!.InCard, id);
        foreach (var id in new[] { "script.escape", "navigator.refresh", "table.set-null", "grid.copy", "script.indent-outdent", "script.chord-format" })
            Assert.True(ShortcutCatalogue.Find(id)!.InCard, id);
    }

    [Fact]
    public void Find_IsCaseSensitive_AndNullForUnknown()
    {
        Assert.NotNull(ShortcutCatalogue.Find("go.table"));
        Assert.Null(ShortcutCatalogue.Find("Go.Table"));
        Assert.Null(ShortcutCatalogue.Find("go.nothing"));
        Assert.Null(ShortcutCatalogue.Find(""));
        Assert.False(ShortcutCatalogue.IsKnown("GO.TABLE"));
        Assert.True(ShortcutCatalogue.IsKnown("go.table"));
    }
}
