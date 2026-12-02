using DbExplorer.Core.Shortcuts;

namespace DbExplorer.Core.Tests;

/// <summary>The Visual Studio, VS Code and Rider presets: the data must be valid, since applying a preset throws on a reserved key and skips unknown ids.</summary>
public class ShortcutPresetTests
{
    // The AltGr warning is for what the user types; a preset is reviewed data. Rider's format key is Ctrl+Alt+L: that is the IDE's
    // own key, kept on purpose (it types "|" on an AZERTY AltGr layout, the page warns the user when they press it).
    private static readonly (string Preset, string Id, string Gesture)[] AltGrAllowlist =
    [
        ("Rider", "script.format", "Ctrl+Alt+L"),
    ];

    private static IEnumerable<(ShortcutPreset Preset, string Id, string Text)> EveryEntryGesture() =>
        from preset in ShortcutPresets.All
        from entry in preset.Entries
        from text in entry.Value
        select (preset, entry.Key, text);

    public static TheoryData<string> PresetNames() => [.. ShortcutPresets.All.Select(p => p.Name)];

    private static ShortcutPreset Named(string name) => ShortcutPresets.All.Single(p => p.Name == name);

    [Fact]
    public void ThreePresets_AreNamed_VisualStudio_VSCode_Rider()
    {
        Assert.Equal(["Visual Studio", "VS Code", "Rider"], ShortcutPresets.All.Select(p => p.Name));
    }

    [Fact]
    public void EveryPresetId_IsAKnownRebindableCommand()
    {
        // ApplyPreset skips an unknown id silently: a typo must fail here instead.
        foreach (var preset in ShortcutPresets.All)
            foreach (var id in preset.Entries.Keys)
                Assert.True(ShortcutCatalogue.Find(id) is { Rebindable: true }, $"{preset.Name}: '{id}' is not a rebindable command");
    }

    [Fact]
    public void EveryPresetGesture_Parses()
    {
        foreach (var (preset, id, text) in EveryEntryGesture())
            Assert.True(Gesture.TryParse(text, out _), $"{preset.Name} {id}: '{text}' does not parse");
    }

    [Fact]
    public void NoPresetGesture_IsReservedByAFixedCommand()
    {
        // On the plain defaults, so the result does not depend on the order of the entries.
        var map = new KeyBindingMap(null);
        foreach (var (preset, id, text) in EveryEntryGesture())
        {
            var conflicts = map.Conflicts(id, Gesture.Parse(text));
            Assert.True(conflicts.All(c => !c.Reserved), $"{preset.Name} {id}: {text} is reserved by {conflicts.FirstOrDefault(c => c.Reserved)?.With.Id}");
        }
    }

    [Fact]
    public void EveryPresetGesture_IsAllowedByTheValidator_WithoutWarning()
    {
        foreach (var (preset, id, text) in EveryEntryGesture())
        {
            var gesture = Gesture.Parse(text);
            var check = GestureRules.Validate(gesture);
            Assert.True(check.IsAllowed, $"{preset.Name} {id}: {text}: {check.Message}");
            if (check.AltGrWarning)
                Assert.True(AltGrAllowlist.Contains((preset.Name, id, text)), $"{preset.Name} {id}: {text} warns on AltGr keyboards");
        }
    }

