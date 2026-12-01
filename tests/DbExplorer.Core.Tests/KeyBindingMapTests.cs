using DbExplorer.Core.Shortcuts;

namespace DbExplorer.Core.Tests;

public class KeyBindingMapTests
{
    private static Gesture G(string text) => Gesture.Parse(text);

    private static KeyBindingMap Map(params (string Id, string[] Gestures)[] overrides) =>
        new(overrides.ToDictionary(o => o.Id, o => o.Gestures));

    private static string[] Texts(KeyBindingMap map, string id) => [.. map.GesturesOf(id).Select(g => g.ToString())];

    [Fact]
    public void NoOverrides_GivesTheDefaults()
    {
        var map = new KeyBindingMap(null);

        Assert.Empty(map.Overrides);
        foreach (var command in ShortcutCatalogue.All)
        {
            Assert.Equal(command.Defaults, map.GesturesOf(command.Id));
            Assert.False(map.IsCustomised(command.Id));
        }
        Assert.Equal("table.jump-column", map.Resolve(ShortcutScope.TableTab, G("Ctrl+L")));
    }

    [Fact]
    public void AbsentIsDefault_EmptyListIsUnassigned()
    {
        var map = Map(("go.table", []));

        Assert.Empty(map.GesturesOf("go.table"));
        Assert.Null(map.Resolve(ShortcutScope.Global, G("Ctrl+T")));
        Assert.True(map.IsCustomised("go.table"));
        Assert.Empty(map.Overrides["go.table"]);
        Assert.Equal(["Ctrl+B"], Texts(map, "view.navigator"));
    }

    [Fact]
    public void OverrideEqualToDefaults_IsNotKept()
    {
        var map = Map(("go.table", ["ctrl+t"]), ("script.zoom-in", ["Ctrl+OemPlus", "Ctrl+Add", "Ctrl+Shift+OemPlus"]));

        Assert.Empty(map.Overrides);
        Assert.False(map.IsCustomised("go.table"));
    }

    [Fact]
    public void UnknownIdsAndBadGestures_AreDropped()
    {
        var map = Map(
            ("no.such-command", ["Ctrl+Q"]),
            ("script.complete", ["Ctrl+Shift+Space", "Ctrl++", "not a key"]),
            ("go.table", ["???"]),
            ("script.copy", ["Ctrl+Q"]));

        Assert.Equal(["script.complete"], map.Overrides.Keys);
        Assert.Equal(["Ctrl+Shift+Space"], map.Overrides["script.complete"]);
        Assert.Equal(["Ctrl+T"], Texts(map, "go.table"));
        Assert.Equal(["Ctrl+C"], Texts(map, "script.copy"));
    }

    [Fact]
    public void Overrides_AreCanonical_AndDeduplicated()
    {
        var map = Map(("go.table", ["shift+ctrl+q", "Ctrl+Shift+Q", "alt+q"]));

        Assert.Equal(["Ctrl+Shift+Q", "Alt+Q"], map.Overrides["go.table"]);
    }

    [Fact]
    public void Resolve_IsPerScope()
    {
        var map = new KeyBindingMap(null);

        Assert.Equal("table.jump-column", map.Resolve(ShortcutScope.TableTab, G("Ctrl+L")));
        Assert.Equal("script.estimated-plan", map.Resolve(ShortcutScope.ScriptEditor, G("Ctrl+L")));
        Assert.Null(map.Resolve(ShortcutScope.Global, G("Ctrl+L")));
        Assert.Equal("grid.copy", map.Resolve(ShortcutScope.Grid, G("Ctrl+C")));
    }

    [Fact]
    public void Conflicts_Global_OverlapsEveryScope()
    {
        var map = new KeyBindingMap(null);

        var conflicts = map.Conflicts("view.navigator", G("Ctrl+L"));

        Assert.Equal(["script.estimated-plan", "table.jump-column"], conflicts.Select(c => c.With.Id).Order());
        Assert.All(conflicts, c => Assert.False(c.Reserved));
    }

    [Fact]
    public void Conflicts_FixedKey_IsReserved()
    {
        var map = new KeyBindingMap(null);

        var copy = map.Conflicts("go.table", G("Ctrl+C"));
        Assert.Contains(copy, c => c.With.Id == "grid.copy" && c.Reserved);

        var chord = map.Conflicts("script.format", G("Ctrl+K"));
        var prefix = Assert.Single(chord);
        Assert.Equal("script.chord-prefix", prefix.With.Id);
        Assert.True(prefix.Reserved);

        var space = map.Conflicts("script.format", G("Ctrl+Space"));
        Assert.Contains(space, c => c.With.Id == "grid.select-columns" && c.Reserved);
        Assert.Contains(space, c => c.With.Id == "script.complete" && !c.Reserved);
    }

    [Fact]
    public void Conflicts_IgnoresNonOverlappingScopes_AndTheCommandItself()
    {
        var map = new KeyBindingMap(null);

        var conflicts = map.Conflicts("script.format", G("Ctrl+L"));
        Assert.Equal("script.estimated-plan", Assert.Single(conflicts).With.Id);

        Assert.Empty(map.Conflicts("script.estimated-plan", G("Ctrl+L")));
        Assert.Empty(map.Conflicts("table.jump-column", G("Ctrl+L")));
    }

