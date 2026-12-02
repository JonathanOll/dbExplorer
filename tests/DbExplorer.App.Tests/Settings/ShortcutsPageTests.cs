using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests.Settings;

public class ShortcutsPageTests
{
    // Real settings and key binding service: the page is tested through what it writes and what the service then says.
    private sealed class Rig
    {
        public SettingsService Service { get; } = new(new());
        public KeyBindingService Keys { get; }
        public List<AppSettings> Saved { get; } = [];
        public List<(string Title, string Message)> Asked { get; } = [];
        public bool Answer = true;
        public bool PersistOk = true;
        public string? Copied;
        public ShortcutsSettingsPage Page { get; }

        public Rig()
        {
            Service.Persist = s => { Saved.Add(s); return PersistOk; };
            Keys = new KeyBindingService(Service);
            var ctx = new SettingsContext(Service)
            {
                Keys = Keys,
                CopyText = t => { Copied = t; return Task.CompletedTask; },
                Confirm = (title, message) => { Asked.Add((title, message)); return Task.FromResult(Answer); },
            };
            Page = new ShortcutsSettingsPage(ctx);
        }

        public ShortcutRowViewModel Row(string id) => Page.Row(id)!;

        public string[] Chips(string id) => [.. Row(id).Gestures.Select(g => g.Text)];
    }

    private static Gesture G(string text) => Gesture.Parse(text);

    [Fact]
    public void ListsEveryCommandOfTheCatalogue_InTheSectionsOfTheCard()
    {
        var rig = new Rig();

        var rows = rig.Page.VisibleSections.SelectMany(s => s.Rows).ToList();

        Assert.Equal(ShortcutCatalogue.All.Count, rows.Count);
        var cardTitles = ShortcutCatalog.Sections.Select(s => s.Title).ToList();
        Assert.Equal(cardTitles, rig.Page.VisibleSections.Select(s => s.Title).Where(cardTitles.Contains));
        Assert.All(rig.Page.VisibleSections, s => Assert.All(s.Rows, r => Assert.Equal(s.Title, r.Command.Section)));
    }

    [Fact]
    public void TheSettingsShortcutIsListed() =>
        Assert.Contains(ShortcutCatalog.Sections.SelectMany(s => s.Items), i => i.Keys == "Ctrl+," && i.Text.Contains("settings"));

    [Fact]
    public void TheSubtitle_ExplainsTheCaptureAndTheFixedKeys() =>
        Assert.Equal("Click a key box and press the keys to change a shortcut. Fixed shortcuts cannot be changed.", new Rig().Page.Subtitle);

    // ---- assigning ----

