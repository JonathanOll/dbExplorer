using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests;

/// <summary>
/// The editing commands of the script editor sent as real keys: line moves, duplicates, deletes, block comments, next
/// occurrence, zoom, plus the right-click menu, the caret highlights and the hint of an empty editor.
/// </summary>
[Collection(GlobalSettingsCollection.Name)]
public class ScriptEditingTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();
    private readonly SettingsService _previous = SettingsService.Instance;

    public ScriptEditingTests() => SettingsService.Instance = new SettingsService(new AppSettings());

    public void Dispose()
    {
        SettingsService.Instance = _previous;
        _t.Dispose();
    }

    private async Task<(Window Window, TextEditor Editor, ScriptTabViewModel Tab, ScriptTabView View)> Open(string text)
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var tab = _t.Track(new ScriptTabViewModel(_t.Config, session, _t.Hooks, 1) { PersistDelay = TimeSpan.FromMilliseconds(40), Text = text });
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Pump();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        editor.CaretOffset = 0;
        Pump();
        return (window, editor, tab, view);
    }

    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    private const RawInputModifiers ShiftAlt = RawInputModifiers.Shift | RawInputModifiers.Alt;

    [AvaloniaFact]
    public async Task AltDown_MovesTheLine_AndOneUndoPutsItBack()
    {
        var (window, editor, _, _) = await Open("one\ntwo\nthree");

        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal("two\none\nthree", editor.Text);
        Assert.Equal(4, editor.CaretOffset);   // the caret moved with its line
        Press(window, PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal("one\ntwo\nthree", editor.Text);

        editor.Undo();
        Assert.Equal("two\none\nthree", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShiftAltDown_DuplicatesTheSelectedLines_AndKeepsThemSelected()
    {
        var (window, editor, _, _) = await Open("a\nb\nc");
        editor.Select(0, 3);   // "a\nb"

        Press(window, PhysicalKey.ArrowDown, ShiftAlt);

        Assert.Equal("a\nb\na\nb\nc", editor.Text);
        Assert.Equal("a\nb", editor.SelectedText);
        Assert.Equal(4, editor.SelectionStart);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlD_DeletesTheLine_InOneUndoStep()
    {
        var (window, editor, _, _) = await Open("one\ntwo\nthree");
        editor.CaretOffset = 5;

        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal("one\nthree", editor.Text);

        editor.Undo();
        Assert.Equal("one\ntwo\nthree", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShiftAltA_TogglesABlockComment()
    {
        var (window, editor, _, _) = await Open("select a from t");
        editor.Select(7, 1);

        Press(window, PhysicalKey.A, ShiftAlt);
        Assert.Equal("select /* a */ from t", editor.Text);
        Press(window, PhysicalKey.A, ShiftAlt);
        Assert.Equal("select a from t", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlF3_SelectsTheWord_ThenItsNextOccurrence()
    {
        var (window, editor, _, _) = await Open("select id from t where id = 1");
        editor.CaretOffset = 8;

        Press(window, PhysicalKey.F3, RawInputModifiers.Control);
        Assert.Equal((7, 2), (editor.SelectionStart, editor.SelectionLength));
        Press(window, PhysicalKey.F3, RawInputModifiers.Control);
        Assert.Equal((23, 2), (editor.SelectionStart, editor.SelectionLength));
        Press(window, PhysicalKey.F3, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal((7, 2), (editor.SelectionStart, editor.SelectionLength));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tab_IndentsTheSelectedLines_AndShiftTabOutdentsThem()
    {
        var (window, editor, _, _) = await Open("a\nb\nc");
        editor.Select(0, 3);

        Press(window, PhysicalKey.Tab, RawInputModifiers.None);
        Assert.Equal("\ta\n\tb\nc", editor.Text);   // AvaloniaEdit's own indent: a tab, as the editor keeps tabs
        Press(window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("a\nb\nc", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlPlusMinusAndZero_ZoomTheEditorFont_WithinTheLimits()
    {
        var (window, _, _, _) = await Open("select 1");

        Press(window, PhysicalKey.Equal, RawInputModifiers.Control);
        Assert.Equal(14, SettingsService.Instance.Current.Editor.FontSize);
        Press(window, PhysicalKey.Minus, RawInputModifiers.Control);
        Press(window, PhysicalKey.Minus, RawInputModifiers.Control);
        Assert.Equal(12, SettingsService.Instance.Current.Editor.FontSize);
        Press(window, PhysicalKey.Digit0, RawInputModifiers.Control);
        Assert.Equal(13, SettingsService.Instance.Current.Editor.FontSize);
        window.Close();
    }

    [Fact]
    public void Zoom_IsClampedToTheSettingsRange()
    {
        Assert.Equal(EditorSettings.MaxFontSize, EditorZoom.Step(24, 1));
        Assert.Equal(EditorSettings.MinFontSize, EditorZoom.Step(10, -1));
        Assert.Equal(15, EditorZoom.Step(14.4, 1));
    }

    [AvaloniaFact]
    public async Task TheCaretOnABracket_HighlightsItsPartner_AndAWordItsOccurrences()
    {
        var (window, editor, _, view) = await Open("select count(id) from t where id > 0");
        var highlights = view.GetType().GetField("_highlights", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(view) as CaretHighlights;

        editor.CaretOffset = 12;   // before "("
        Pump();
        Assert.Equal([(12, 13), (15, 16)], highlights!.Brackets.Spans);

        editor.CaretOffset = 14;   // in "id"
        Pump();
        Assert.Empty(highlights.Brackets.Spans);
        await Task.Delay(400);     // the occurrences wait for the pause
        Pump();
        Assert.Equal([(13, 15), (30, 32)], highlights.Occurrences.Spans);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheContextMenu_HasTheCommands_WithTheirShortcuts()
    {
        var (window, editor, _, _) = await Open("select 1");
        var menu = Assert.IsType<ContextMenu>(editor.ContextMenu);
        var items = menu.Items.OfType<MenuItem>().ToDictionary(i => (string)i.Header!, i => i.InputGesture?.ToString());

        Assert.Equal("Ctrl+Return", items["Run statement"]);   // shown as "Ctrl+Enter" by a style
        Assert.Equal("F5", items["Run all"]);
        Assert.Equal("Ctrl+L", items["Explain plan"]);
        Assert.Equal("Ctrl+Shift+F", items["Format SQL"]);
        Assert.Equal("Ctrl+OemQuestion", items["Toggle line comment"]);   // shown as "Ctrl+/" by a style
        Assert.Equal("Shift+Alt+A", items["Toggle block comment"]);
        Assert.Contains("Cut", items.Keys);
        Assert.Contains("Copy", items.Keys);
        Assert.Contains("Paste", items.Keys);
        Assert.Contains("Select all", items.Keys);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheEmptyEditor_ShowsItsHint_AndTypingHidesIt()
    {
        var (window, editor, _, view) = await Open("");
        var hint = view.FindControl<StackPanel>("EditorHint")!;
        Assert.True(hint.IsVisible);
        Assert.DoesNotContain(hint.GetVisualDescendants().OfType<TextBlock>(), t => t.Text is "Ctrl+Enter" or "F5");   // the results already show them

        editor.Document.Insert(0, "s");
        Pump();
        Assert.False(hint.IsVisible);
        window.Close();
    }

    [Theory]
    [InlineData(Key.Up, KeyModifiers.Alt, ScriptKeyAction.MoveLinesUp)]
    [InlineData(Key.Down, KeyModifiers.Alt, ScriptKeyAction.MoveLinesDown)]
    [InlineData(Key.Up, KeyModifiers.Alt | KeyModifiers.Shift, ScriptKeyAction.DuplicateLinesUp)]
    [InlineData(Key.Down, KeyModifiers.Alt | KeyModifiers.Shift, ScriptKeyAction.DuplicateLinesDown)]
    [InlineData(Key.A, KeyModifiers.Alt | KeyModifiers.Shift, ScriptKeyAction.ToggleBlockComment)]
    [InlineData(Key.D, KeyModifiers.Control, ScriptKeyAction.DeleteLines)]
    [InlineData(Key.F3, KeyModifiers.Control, ScriptKeyAction.SelectNextOccurrence)]
    [InlineData(Key.F3, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.SelectPreviousOccurrence)]
    [InlineData(Key.OemPlus, KeyModifiers.Control, ScriptKeyAction.ZoomIn)]
    [InlineData(Key.Add, KeyModifiers.Control, ScriptKeyAction.ZoomIn)]
    [InlineData(Key.OemMinus, KeyModifiers.Control, ScriptKeyAction.ZoomOut)]
    [InlineData(Key.D0, KeyModifiers.Control, ScriptKeyAction.ZoomReset)]
    public void TheNewKeys_Resolve(Key key, KeyModifiers modifiers, ScriptKeyAction action)
    {
        Assert.Equal(action, ScriptTabKeys.Resolve(key, modifiers));
        Assert.True(ScriptTabKeys.IsEditorCommand(action));
    }

    [Theory]
    [InlineData("Shift+Alt+A")]
    [InlineData("Ctrl+D")]
    [InlineData("Alt+Up")]
    [InlineData("Shift+Alt+Down")]
    [InlineData("Ctrl+F3")]
    [InlineData("Ctrl+=")]
    [InlineData("Ctrl+0")]
    public void TheNewKeys_AreInTheThreeHelpLists(string keys)
    {
        Assert.Contains(ScriptTabKeys.Shortcuts, s => s.Keys.Contains(keys, StringComparison.Ordinal));
        Assert.Contains(ShortcutCatalog.Sections.Single(s => s.Title == "Script").Items, s => s.Keys.Contains(keys, StringComparison.Ordinal));
        Assert.Contains($"`{keys}`", File.ReadAllText(Path.Combine(RepoRoot(), "docs", "shortcuts.md")));
    }

    // ---- the key bindings (rebindable shortcuts) ----

    // A service over a throw-away settings object: the pure resolver tests touch no global state.
    private static KeyBindingService NewBindings() => new(new SettingsService(new AppSettings()));

    private static void Rebind(KeyBindingService bindings, string id, string from, string? to)
    {
        bindings.Remove(id, Gesture.Parse(from));
        if (to is not null) bindings.Add(id, Gesture.Parse(to));
    }

    [Fact]
    public void ScriptTabKeys_Rebound_ResolvesTheNewGesture_AndNotTheOld()
    {
        var bindings = NewBindings();
        Rebind(bindings, "script.format", "Ctrl+Shift+F", "Shift+Alt+F");

        Assert.Equal(ScriptKeyAction.FormatSql, ScriptTabKeys.Resolve(bindings, Key.F, KeyModifiers.Shift | KeyModifiers.Alt));
        Assert.Equal(ScriptKeyAction.None, ScriptTabKeys.Resolve(bindings, Key.F, KeyModifiers.Control | KeyModifiers.Shift));
        // The global bindings are not those of this service.
        Assert.Equal(ScriptKeyAction.FormatSql, ScriptTabKeys.Resolve(Key.F, KeyModifiers.Control | KeyModifiers.Shift));
    }

    // Every chord of the old literal switch (before the key bindings), copied as it was.
    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, ScriptKeyAction.RunStatement)]
    [InlineData(Key.Enter, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.RunStatementOnGroup)]
    [InlineData(Key.F5, KeyModifiers.None, ScriptKeyAction.RunScript)]
    [InlineData(Key.F5, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.RunScriptOnGroup)]
    [InlineData(Key.S, KeyModifiers.Control, ScriptKeyAction.Save)]
    [InlineData(Key.Cancel, KeyModifiers.Control, ScriptKeyAction.Cancel)]
    [InlineData(Key.Pause, KeyModifiers.Control, ScriptKeyAction.Cancel)]
    [InlineData(Key.Escape, KeyModifiers.None, ScriptKeyAction.CancelIfBusy)]
    [InlineData(Key.OemQuestion, KeyModifiers.Control, ScriptKeyAction.ToggleComment)]
    [InlineData(Key.Divide, KeyModifiers.Control, ScriptKeyAction.ToggleComment)]
    [InlineData(Key.F6, KeyModifiers.None, ScriptKeyAction.SwitchPane)]
    [InlineData(Key.Space, KeyModifiers.Control, ScriptKeyAction.Complete)]
    [InlineData(Key.L, KeyModifiers.Control, ScriptKeyAction.EstimatedPlan)]
    [InlineData(Key.M, KeyModifiers.Control, ScriptKeyAction.ToggleActualPlan)]
    [InlineData(Key.F, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.FormatSql)]
    [InlineData(Key.K, KeyModifiers.Control, ScriptKeyAction.StartChord)]
    [InlineData(Key.A, KeyModifiers.Shift | KeyModifiers.Alt, ScriptKeyAction.ToggleBlockComment)]
    [InlineData(Key.Down, KeyModifiers.Shift | KeyModifiers.Alt, ScriptKeyAction.DuplicateLinesDown)]
    [InlineData(Key.Up, KeyModifiers.Shift | KeyModifiers.Alt, ScriptKeyAction.DuplicateLinesUp)]
    [InlineData(Key.Up, KeyModifiers.Alt, ScriptKeyAction.MoveLinesUp)]
    [InlineData(Key.Down, KeyModifiers.Alt, ScriptKeyAction.MoveLinesDown)]
    [InlineData(Key.D, KeyModifiers.Control, ScriptKeyAction.DeleteLines)]
    [InlineData(Key.F3, KeyModifiers.Control, ScriptKeyAction.SelectNextOccurrence)]
    [InlineData(Key.F3, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.SelectPreviousOccurrence)]
    [InlineData(Key.L, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.SelectAllOccurrences)]
    [InlineData(Key.Up, KeyModifiers.Control | KeyModifiers.Alt, ScriptKeyAction.AddCursorAbove)]
    [InlineData(Key.Down, KeyModifiers.Control | KeyModifiers.Alt, ScriptKeyAction.AddCursorBelow)]
    [InlineData(Key.I, KeyModifiers.Shift | KeyModifiers.Alt, ScriptKeyAction.CursorsAtLineEnds)]
    [InlineData(Key.F12, KeyModifiers.None, ScriptKeyAction.GoToDefinition)]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.Fold)]
    [InlineData(Key.Subtract, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.Fold)]
    [InlineData(Key.OemCloseBrackets, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.Unfold)]
    [InlineData(Key.Add, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.Unfold)]
    [InlineData(Key.OemPlus, KeyModifiers.Control, ScriptKeyAction.ZoomIn)]
    [InlineData(Key.Add, KeyModifiers.Control, ScriptKeyAction.ZoomIn)]
    [InlineData(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.ZoomIn)]
    [InlineData(Key.OemMinus, KeyModifiers.Control, ScriptKeyAction.ZoomOut)]
    [InlineData(Key.Subtract, KeyModifiers.Control, ScriptKeyAction.ZoomOut)]
    [InlineData(Key.D0, KeyModifiers.Control, ScriptKeyAction.ZoomReset)]
    [InlineData(Key.NumPad0, KeyModifiers.Control, ScriptKeyAction.ZoomReset)]
    [InlineData(Key.D0, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.ZoomReset)]
    // Keys the old switch left alone stay free (the result tab keys are read by ResultTabIndex, not here).
    [InlineData(Key.F, KeyModifiers.Control, ScriptKeyAction.None)]
    [InlineData(Key.Enter, KeyModifiers.Control | KeyModifiers.Alt, ScriptKeyAction.None)]
    [InlineData(Key.D1, KeyModifiers.Control, ScriptKeyAction.None)]
    [InlineData(Key.Escape, KeyModifiers.Shift, ScriptKeyAction.None)]
    public void ScriptTabKeys_EveryDefaultStillResolves(Key key, KeyModifiers modifiers, ScriptKeyAction action)
    {
        Assert.Equal(action, ScriptTabKeys.Resolve(key, modifiers));
        Assert.Equal(action, ScriptTabKeys.Resolve(NewBindings(), key, modifiers));
    }

    [Fact]
    public void ResultTabIndex_UsesTheBindings_AndKeepsShiftAndNumpadForms()
    {
        var bindings = NewBindings();
        Assert.Equal(2, ScriptTabKeys.ResultTabIndex(bindings, Key.D3, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(2, ScriptTabKeys.ResultTabIndex(bindings, Key.NumPad3, KeyModifiers.Control));
        Assert.Null(ScriptTabKeys.ResultTabIndex(bindings, Key.D0, KeyModifiers.Control));

        Rebind(bindings, "script.result-tab-3", "Ctrl+D3", "Ctrl+F9");

        Assert.Equal(2, ScriptTabKeys.ResultTabIndex(bindings, Key.F9, KeyModifiers.Control));
        Assert.Null(ScriptTabKeys.ResultTabIndex(bindings, Key.D3, KeyModifiers.Control));
        Assert.Equal(2, ScriptTabKeys.ResultTabIndex(bindings, Key.NumPad3, KeyModifiers.Control));   // its other gestures stay
        Assert.Equal(3, ScriptTabKeys.ResultTabIndex(bindings, Key.D4, KeyModifiers.Control));

        // The live bindings drive the old signature.
        Rebind(KeyBindingService.Current, "script.result-tab-3", "Ctrl+D3", "Ctrl+F9");
        Assert.Equal(2, ScriptTabKeys.ResultTabIndex(Key.F9, KeyModifiers.Control));
        Assert.Null(ScriptTabKeys.ResultTabIndex(Key.D3, KeyModifiers.Control));
    }

    [Fact]
    public void ResolveChord_IsNotAffectedByOverrides_Resolver()
    {
        // The chords are fixed: moving or freeing the commands they share an action with does not touch them.
        var bindings = KeyBindingService.Current;
        Rebind(bindings, "script.format", "Ctrl+Shift+F", "Shift+Alt+F");
        Rebind(bindings, "script.delete-lines", "Ctrl+D", null);
        bindings.Remove("script.fold", Gesture.Parse("Ctrl+Shift+OemOpenBrackets"));

        Assert.Equal(ScriptKeyAction.FormatSql, ScriptTabKeys.ResolveChord(Key.D, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.CommentLines, ScriptTabKeys.ResolveChord(Key.C, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.UncommentLines, ScriptTabKeys.ResolveChord(Key.U, KeyModifiers.None));
        Assert.Equal(ScriptKeyAction.ToggleFold, ScriptTabKeys.ResolveChord(Key.L, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.FoldAll, ScriptTabKeys.ResolveChord(Key.D0, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.UnfoldAll, ScriptTabKeys.ResolveChord(Key.J, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.StartChord, ScriptTabKeys.Resolve(Key.K, KeyModifiers.Control));
    }

    [AvaloniaFact]
    public async Task ResolveChord_IsNotAffectedByOverrides()
    {
        // Format moved off Ctrl+Shift+F and Ctrl+D freed (AvaloniaEdit's own Ctrl+D gone): Ctrl+K, Ctrl+D still formats.
        Rebind(KeyBindingService.Current, "script.format", "Ctrl+Shift+F", "Shift+Alt+F");
        Rebind(KeyBindingService.Current, "script.delete-lines", "Ctrl+D", null);
        var (window, editor, _, _) = await Open("select a,b from t where x=1;\nselect 2;\nselect 3");

        Press(window, PhysicalKey.K, RawInputModifiers.Control);
        Press(window, PhysicalKey.D, RawInputModifiers.Control);

        Assert.Equal("SELECT\n    a,\n    b\nFROM t\nWHERE x = 1;\n\nSELECT 2;\nSELECT 3", editor.Text);
        window.Close();
    }

    [Fact]
    public void ZoomKeys_Fixed_IsUnchanged_WhateverTheBindings()
    {
        // The plan and the diagram zoom with fixed keys: moving the editor's zoom (in the live bindings) does not move theirs.
        var bindings = KeyBindingService.Current;
        Rebind(bindings, "script.zoom-in", "Ctrl+OemPlus", "Alt+OemPlus");
        Rebind(bindings, "script.zoom-out", "Ctrl+OemMinus", null);
        Rebind(bindings, "script.zoom-reset", "Ctrl+D0", null);

        Assert.Equal(ZoomKey.In, ZoomKeys.Resolve(Key.OemPlus, KeyModifiers.Control));
        Assert.Equal(ZoomKey.None, ZoomKeys.Resolve(Key.OemPlus, KeyModifiers.Alt));
        Assert.Equal(ZoomKey.Out, ZoomKeys.Resolve(Key.OemMinus, KeyModifiers.Control));
        Assert.Equal(ZoomKey.Reset, ZoomKeys.Resolve(Key.D0, KeyModifiers.Control));

        // The editor's resolver follows them.
        Assert.Equal(ZoomKey.In, ZoomKeys.Resolve(bindings, Key.OemPlus, KeyModifiers.Alt));
        Assert.Equal(ZoomKey.None, ZoomKeys.Resolve(bindings, Key.OemPlus, KeyModifiers.Control));
        Assert.Equal(ZoomKey.None, ZoomKeys.Resolve(bindings, Key.OemMinus, KeyModifiers.Control));
        Assert.Equal(ZoomKey.Out, ZoomKeys.Resolve(bindings, Key.Subtract, KeyModifiers.Control));
        Assert.Equal(ZoomKey.None, ZoomKeys.Resolve(bindings, Key.D0, KeyModifiers.Control));
        Assert.Equal(ZoomKey.Reset, ZoomKeys.Resolve(bindings, Key.NumPad0, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.ZoomIn, ScriptTabKeys.Resolve(Key.OemPlus, KeyModifiers.Alt));
        Assert.Equal(ScriptKeyAction.None, ScriptTabKeys.Resolve(Key.OemPlus, KeyModifiers.Control));
    }

    [AvaloniaFact]
    public async Task Zoom_Editor_FollowsTheBindings()
    {
        Rebind(KeyBindingService.Current, "script.zoom-in", "Ctrl+OemPlus", "Alt+OemPlus");
        var (window, _, _, _) = await Open("select 1");

        Press(window, PhysicalKey.Equal, RawInputModifiers.Alt);
        Assert.Equal(14, SettingsService.Instance.Current.Editor.FontSize);
        Press(window, PhysicalKey.Equal, RawInputModifiers.Control);
        Assert.Equal(14, SettingsService.Instance.Current.Editor.FontSize);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteLines_Unassigned_CtrlD_DoesNothingInTheEditor()
    {
        Rebind(KeyBindingService.Current, "script.delete-lines", "Ctrl+D", null);
        var (window, editor, _, _) = await Open("one\ntwo\nthree");
        editor.CaretOffset = 5;

        Press(window, PhysicalKey.D, RawInputModifiers.Control);

        Assert.Equal("one\ntwo\nthree", editor.Text);   // neither the command nor AvaloniaEdit's own Ctrl+D
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteLines_Moved_OldKeyDoesNothing_NewKeyDeletes()
    {
        var (window, editor, _, _) = await Open("one\ntwo\nthree");
        // Moved while the editor is open: the change reaches it.
        Rebind(KeyBindingService.Current, "script.delete-lines", "Ctrl+D", "Ctrl+Shift+D");
        editor.CaretOffset = 5;

        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal("one\ntwo\nthree", editor.Text);
        Press(window, PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal("one\nthree", editor.Text);

        // Back to the default: Ctrl+D deletes again.
        KeyBindingService.Current.Reset("script.delete-lines");
        editor.CaretOffset = 0;
        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal("three", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DuplicateLines_Unbound_ShiftAltDown_IsTheEditorsBoxSelection()
    {
        // AvaloniaEdit's own Shift+Alt+Down extends a box selection: once the command leaves the key, the editor keeps it.
        Rebind(KeyBindingService.Current, "script.duplicate-down", "Shift+Alt+Down", null);
        var (window, editor, _, _) = await Open("ab\ncd\nef");
        editor.CaretOffset = 1;

        Press(window, PhysicalKey.ArrowDown, ShiftAlt);

        Assert.Equal("ab\ncd\nef", editor.Text);
        Assert.IsType<AvaloniaEdit.Editing.RectangleSelection>(editor.TextArea.Selection);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Run_Unbound_CtrlEnter_DoesNotRun()
    {
        Rebind(KeyBindingService.Current, "script.run-statement", "Ctrl+Enter", null);
        var (window, editor, tab, _) = await Open("select 1");
        editor.CaretOffset = 8;

        Press(window, PhysicalKey.Enter, RawInputModifiers.Control);
        await Task.Delay(200);
        Pump();

        Assert.Empty(tab.Results);
        Assert.False(tab.IsBusy);
        Assert.Equal("select 1", editor.Text);   // AvaloniaEdit binds Enter and Shift+Enter only: a freed Ctrl+Enter types nothing

        // The harness does see a run: F5 is still bound.
        Press(window, PhysicalKey.F5, RawInputModifiers.None);
        for (var i = 0; i < 100 && tab.Results.Count == 0; i++)
        {
            await Task.Delay(20);
            Pump();
        }
        Assert.NotEmpty(tab.Results);
        window.Close();
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DbExplorer.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