    [Fact]
    public void TakeOver_RemovesFromTheOther_AndMayLeaveItUnassigned()
    {
        var map = new KeyBindingMap(null).TakeOver("go.table", G("Ctrl+Shift+P"));

        Assert.Equal(["Ctrl+T", "Ctrl+Shift+P"], Texts(map, "go.table"));
        Assert.Empty(map.GesturesOf("go.table-anywhere"));
        Assert.Equal("go.table", map.Resolve(ShortcutScope.Global, G("Ctrl+Shift+P")));
        Assert.True(map.IsCustomised("go.table-anywhere"));
    }

    [Fact]
    public void TakeOver_OnAReservedKey_Throws()
    {
        var map = new KeyBindingMap(null);

        Assert.Throws<InvalidOperationException>(() => map.TakeOver("go.table", G("Ctrl+C")));
        Assert.Throws<InvalidOperationException>(() => map.TakeOver("script.format", G("Ctrl+K")));
    }

    [Fact]
    public void Add_DoesNotDuplicate_AndRemove_OfAnAbsentGestureChangesNothing()
    {
        var map = new KeyBindingMap(null).Add("go.table", G("Ctrl+T")).Add("go.table", G("Ctrl+Q")).Add("go.table", G("Ctrl+Q"));

        Assert.Equal(["Ctrl+T", "Ctrl+Q"], Texts(map, "go.table"));
        Assert.Empty(new KeyBindingMap(null).Remove("go.table", G("Ctrl+Q")).Overrides);
    }

    [Fact]
    public void Remove_OneOfSeveralGestures_KeepsTheOthers()
    {
        var map = new KeyBindingMap(null).Remove("script.zoom-in", G("Ctrl+OemPlus"));

        Assert.Equal(["Ctrl+Add", "Ctrl+Shift+OemPlus"], Texts(map, "script.zoom-in"));
    }

    [Fact]
    public void Set_ReplacesTheList()
    {
        var map = new KeyBindingMap(null).Set("go.table", [G("Ctrl+Q"), G("Alt+Q")]);

        Assert.Equal(["Ctrl+Q", "Alt+Q"], Texts(map, "go.table"));
        Assert.Empty(map.Set("go.table", [G("Ctrl+T")]).Overrides);
    }

    [Fact]
    public void Reset_And_ResetAll()
    {
        var map = new KeyBindingMap(null).Set("go.table", [G("Ctrl+Q")]).Set("view.navigator", []);

        var one = map.Reset("go.table");
        Assert.Equal(["Ctrl+T"], Texts(one, "go.table"));
        Assert.True(one.IsCustomised("view.navigator"));

        Assert.Empty(map.ResetAll().Overrides);
    }

    [Fact]
    public void Reset_IgnoresConflicts()
    {
        var map = new KeyBindingMap(null).Set("go.table", [G("Ctrl+Shift+P")]).Reset("go.table-anywhere");

        Assert.Equal(["Ctrl+Shift+P"], Texts(map, "go.table-anywhere"));
        Assert.Equal(["Ctrl+Shift+P"], Texts(map, "go.table"));
    }

    [Fact]
    public void ApplyPreset_ClearsPreviousOverrides_ThenAppliesWithTakeOver()
    {
        var preset = new ShortcutPreset("Test", new Dictionary<string, string[]>
        {
            ["go.table"] = ["Ctrl+Shift+P"],
            ["go.history"] = ["Ctrl+Alt+H", "Ctrl+Shift+H"],
        });
        var before = new KeyBindingMap(null).Set("view.navigator", []);

        var map = before.ApplyPreset(preset);

        Assert.False(map.IsCustomised("view.navigator"));
        Assert.Equal(["Ctrl+Shift+P"], Texts(map, "go.table"));
        Assert.Equal(["Ctrl+Alt+H", "Ctrl+Shift+H"], Texts(map, "go.history"));
        Assert.Empty(map.GesturesOf("go.table-anywhere"));
        Assert.Equal(["Ctrl+B"], Texts(map, "view.navigator"));
    }

    [Fact]
    public void Edits_DoNotMutateTheOriginal()
    {
        var original = Map(("go.table", ["Ctrl+Q"]));

        _ = original.Add("go.table", G("Alt+Q"));
        _ = original.Remove("go.table", G("Ctrl+Q"));
        _ = original.TakeOver("go.history", G("Ctrl+Q"));
        _ = original.Reset("go.table");
        _ = original.ResetAll();

        Assert.Equal(["go.table"], original.Overrides.Keys);
        Assert.Equal(["Ctrl+Q"], Texts(original, "go.table"));
        Assert.Equal(["Ctrl+Shift+H"], Texts(original, "go.history"));
    }

    [Fact]
    public void Edits_OnAnUnknownOrFixedId_Throw()
    {
        var map = new KeyBindingMap(null);

        Assert.Throws<ArgumentException>(() => map.Add("no.such-command", G("Ctrl+Q")));
        Assert.Throws<ArgumentException>(() => map.Set("script.copy", []));
        Assert.Throws<ArgumentException>(() => map.Conflicts("no.such-command", G("Ctrl+Q")));
    }
}