    [Fact]
    public async Task Assign_NoConflict_AddsTheGesture_AndPersists()
    {
        var rig = new Rig();

        var applied = await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));

        Assert.True(applied);
        Assert.Equal(["Ctrl+T", "Ctrl+Shift+J"], rig.Chips("go.table"));
        Assert.True(rig.Row("go.table").IsCustomised);
        Assert.Null(rig.Row("go.table").Message);
        Assert.Empty(rig.Asked);
        Assert.Equal(["Ctrl+T", "Ctrl+Shift+J"], rig.Saved.Last().KeyBindings.Overrides["go.table"]);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Shift+Tab")]
    public async Task Assign_Rejected_ByTheValidator_SetsTheMessage_AndChangesNothing(string text)
    {
        var rig = new Rig();

        var applied = await rig.Page.AssignAsync("go.table", G(text));

        Assert.False(applied);
        Assert.Equal(GestureRules.Validate(G(text)).Message, rig.Row("go.table").Message);
        Assert.False(rig.Row("go.table").MessageIsWarning);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.Empty(rig.Saved);
    }

    [Fact]
    public async Task Assign_CtrlAlt_AppliesWithTheWarning()
    {
        var rig = new Rig();

        var applied = await rig.Page.AssignAsync("go.table", G("Ctrl+Alt+E"));

        Assert.True(applied);
        Assert.Contains("Ctrl+Alt+E", rig.Chips("go.table"));
        Assert.Contains("types a character", rig.Row("go.table").Message);
        Assert.True(rig.Row("go.table").MessageIsWarning);
    }

    [Theory]
    [InlineData("Ctrl+Left")]
    [InlineData("Ctrl+Right")]
    [InlineData("Ctrl+Shift+Left")]
    [InlineData("Ctrl+Shift+Right")]
    [InlineData("Ctrl+Shift+Home")]
    [InlineData("Ctrl+Shift+End")]
    [InlineData("Ctrl+Up")]
    [InlineData("Ctrl+Down")]
    public async Task Assign_AnEditorMovementKey_ToAGlobalCommand_IsReserved(string text)
    {
        // The window handles global keys before the editor sees them: "Next tab" on Ctrl+Right would kill word-right everywhere.
        var rig = new Rig();

        Assert.False(await rig.Page.AssignAsync("tab.next", G(text)));

        Assert.StartsWith("Reserved by", rig.Row("tab.next").Message);
        Assert.Empty(rig.Asked);
        Assert.Empty(rig.Saved);
    }

    [Fact]
    public async Task Assign_ReAddingACtrlAltDefault_HasNoAltGrWarning()
    {
        var rig = new Rig();
        rig.Page.RemoveGesture("go.search", G("Ctrl+Alt+F"));

        Assert.True(await rig.Page.AssignAsync("go.search", GestureKeys.From(Key.F, KeyModifiers.Control | KeyModifiers.Alt)));

        // It is what the command shipped with: warning about it would blame the user for the default.
        Assert.Null(rig.Row("go.search").Message);
        Assert.False(rig.Row("go.search").IsCustomised);
    }

    [Fact]
    public async Task Assign_UsedByAnotherCommand_AsksThenTakesOver()
    {
        var rig = new Rig();

        Assert.True(await rig.Page.AssignAsync("go.table", G("Ctrl+B")));

        Assert.Equal([("Shortcut already used", "Ctrl+B is also used by Show or hide the navigator. Use it here? Show or hide the navigator will lose it.")], rig.Asked);
        Assert.Contains("Ctrl+B", rig.Chips("go.table"));
        Assert.True(rig.Row("view.navigator").IsUnassigned);
        Assert.Empty(rig.Chips("view.navigator"));
    }

    [Fact]
    public async Task Assign_UsedByAnotherCommand_Declined_ChangesNothing()
    {
        var rig = new Rig { Answer = false };

        Assert.False(await rig.Page.AssignAsync("go.table", G("Ctrl+B")));

        Assert.Single(rig.Asked);
        Assert.Contains("Show or hide the navigator", rig.Asked[0].Message);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.Equal(["Ctrl+B"], rig.Chips("view.navigator"));
        Assert.False(rig.Row("view.navigator").IsUnassigned);
        Assert.Empty(rig.Saved);
    }

    [Fact]
    public async Task Assign_ReservedByAFixedCommand_IsRefused_WithoutAsking()
    {
        var rig = new Rig();

        Assert.False(await rig.Page.AssignAsync("go.table", G("Ctrl+C")));

        Assert.Contains("Reserved by", rig.Row("go.table").Message);
        Assert.False(rig.Row("go.table").MessageIsWarning);
        Assert.Empty(rig.Asked);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.Empty(rig.Saved);
    }

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, "Prepare the question")]
    [InlineData(Key.Enter, KeyModifiers.Alt, "View value")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Control | KeyModifiers.Shift, null)]
    public async Task Assign_ACapturedKeyWithAnAlias_MeetsTheCatalogue(Key key, KeyModifiers mods, string? reservedBy)
    {
        var rig = new Rig();
        var captured = GestureKeys.From(key, mods);

        var applied = await rig.Page.AssignAsync("view.navigator", captured);

        if (reservedBy is null)
        {
            // Ctrl+Shift+[ is a default of "Fold block": the user is asked, not told nothing is held.
            Assert.Single(rig.Asked);
            Assert.Contains("Fold block", rig.Asked[0].Message);
            Assert.True(applied);
            return;
        }
        Assert.False(applied);
        Assert.StartsWith("Reserved by", rig.Row("view.navigator").Message);
        Assert.Contains(reservedBy, rig.Row("view.navigator").Message);
        Assert.Equal(["Ctrl+B"], rig.Chips("view.navigator"));
        Assert.Empty(rig.Saved);
    }

    [Fact]
    public async Task Assign_ReAddingARemovedDefault_ThroughACapture_IsNotACustomisation()
    {
        var rig = new Rig();
        rig.Page.RemoveGesture("script.run-statement-group", G("Ctrl+Shift+Enter"));
        Assert.True(rig.Row("script.run-statement-group").IsUnassigned);

        Assert.True(await rig.Page.AssignAsync("script.run-statement-group", GestureKeys.From(Key.Enter, KeyModifiers.Control | KeyModifiers.Shift)));

        Assert.False(rig.Row("script.run-statement-group").IsCustomised);
        Assert.False(rig.Page.CanReset);
        Assert.Empty(rig.Keys.Map.Overrides);
    }

    [Fact]
    public async Task Assign_SameGestureOnSameCommand_IsIgnored()
    {
        var rig = new Rig();

        Assert.False(await rig.Page.AssignAsync("go.table", G("Ctrl+T")));

        Assert.Null(rig.Row("go.table").Message);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.Empty(rig.Saved);
        Assert.Empty(rig.Asked);
    }

    [Fact]
    public async Task Assign_ToAFixedRow_IsRefused()
    {
        var rig = new Rig();

        Assert.False(await rig.Page.AssignAsync("script.copy", G("Ctrl+Shift+J")));

        Assert.Equal(["Ctrl+C"], rig.Chips("script.copy"));
        Assert.Empty(rig.Saved);
    }

    [Fact]
    public async Task Assign_WhenTheSettingsCannotBeSaved_StillApplies_AndSaysSo()
    {
        var rig = new Rig { PersistOk = false };

        Assert.True(await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J")));

        Assert.Contains("Ctrl+Shift+J", rig.Chips("go.table"));
        Assert.Contains("could not be saved", rig.Row("go.table").Message);
        Assert.True(rig.Row("go.table").MessageIsWarning);
    }

    [Fact]
    public async Task AMessage_IsClearedByTheNextEditOfAnotherRow()
    {
        var rig = new Rig();
        await rig.Page.AssignAsync("go.table", G("Ctrl+C"));
        Assert.NotNull(rig.Row("go.table").Message);

        await rig.Page.AssignAsync("go.history", G("Ctrl+Shift+J"));

        Assert.Null(rig.Row("go.table").Message);
    }

    // ---- removing and resetting ----

    [Fact]
    public void RemoveGesture_LeavesTheOthers()
    {
        var rig = new Rig();

        rig.Page.RemoveGesture("script.zoom-out", G("Ctrl+Subtract"));

        Assert.Equal(["Ctrl+-"], rig.Chips("script.zoom-out"));
        Assert.True(rig.Row("script.zoom-out").IsCustomised);
        Assert.False(rig.Row("script.zoom-out").IsUnassigned);
    }

    [Fact]
    public void RemoveLastGesture_MakesTheRowUnassigned()
    {
        var rig = new Rig();

        rig.Row("go.table").Gestures.Single().Remove.Execute(null);

        Assert.True(rig.Row("go.table").IsUnassigned);
        Assert.Empty(rig.Chips("go.table"));
        Assert.Empty(rig.Saved.Last().KeyBindings.Overrides["go.table"]);
    }

    [Fact]
    public void AChipOfTwoGesturesWithOneLabel_ShowsOnce_AndRemovesBoth()
    {
        var rig = new Rig();

        Assert.Equal(2, rig.Keys.Labels("script.stop").Count);
        Assert.Equal(["Ctrl+Break"], rig.Chips("script.stop"));

        rig.Row("script.stop").Gestures.Single().Remove.Execute(null);

        Assert.True(rig.Row("script.stop").IsUnassigned);
        Assert.Empty(rig.Keys.GesturesOf("script.stop"));
    }

    [Fact]
    public async Task ResetRow_And_PageReset_RestoreDefaults()
    {
        var rig = new Rig();
        Assert.False(rig.Page.CanReset);
        Assert.False(rig.Row("go.table").ResetCommand.CanExecute(null));

        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));
        await rig.Page.AssignAsync("go.history", G("Ctrl+Shift+Y"));
        Assert.True(rig.Page.CanReset);
        Assert.True(rig.Row("go.table").ResetCommand.CanExecute(null));

        rig.Row("go.table").ResetCommand.Execute(null);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.False(rig.Row("go.table").IsCustomised);
        Assert.True(rig.Row("go.history").IsCustomised);
        Assert.True(rig.Page.CanReset);

        rig.Page.ResetToDefaults();
        Assert.Equal(["Ctrl+Shift+H"], rig.Chips("go.history"));
        Assert.False(rig.Page.CanReset);
    }

    // ---- search ----

    [Fact]
    public void Search_FindsByTypedLabel_AndByGesture()
    {
        var rig = new Rig();

        rig.Page.SearchText = "ctrl+shift+t";
        var found = rig.Page.VisibleSections.SelectMany(s => s.Rows).Select(r => r.Command.Id).ToList();
        Assert.Contains("tab.reopen", found);
        Assert.DoesNotContain("go.table", found);

        // What the user's keyboard prints for the settings key (a comma on a US layout, something else elsewhere).
        rig.Page.SearchText = KeyLabels.Show("Ctrl+,");
        Assert.Contains("app.settings", rig.Page.VisibleSections.SelectMany(s => s.Rows).Select(r => r.Command.Id));

        rig.Page.SearchText = "estimated";
        Assert.Contains("script.estimated-plan", rig.Page.VisibleSections.SelectMany(s => s.Rows).Select(r => r.Command.Id));

        rig.Page.SearchText = "nothing like this";
        Assert.True(rig.Page.HasNoShortcuts);
    }

    [Fact]
    public void SearchNamingASection_KeepsItsShortcuts()
    {
        var rig = new Rig();

        rig.Page.SearchText = "linked";

        Assert.Equal(["Linked databases"], rig.Page.VisibleSections.Select(s => s.Title));
    }

    [Fact]
    public void DialogSearch_NarrowsThePageToo()
    {
        var rig = new Rig();

        rig.Page.Filter("pagedown");

        Assert.Equal(["tab.next-database"], rig.Page.VisibleSections.SelectMany(s => s.Rows).Select(r => r.Command.Id));
        Assert.True(rig.Page.MatchesQuery("pagedown"));
        Assert.False(rig.Page.MatchesQuery("zzz"));
        Assert.True(rig.Page.MatchesQuery("keyboard"));
    }

    [Fact]
    public async Task Search_FollowsTheGesturesOfTheRows()
    {
        var rig = new Rig();
        rig.Page.SearchText = "ctrl+shift+j";
        Assert.True(rig.Page.HasNoShortcuts);

        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));

        Assert.Equal(["go.table"], rig.Page.VisibleSections.SelectMany(s => s.Rows).Select(r => r.Command.Id));
    }

    // ---- fixed rows ----

    [Fact]
    public void FixedRows_AreListedGreyed_AndNotEditable()
    {
        var rig = new Rig();

        var copy = rig.Row("script.copy");
        Assert.True(copy.IsFixed);
        Assert.StartsWith("Fixed: ", copy.ReservedTooltip);
        Assert.False(copy.BeginCaptureCommand.CanExecute(null));
        Assert.False(copy.IsUnassigned);
        Assert.Equal(["Ctrl+C"], rig.Chips("script.copy"));
        Assert.All(copy.Gestures, c => Assert.False(c.Remove.CanExecute(null)));

        var chord = rig.Row("script.chord-format");
        Assert.True(chord.IsFixed);
        Assert.Equal(["Ctrl+K, Ctrl+D"], rig.Chips("script.chord-format"));

        var editable = rig.Row("go.table");
        Assert.False(editable.IsFixed);
        Assert.Null(editable.ReservedTooltip);
        Assert.True(editable.BeginCaptureCommand.CanExecute(null));
    }

    // ---- markdown ----

    [Fact]
    public async Task CopyAsMarkdown_ListsCurrentBindings()
    {
        var rig = new Rig();
        rig.Page.SearchText = "ctrl+t";
        await rig.Page.AssignAsync("go.history", G("Ctrl+Shift+J"));
        rig.Page.RemoveGesture("go.table", G("Ctrl+T"));

        await rig.Page.CopyMarkdownCommand.ExecuteAsync(null);

        var text = rig.Copied!;
        Assert.StartsWith("# dbExplorer keyboard shortcuts", text);
        Assert.Contains("## Script", text);
        Assert.Contains("| `Ctrl+Enter` | Run the statement |", text);
        Assert.Contains("| `Ctrl+Shift+H / Ctrl+Shift+J` | Query history: search, re-open or re-run past statements |", text);
        Assert.Contains("| not assigned | Go to a table or object of the selected connection |", text);
        Assert.Contains("| `Ctrl+K, Ctrl+D` |", text);
    }

    // ---- presets ----

    private static ShortcutPreset Preset(string name, params (string Id, string[] Gestures)[] entries) =>
        new(name, entries.ToDictionary(e => e.Id, e => e.Gestures));

    private static async Task Customise(Rig rig)
    {
        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));
        await rig.Page.AssignAsync("go.history", G("Ctrl+Shift+Y"));
    }

    [Fact]
    public void PresetNames_ListsThePresetsInOrder() =>
        Assert.Equal(["Visual Studio", "VS Code", "Rider"], new Rig().Page.PresetNames);

    [Fact]
    public async Task ApplyPreset_AsksWithTheCountAndTheLosers()
    {
        var rig = new Rig();
        await Customise(rig);
        rig.Asked.Clear();

        await rig.Page.ApplyPresetAsync("VS Code");

        var (title, message) = Assert.Single(rig.Asked);
        Assert.Equal("Apply preset", title);
        Assert.StartsWith("VS Code replaces your 2 custom shortcuts. These commands will have no shortcut: ", message);
        Assert.Contains("Keyboard shortcuts", message);   // F1 goes to the palette
        Assert.EndsWith(".", message);
        // A command that keeps a key is not listed.
        Assert.DoesNotContain("Go to a table or object of the selected connection", message);
    }

    [Fact]
    public async Task ApplyPreset_SaysOneCustomShortcut_InTheSingular()
    {
        var rig = new Rig();
        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));
        rig.Asked.Clear();

        await rig.Page.ApplyPresetAsync(Preset("Mine", ("app.shortcuts", [])));

        Assert.Equal([("Apply preset", "Mine replaces your 1 custom shortcut. These commands will have no shortcut: Keyboard shortcuts.")], rig.Asked);
    }

    [Fact]
    public async Task ApplyPreset_WithNoCustomShortcut_ButALoser_NamesTheLoser_WithoutTheCount()
    {
        var rig = new Rig();

        await rig.Page.ApplyPresetAsync(Preset("Mine", ("app.shortcuts", [])));

        Assert.Equal([("Apply preset", "Apply Mine? These commands will have no shortcut: Keyboard shortcuts.")], rig.Asked);
    }

    [Fact]
    public async Task ApplyPreset_WithOnlyCustomShortcuts_AndNoLoser_SaysNoLoser()
    {
        var rig = new Rig();
        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));
        rig.Asked.Clear();

        await rig.Page.ApplyPresetAsync(Preset("Mine", ("go.history", ["Ctrl+Shift+H"])));

        Assert.Equal([("Apply preset", "Mine replaces your 1 custom shortcut.")], rig.Asked);
    }

    [Fact]
    public async Task ApplyPreset_WithNothingCustom_AndNobodyLosing_AsksTheShortForm()
    {
        var rig = new Rig();

        // None of the shipped presets frees a key from nobody, so the short form is tested with a harmless one.
        await rig.Page.ApplyPresetAsync(Preset("Mine", ("go.table", ["Ctrl+P"])));

        Assert.Equal([("Apply preset", "Apply Mine?")], rig.Asked);
    }

    [Fact]
    public async Task ApplyPreset_No_ChangesNothing()
    {
        var rig = new Rig { Answer = false };
        await Customise(rig);
        var saves = rig.Saved.Count;

        await rig.Page.ApplyPresetAsync("VS Code");

        Assert.Single(rig.Asked, a => a.Title == "Apply preset");
        Assert.Equal(saves, rig.Saved.Count);
        Assert.Equal(["go.history", "go.table"], rig.Keys.Map.Overrides.Keys.Order());
        Assert.Equal(["Ctrl+T", "Ctrl+Shift+J"], rig.Chips("go.table"));
        Assert.Equal(["F1"], rig.Chips("app.shortcuts"));
    }

    [Fact]
    public async Task ApplyPreset_Yes_ReplacesAllOverrides_AndRowsStayEditable()
    {
        var rig = new Rig();
        await Customise(rig);

        await rig.Page.ApplyPresetAsync("VS Code");

        // The user's own keys are gone, the preset's are in.
        Assert.Equal(["Ctrl+P"], rig.Chips("go.table"));
        Assert.Equal(["Ctrl+Shift+H"], rig.Chips("go.history"));
        Assert.False(rig.Row("go.history").IsCustomised);
        Assert.Equal(["Ctrl+Shift+P", "F1"], rig.Chips("app.command-palette"));
        Assert.True(rig.Row("app.shortcuts").IsUnassigned);
        Assert.Equal(["Ctrl+P"], rig.Saved.Last().KeyBindings.Overrides["go.table"]);
        Assert.True(rig.Page.CanReset);
        Assert.All(rig.Page.VisibleSections.SelectMany(s => s.Rows).Where(r => !r.IsFixed),
            r => Assert.True(r.BeginCaptureCommand.CanExecute(null)));
    }

    [Fact]
    public async Task ApplyPreset_KeepsTheListInstance_SoTheViewIsNotRebuilt()
    {
        var rig = new Rig();
        var before = rig.Page.VisibleSections;

        await rig.Page.ApplyPresetAsync("VS Code");

        Assert.Same(before, rig.Page.VisibleSections);
    }

    [Fact]
    public async Task ApplyPreset_ThenAssign_Works()
    {
        var rig = new Rig();
        await rig.Page.ApplyPresetAsync("VS Code");

        var row = rig.Row("go.history");
        row.BeginCaptureCommand.Execute(null);
        Assert.True(row.IsCapturing);
        await row.AssignCommand.ExecuteAsync(G("Ctrl+Shift+J"));

        Assert.Equal(["Ctrl+Shift+H", "Ctrl+Shift+J"], rig.Chips("go.history"));
        Assert.True(await rig.Page.AssignAsync("app.shortcuts", G("Ctrl+Shift+F1")));
        Assert.Equal(["Ctrl+Shift+F1"], rig.Chips("app.shortcuts"));
        // A removal and a reset still work on a row the preset changed.
        rig.Page.RemoveGesture("go.table", G("Ctrl+P"));
        Assert.True(rig.Row("go.table").IsUnassigned);
        rig.Row("go.table").ResetCommand.Execute(null);
        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
    }

    [Fact]
    public async Task Preset_DoesNotRemainSelected_AfterApplying()
    {
        var rig = new Rig();
        rig.Page.SelectedPreset = "VS Code";
        Assert.True(rig.Page.ApplySelectedPresetCommand.CanExecute(null));

        await rig.Page.ApplySelectedPresetCommand.ExecuteAsync(null);

        Assert.Single(rig.Asked);
        Assert.Equal(["Ctrl+P"], rig.Chips("go.table"));
        Assert.Null(rig.Page.SelectedPreset);
        Assert.False(rig.Page.ApplySelectedPresetCommand.CanExecute(null));
    }

    [Fact]
    public async Task Preset_StaysSelected_WhenTheUserDeclines()
    {
        var rig = new Rig { Answer = false };
        rig.Page.SelectedPreset = "Rider";

        await rig.Page.ApplySelectedPresetCommand.ExecuteAsync(null);

        Assert.Equal("Rider", rig.Page.SelectedPreset);
    }

    [Fact]
    public void ApplyButton_IsDisabledUntilAPresetIsPicked_AndSaysWhy()
    {
        var rig = new Rig();
        Assert.False(rig.Page.ApplySelectedPresetCommand.CanExecute(null));
        Assert.Equal("Choose a preset first", rig.Page.ApplyTooltip);

        rig.Page.SelectedPreset = "Rider";

        Assert.True(rig.Page.ApplySelectedPresetCommand.CanExecute(null));
        Assert.Equal("Replace all your shortcuts with a preset", rig.Page.ApplyTooltip);
    }

    [Fact]
    public async Task ApplyPreset_WithoutAConfirmation_AppliesNothing()
    {
        var service = new SettingsService(new());
        var keys = new KeyBindingService(service);
        var page = new ShortcutsSettingsPage(new SettingsContext(service) { Keys = keys });

        await page.ApplyPresetAsync("VS Code");

        Assert.Empty(keys.Map.Overrides);
    }

    [Fact]
    public async Task ApplyPreset_UnknownName_Throws() =>
        await Assert.ThrowsAsync<ArgumentException>(() => new Rig().Page.ApplyPresetAsync("Emacs"));

    // ---- following the service ----

    [Fact]
    public void PageFollowsChangesFromElsewhere()
    {
        var rig = new Rig();
        // The view hears it through the row's chip collection (the section list stays the same instance, see below).
        var shown = 0;
        rig.Row("go.table").Gestures.CollectionChanged += (_, _) => shown++;

        rig.Keys.Add("go.table", G("Ctrl+Shift+J"));

        Assert.Equal(["Ctrl+T", "Ctrl+Shift+J"], rig.Chips("go.table"));
        Assert.True(rig.Row("go.table").IsCustomised);
        Assert.True(rig.Page.CanReset);
        Assert.True(shown > 0);

        rig.Service.Update(s => s with { KeyBindings = new KeyBindingSettings() });

        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
        Assert.False(rig.Page.CanReset);
    }

    [Fact]
    public void ADisposedPage_StopsFollowingTheService()
    {
        var rig = new Rig();

        rig.Page.Dispose();
        rig.Keys.Add("go.table", G("Ctrl+Shift+J"));

        Assert.Equal(["Ctrl+T"], rig.Chips("go.table"));
    }

    [Fact]
    public void ClosingTheSettingsDialog_DisposesThePages()
    {
        var rig = new Rig();
        var ctx = new SettingsContext(rig.Service) { Keys = rig.Keys };
        var vm = new SettingsViewModel(ctx, "shortcuts");
        var page = vm.Pages.OfType<ShortcutsSettingsPage>().Single();

        vm.Dispose();
        rig.Keys.Add("go.table", G("Ctrl+Shift+J"));

        Assert.Equal(["Ctrl+T"], page.Row("go.table")!.Gestures.Select(g => g.Text));
    }

    [Fact]
    public void WithoutAKeyBindingServiceInTheContext_ThePageStillFollowsTheContextSettings()
    {
        var service = new SettingsService(new());
        var page = new ShortcutsSettingsPage(new SettingsContext(service));

        service.Update(s => s with { KeyBindings = new KeyBindingSettings { Overrides = new() { ["go.table"] = [] } } });

        Assert.True(page.Row("go.table")!.IsUnassigned);
    }

    // ---- what the view binds ----

    [Fact]
    public async Task AKeyChange_KeepsTheListInstance_SoTheViewIsNotRebuilt()
    {
        var rig = new Rig();
        var before = rig.Page.VisibleSections;

        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));

        Assert.Same(before, rig.Page.VisibleSections);
    }

    [Fact]
    public async Task AssignCommand_AssignsTheGestureToItsRow()
    {
        var rig = new Rig();

        await rig.Row("go.table").AssignCommand.ExecuteAsync(G("Ctrl+Shift+J"));

        Assert.Equal(["Ctrl+T", "Ctrl+Shift+J"], rig.Chips("go.table"));
    }

    [Fact]
    public async Task ResetTooltip_SaysWhyItIsDisabled_AndWhatItDoes()
    {
        var rig = new Rig();
        Assert.Equal("Already the default", rig.Row("go.table").ResetTooltip);

        await rig.Page.AssignAsync("go.table", G("Ctrl+Shift+J"));

        Assert.Equal("Back to the default: Ctrl+T", rig.Row("go.table").ResetTooltip);
    }

    [Fact]
    public void AddTooltip_SaysAnother_OnlyWhenTheRowHasKeys()
    {
        var rig = new Rig();
        Assert.Equal("Add another shortcut", rig.Row("go.table").AddTooltip);

        rig.Page.RemoveGesture("go.table", G("Ctrl+T"));

        Assert.Equal("Add a shortcut", rig.Row("go.table").AddTooltip);
    }
}