    [Fact]
    public void NoGesture_AppearsTwice_InOverlappingScopes_OfOnePreset()
    {
        // ApplyPreset is order-dependent: a later entry would silently take the gesture from an earlier one.
        foreach (var preset in ShortcutPresets.All)
        {
            var listed = (from entry in preset.Entries
                          from text in entry.Value
                          select (Id: entry.Key, Gesture: Gesture.Parse(text), Scope: ShortcutCatalogue.Find(entry.Key)!.Scope)).ToList();
            for (var i = 0; i < listed.Count; i++)
                for (var j = i + 1; j < listed.Count; j++)
                    Assert.False(
                        listed[i].Gesture == listed[j].Gesture && ShortcutScopes.Overlaps(listed[i].Scope, listed[j].Scope),
                        $"{preset.Name}: {listed[i].Gesture} is listed for {listed[i].Id} and {listed[j].Id}");
        }
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Applying_EachPreset_LeavesNoTwoCommandsOnOneGesture_InOverlappingScopes(string name)
    {
        // The shipped defaults keep a few pairs that focus tells apart (Ctrl+Enter in the editor and in the Claude panel, see
        // ShortcutCatalogueTests): only a pair the preset introduces counts.
        var defaults = new KeyBindingMap(null);
        var map = defaults.ApplyPreset(Named(name));
        foreach (var command in ShortcutCatalogue.All)
            foreach (var gesture in map.GesturesOf(command.Id))
            {
                var known = defaults.Conflicts(command.Id, gesture).Select(c => c.With.Id).ToHashSet();
                var introduced = map.Conflicts(command.Id, gesture).Select(c => c.With.Id).Where(id => !known.Contains(id)).ToList();
                Assert.True(introduced.Count == 0, $"{name}: {gesture} is on {command.Id} and on {string.Join(", ", introduced)}");
            }
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Applying_EachPreset_GivesEachListedCommand_ExactlyItsList(string name)
    {
        var preset = Named(name);
        var map = new KeyBindingMap(null).ApplyPreset(preset);
        foreach (var (id, texts) in preset.Entries)
            Assert.Equal(texts.Select(Gesture.Parse), map.GesturesOf(id));
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Applying_EachPreset_LeavesUnmentionedCommands_OnTheirDefaults_MinusWhatWasTaken(string name)
    {
        var preset = Named(name);
        var map = new KeyBindingMap(null).ApplyPreset(preset);
        foreach (var command in ShortcutCatalogue.Rebindable.Where(c => !preset.Entries.ContainsKey(c.Id)))
        {
            // A taken gesture goes only when the scopes overlap; an unmentioned command is never given anything new.
            var expected = command.Defaults.Where(g => !HeldByAnEntry(preset, command, g)).ToList();
            Assert.Equal(expected, map.GesturesOf(command.Id));
        }
    }

    private static bool HeldByAnEntry(ShortcutPreset preset, ShortcutCommand command, Gesture gesture) =>
        preset.Entries.Any(e => ShortcutScopes.Overlaps(ShortcutCatalogue.Find(e.Key)!.Scope, command.Scope)
                                && e.Value.Select(Gesture.Parse).Contains(gesture));

    [Fact]
    public void APresetGesture_ThatIsTheDefaultOfAnUnmentionedCommand_LeavesThatCommandUnassigned()
    {
        // The shipped presets have no such entry (the cases they hit are listed above), but the rule is the spec's: the holder
        // loses the key, it is not duplicated and not moved to another key.
        var preset = new ShortcutPreset("synthetic", new Dictionary<string, string[]> { ["go.table"] = ["Ctrl+B"] });

        var map = new KeyBindingMap(null).ApplyPreset(preset);

        Assert.Equal([Gesture.Parse("Ctrl+B")], map.GesturesOf("go.table"));
        Assert.Empty(map.GesturesOf("view.navigator"));
        Assert.Equal("go.table", map.Resolve(ShortcutScope.Global, Gesture.Parse("Ctrl+B")));
        Assert.Empty(map.Conflicts("go.table", Gesture.Parse("Ctrl+B")));
    }

    [Fact]
    public void VisualStudioPreset_KeepsFormatOnItsDefault()
    {
        // go.search cannot take Ctrl+Shift+F (reserved by the table's column filter), so format is not unassigned.
        Assert.False(Named("Visual Studio").Entries.ContainsKey("script.format"));
        var map = new KeyBindingMap(null).ApplyPreset(Named("Visual Studio"));
        Assert.Equal([Gesture.Parse("Ctrl+Shift+F")], map.GesturesOf("script.format"));
    }

    [Fact]
    public void VSCodePreset_StealingDefaults_LeavesTheOldHolders_WithoutTheKey_NotDuplicated()
    {
        var map = new KeyBindingMap(null).ApplyPreset(Named("VS Code"));

        // F1 goes to the palette and the shortcuts list ends unassigned; Ctrl+D goes to the next occurrence and delete-lines moves.
        Assert.Empty(map.GesturesOf("app.shortcuts"));
        Assert.Equal("app.command-palette", map.Resolve(ShortcutScope.Global, Gesture.Parse("F1")));
        Assert.Equal("script.next-occurrence", map.Resolve(ShortcutScope.ScriptEditor, Gesture.Parse("Ctrl+D")));
        Assert.Equal([Gesture.Parse("Ctrl+Shift+K")], map.GesturesOf("script.delete-lines"));
        // Ctrl+Shift+K was the palette's default: only delete-lines has it now.
        Assert.Empty(map.Conflicts("script.delete-lines", Gesture.Parse("Ctrl+Shift+K")));
        Assert.DoesNotContain(Gesture.Parse("Ctrl+Shift+K"), map.GesturesOf("app.command-palette"));
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Applying_ThenResetAll_GivesTheDefaults(string name)
    {
        var map = new KeyBindingMap(null).ApplyPreset(Named(name));
        Assert.NotEmpty(map.Overrides);
        Assert.Empty(map.ResetAll().Overrides);
        var reset = map.ResetAll();
        foreach (var command in ShortcutCatalogue.All) Assert.Equal(command.Defaults, reset.GesturesOf(command.Id));
    }

    [Theory]
    [MemberData(nameof(PresetNames))]
    public void Applying_AnyPreset_OnAMapAlreadyCustomised_GivesTheSameResult(string name)
    {
        var customised = new KeyBindingMap(null).Set("go.history", [Gesture.Parse("Ctrl+Alt+H")]);
        Assert.Equal(new KeyBindingMap(null).ApplyPreset(Named(name)).Overrides, customised.ApplyPreset(Named(name)).Overrides);
    }
}
