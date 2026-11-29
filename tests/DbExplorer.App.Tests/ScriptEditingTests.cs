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

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DbExplorer.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
