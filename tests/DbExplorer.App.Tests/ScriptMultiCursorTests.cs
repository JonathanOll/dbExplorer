using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>Several cursors in the script editor, driven by real keys: adding them, typing at all of them, Esc, undo, the clipboard.</summary>
[Collection(GlobalSettingsCollection.Name)]
public class ScriptMultiCursorTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();
    private readonly SettingsService _previous = SettingsService.Instance;

    public ScriptMultiCursorTests() => SettingsService.Instance = new SettingsService(new AppSettings());

    public void Dispose()
    {
        SettingsService.Instance = _previous;
        _t.Dispose();
    }

    private async Task<(Window Window, TextEditor Editor, ScriptTabView View)> Open(string text, int caret = 0)
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var tab = _t.Track(new ScriptTabViewModel(_t.Config, session, _t.Hooks, 1) { PersistDelay = TimeSpan.FromMilliseconds(40), Text = text });
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Pump();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        editor.CaretOffset = caret;
        Pump();
        return (window, editor, view);
    }

    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    private static void Type(Window window, string text)
    {
        foreach (var c in text)
        {
            window.KeyTextInput(c.ToString());
            Pump();
        }
    }

    private const RawInputModifiers CtrlAlt = RawInputModifiers.Control | RawInputModifiers.Alt;

    [AvaloniaFact]
    public async Task CtrlAltDown_ThenTyping_EditsBothLines()
    {
        var (window, editor, view) = await Open("select 1\nselect 2\nselect 3", caret: 6);

        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Assert.Equal(2, view.Cursors?.Count);
        Type(window, " x");
        Assert.Equal("select x 1\nselect x 2\nselect 3", editor.Text);
        Assert.Equal(19, editor.CaretOffset);   // the primary is the cursor added last

        Press(window, PhysicalKey.Backspace);
        Assert.Equal("select  1\nselect  2\nselect 3", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlF3_ThreeTimes_ThenTyping_RenamesTheThreeOccurrences()
    {
        var (window, editor, view) = await Open("select o.id, o.total from orders o where o.id > 0", caret: 7);

        Press(window, PhysicalKey.F3, RawInputModifiers.Control);   // the word "o"
        Press(window, PhysicalKey.F3, RawInputModifiers.Control);
        Press(window, PhysicalKey.F3, RawInputModifiers.Control);
        Assert.Equal(3, view.Cursors?.Count);
        Assert.Equal("3 selections", view.FindControl<TextBlock>("CursorBadgeText")!.Text);
        Assert.True(view.FindControl<StackPanel>("CursorBadge")!.IsVisible);

        Type(window, "ord");
        Assert.Equal("select ord.id, ord.total from orders ord where o.id > 0", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlShiftL_SelectsEveryOccurrence_AndIsInTheEditorMenu()
    {
        var (window, editor, view) = await Open("select a.x from t a join u b on a.y = b.y", caret: 7);
        Press(window, PhysicalKey.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(3, view.Cursors?.Count);
        Type(window, "t1");
        Assert.Equal("select t1.x from t t1 join u b on t1.y = b.y", editor.Text);
        Assert.NotNull(view.FindControl<MenuItem>("MenuSelectOccurrences"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Esc_GoesBackToTheLastCursor()
    {
        var (window, editor, view) = await Open("a\nb\nc");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Assert.Equal(3, view.Cursors?.Count);

        Press(window, PhysicalKey.Escape);
        Assert.Null(view.Cursors);
        Assert.False(view.FindControl<StackPanel>("CursorBadge")!.IsVisible);
        Type(window, "x");
        Assert.Equal("a\nb\nxc", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlZ_UndoesTheEditAtEveryCursor_AndBringsTheCursorsBack()
    {
        var (window, editor, view) = await Open("ab\nab");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Type(window, "xyz");
        Assert.Equal("xyzab\nxyzab", editor.Text);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);   // the word typed is one step
        Assert.Equal("ab\nab", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        Type(window, "-");
        Assert.Equal("-ab\n-ab", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ArrowsMoveEveryCursor_ShiftExtendsEach_AndAClickGoesBackToOne()
    {
        var (window, editor, view) = await Open("abc\nabc");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.End, RawInputModifiers.Shift);
        Assert.Equal([new TextSelection(0, 3), new TextSelection(4, 7)], view.Cursors!.Items.ToArray());
        Type(window, "z");
        Assert.Equal("z\nz", editor.Text);

        editor.CaretOffset = 0;   // what a click does
        Pump();
        Assert.Null(view.Cursors);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AltClick_AddsACursor_AndRemovesIt()
    {
        var (_, editor, view) = await Open("select a, b", caret: 7);
        view.ToggleCursorAt(10);
        Assert.Equal([7, 10], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        view.ToggleCursorAt(10);
        Assert.Null(view.Cursors);
        Assert.Equal(7, editor.CaretOffset);
    }

    private static Avalonia.Point PointOf(Window window, TextEditor editor, int line, int column)
    {
        var view = editor.TextArea.TextView;
        var p = view.GetVisualPosition(new AvaloniaEdit.TextViewPosition(line, column), AvaloniaEdit.Rendering.VisualYPosition.LineMiddle) - view.ScrollOffset;
        return view.TranslatePoint(p, window)!.Value;
    }

    [AvaloniaFact]
    public async Task AltClickWithTheMouse_AddsACursor_AndAltDrag_MakesOnePerLine()
    {
        var (window, editor, view) = await Open("select a\nselect b\nselect c", caret: 0);
        var at = PointOf(window, editor, 2, 8);
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.Alt);
        window.MouseUp(at, MouseButton.Left, RawInputModifiers.Alt);
        Pump();
        Assert.Equal([0, 16], view.Cursors!.Items.Select(s => s.Caret).ToArray());

        var from = PointOf(window, editor, 1, 8);
        var to = PointOf(window, editor, 3, 8);
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.Alt);
        window.MouseMove(to, RawInputModifiers.Alt | RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.Alt);
        Pump();
        Assert.Equal(3, view.Cursors?.Count);
        Type(window, "_");
        Assert.Equal("select _a\nselect _b\nselect _c", editor.Text);

        var plain = PointOf(window, editor, 1, 1);
        window.MouseDown(plain, MouseButton.Left);
        window.MouseUp(plain, MouseButton.Left);
        Pump();
        Assert.Null(view.Cursors);
        window.Close();
    }

    private static void MiddleClick(Window window, Avalonia.Point at)
    {
        window.MouseDown(at, MouseButton.Middle);
        window.MouseUp(at, MouseButton.Middle);
        Pump();
    }

    private static void MiddleDrag(Window window, Avalonia.Point from, Avalonia.Point to)
    {
        window.MouseDown(from, MouseButton.Middle);
        window.MouseMove(from + (to - from) / 2, RawInputModifiers.MiddleMouseButton);
        window.MouseMove(to, RawInputModifiers.MiddleMouseButton);
        window.MouseUp(to, MouseButton.Middle);
        Pump();
    }

    [AvaloniaFact]
    public async Task MiddleClick_AddsACursor_AndRemovesIt()
    {
        var (window, editor, view) = await Open("select a\nselect b\nselect c", caret: 0);
        var at = PointOf(window, editor, 2, 8);
        MiddleClick(window, at);
        Assert.Equal([0, 16], view.Cursors!.Items.Select(s => s.Caret).ToArray());

        MiddleClick(window, at);
        Assert.Null(view.Cursors);
        Assert.Equal(0, editor.CaretOffset);
        window.Close();
    }

    [AvaloniaFact]
    public async Task MiddleDrag_MakesOneCursorPerLine_AndALeftClickGoesBackToOne()
    {
        var (window, editor, view) = await Open("select a\nselect b\nselect c", caret: 0);
        MiddleDrag(window, PointOf(window, editor, 1, 8), PointOf(window, editor, 3, 8));
        Assert.Equal([7, 16, 25], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        Type(window, "_");
        Assert.Equal("select _a\nselect _b\nselect _c", editor.Text);

        var plain = PointOf(window, editor, 1, 1);
        window.MouseDown(plain, MouseButton.Left);
        window.MouseUp(plain, MouseButton.Left);
        Pump();
        Assert.Null(view.Cursors);
        Assert.Equal(0, editor.CaretOffset);
        window.Close();
    }

    [AvaloniaFact]
    public async Task MiddleDrag_PastTheEndOfAShorterLine_PutsACursorAtItsEnd()
    {
        var (window, editor, view) = await Open("select abc\nselect a\nselect abc", caret: 0);
        MiddleDrag(window, PointOf(window, editor, 1, 11), PointOf(window, editor, 3, 11));
        Assert.Equal([10, 19, 30], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task MiddleClick_OnTheMargin_DoesNothing()
    {
        var (window, editor, view) = await Open("select a\nselect b", caret: 3);
        var line = PointOf(window, editor, 2, 1);
        var textView = editor.TextArea.TextView;
        var margin = new Avalonia.Point(textView.TranslatePoint(new Avalonia.Point(-4, 0), window)!.Value.X, line.Y);
        MiddleClick(window, margin);
        Assert.Null(view.Cursors);
        Assert.Equal(3, editor.CaretOffset);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShiftAltI_PutsACursorAtTheEndOfEverySelectedLine()
    {
        var (window, editor, view) = await Open("a\nbb\nccc");
        editor.SelectAll();
        Pump();
        Press(window, PhysicalKey.I, RawInputModifiers.Shift | RawInputModifiers.Alt);
        Assert.Equal(3, view.Cursors?.Count);
        Type(window, ",");
        Assert.Equal("a,\nbb,\nccc,", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AutoPairs_WorkAtEveryCursor()
    {
        var (window, editor, _) = await Open("a \nb ", caret: 2);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Type(window, "(x)");
        Assert.Equal("a (x)\nb (x)", editor.Text);   // the typed ")" stepped over the added one
        Press(window, PhysicalKey.Backspace);
        Press(window, PhysicalKey.Backspace);
        Press(window, PhysicalKey.Backspace);
        Assert.Equal("a \nb ", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CopyThenPaste_GivesEachCursorItsOwnText()
    {
        var (window, editor, view) = await Open("id\nname\n\n");
        editor.SelectAll();
        Pump();
        Press(window, PhysicalKey.I, RawInputModifiers.Shift | RawInputModifiers.Alt);   // carets at the end of the 3 lines
        await window.Clipboard!.SetTextAsync("1\n2\n3");
        Press(window, PhysicalKey.V, RawInputModifiers.Control);
        for (var i = 0; i < 10 && editor.Text == "id\nname\n\n"; i++)
        {
            await Task.Delay(10);
            Pump();
        }
        Assert.Equal("id1\nname2\n3\n", editor.Text);

        Press(window, PhysicalKey.Home, RawInputModifiers.Shift);
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        Pump();
        Assert.Equal("id1\nname2\n3", await window.Clipboard!.TryGetTextAsync());
        Assert.Equal(3, view.Cursors?.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CompletionStaysClosed_WhenTheCursorsTypedDifferentWords()
    {
        var (window, _, view) = await Open("select ab\nselect cd", caret: 9);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.Space, RawInputModifiers.Control);
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Completion_WhenEveryCursorTypedTheSameWord_InsertsTheItemAtEachOfThem()
    {
        var (window, editor, view) = await Open("select 1 \nselect 2 ", caret: 9);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Type(window, "fr");
        Assert.NotNull(view.OpenCompletion);
        Assert.Equal(2, view.Cursors?.Count);

        Press(window, PhysicalKey.Enter);
        var lines = editor.Text.Split('\n');
        Assert.Equal(lines[0][9..], lines[1][9..]);
        Assert.StartsWith("from", lines[0][9..], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, view.Cursors?.Count);
        Assert.Equal(editor.Text.Length, editor.CaretOffset);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);   // the insertion is one step
        Assert.Equal("select 1 fr\nselect 2 fr", editor.Text);
        window.Close();
    }

    // ---- undo and redo ----

    [AvaloniaFact]
    public async Task Redo_BringsTheTextAndTheCursorsBack_WithCtrlYAndCtrlShiftZ()
    {
        var (window, editor, view) = await Open("ab\nab");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Type(window, "x");
        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("ab\nab", editor.Text);

        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal("xab\nxab", editor.Text);
        Assert.Equal([1, 5], view.Cursors!.Items.Select(s => s.Caret).ToArray());

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Press(window, PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal("xab\nxab", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        Type(window, "-");
        Assert.Equal("x-ab\nx-ab", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task UndoAndRedo_AcrossAOneCursorEdit_KeepTheCursorsOfTheMultiCursorEdit()
    {
        var (window, editor, view) = await Open("ab\nab");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Type(window, "x");
        Press(window, PhysicalKey.Escape);
        Press(window, PhysicalKey.End);
        Type(window, "!");
        Assert.Equal("xab\nxab!", editor.Text);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);   // the one-cursor edit
        Assert.Equal("xab\nxab", editor.Text);
        Assert.Null(view.Cursors);
        Press(window, PhysicalKey.Z, RawInputModifiers.Control);   // the multi-cursor edit: its cursors come back
        Assert.Equal("ab\nab", editor.Text);
        Assert.Equal([0, 3], view.Cursors!.Items.Select(s => s.Caret).ToArray());

        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal("xab\nxab", editor.Text);
        Assert.Equal([1, 5], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal("xab\nxab!", editor.Text);
        Assert.Null(view.Cursors);
        window.Close();
    }

    // ---- the line commands at every cursor ----

    // Cursors on lines 1 and 3 of five ("a" to "e"), the second added last.
    private async Task<(Window Window, TextEditor Editor, ScriptTabView View)> OnLinesOneAndThree()
    {
        var opened = await Open("a\nb\nc\nd\ne");
        opened.View.ToggleCursorAt(4);
        Assert.Equal(2, opened.View.Cursors?.Count);
        return opened;
    }

    [AvaloniaFact]
    public async Task AltDown_MovesTheLineOfEveryCursor_OneUndoStep()
    {
        var (window, editor, view) = await OnLinesOneAndThree();
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal("b\na\nd\nc\ne", editor.Text);
        Assert.Equal([2, 6], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        Press(window, PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal("a\nb\nc\nd\ne", editor.Text);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal("b\na\nd\nc\ne", editor.Text);
        Assert.Equal([2, 6], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task AltDown_CursorsOnLinesThatFollowEachOther_MoveAsOneBlock()
    {
        var (window, editor, view) = await Open("a\nb\nc");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal("c\na\nb", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShiftAltDown_DuplicatesTheLineOfEveryCursor()
    {
        var (window, editor, view) = await OnLinesOneAndThree();
        Press(window, PhysicalKey.ArrowDown, RawInputModifiers.Shift | RawInputModifiers.Alt);
        Assert.Equal("a\na\nb\nc\nc\nd\ne", editor.Text);
        Assert.Equal([2, 8], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlD_DeletesTheLineOfEveryCursor()
    {
        var (window, editor, view) = await OnLinesOneAndThree();
        Press(window, PhysicalKey.D, RawInputModifiers.Control);
        Assert.Equal("b\nd\ne", editor.Text);
        Assert.Equal([0, 2], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlSlash_CommentsTheLineOfEveryCursor_AndShiftAltA_WrapsEach()
    {
        var (window, editor, view) = await OnLinesOneAndThree();
        Press(window, PhysicalKey.Slash, RawInputModifiers.Control);
        Assert.Equal("-- a\nb\n-- c\nd\ne", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        Press(window, PhysicalKey.Slash, RawInputModifiers.Control);
        Assert.Equal("a\nb\nc\nd\ne", editor.Text);

        Press(window, PhysicalKey.A, RawInputModifiers.Shift | RawInputModifiers.Alt);
        Assert.Equal("/* a */\nb\n/* c */\nd\ne", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TabAndShiftTab_IndentTheLinesOfEverySelection()
    {
        var (window, editor, view) = await Open("ab\nab\nab");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.End, RawInputModifiers.Shift);
        Press(window, PhysicalKey.Tab);
        var indent = editor.Options.IndentationString;
        Assert.Equal($"{indent}ab\n{indent}ab\nab", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);
        Press(window, PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("ab\nab\nab", editor.Text);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.A, RawInputModifiers.Control)]
    [InlineData(PhysicalKey.PageDown, RawInputModifiers.None)]
    [InlineData(PhysicalKey.End, RawInputModifiers.Control)]
    [InlineData(PhysicalKey.Home, RawInputModifiers.Control)]
    public async Task TheKeysWithNoPlaceForTheOtherCursors_GoBackToOne(PhysicalKey key, RawInputModifiers modifiers)
    {
        var (window, _, view) = await Open("ab\nab\nab", caret: 1);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Assert.Equal(2, view.Cursors?.Count);
        Press(window, key, modifiers);
        Assert.Null(view.Cursors);
        window.Close();
    }

    // ---- the right-click menu ----

    [AvaloniaFact]
    public async Task TheMenusCutCopyAndPaste_ActAtEveryCursor()
    {
        var (window, editor, view) = await Open("ab\ncd");
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        Press(window, PhysicalKey.End, RawInputModifiers.Shift);
        void Click(string name) => view.FindControl<MenuItem>(name)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));

        Click("MenuCopy");
        Pump();
        Assert.Equal("ab\ncd", await window.Clipboard!.TryGetTextAsync());
        Click("MenuCut");
        Pump();
        Assert.Equal("\n", editor.Text);
        Assert.Equal(2, view.Cursors?.Count);

        await window.Clipboard!.SetTextAsync("1\n2");
        view.FindControl<MenuItem>("MenuPaste")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        for (var i = 0; i < 10 && editor.Text == "\n"; i++)
        {
            await Task.Delay(10);
            Pump();
        }
        Assert.Equal("1\n2", editor.Text);
        window.Close();
    }

    // ---- Up / Down ----

    [AvaloniaFact]
    public async Task UpDown_KeepEachCursorsColumn_AcrossShorterLines()
    {
        var (window, _, view) = await Open("abcdef\nabcdef\nab\nab\nabcdef\nabcdef", caret: 5);
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);
        for (var i = 0; i < 4; i++) Press(window, PhysicalKey.ArrowDown);
        Assert.Equal([25, 32], view.Cursors!.Items.Select(s => s.Caret).ToArray());   // column 5 again on the last two lines
        window.Close();
    }

    [AvaloniaFact]
    public async Task UpDown_CountATabAsTheColumnsItShows()
    {
        var (window, editor, view) = await Open("\tab\n\tab\nabcdefgh", caret: 3);
        editor.Options.IndentationSize = 4;
        Press(window, PhysicalKey.ArrowDown, CtrlAlt);   // the end of "\tab": column 6
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal([7, 14], view.Cursors!.Items.Select(s => s.Caret).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task AColumnSelection_TypesOnEveryLine()
    {
        var (window, editor, view) = await Open("abc\nabc\nabc");
        editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(3, 2);
        editor.TextArea.Selection = new RectangleSelection(editor.TextArea,
            new AvaloniaEdit.TextViewPosition(1, 2), new AvaloniaEdit.TextViewPosition(3, 2));
        Pump();
        Type(window, "-");
        Assert.Equal("a-bc\na-bc\na-bc", editor.Text);
        Assert.Equal(3, view.Cursors?.Count);
        Press(window, PhysicalKey.Backspace);
        Assert.Equal("abc\nabc\nabc", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void TheOtherCarets_BlinkWithTheEditorsCaret()
    {
        // Read from AvaloniaEdit's caret layer: an upgrade that renames its fields falls back to an own timer, and fails here.
        Assert.True(new MultiCaretRenderer(new TextEditor().TextArea).FollowsEditorBlink);
    }

    [Theory]
    [InlineData(Key.L, KeyModifiers.Control | KeyModifiers.Shift, ScriptKeyAction.SelectAllOccurrences)]
    [InlineData(Key.Up, KeyModifiers.Control | KeyModifiers.Alt, ScriptKeyAction.AddCursorAbove)]
    [InlineData(Key.Down, KeyModifiers.Control | KeyModifiers.Alt, ScriptKeyAction.AddCursorBelow)]
    [InlineData(Key.I, KeyModifiers.Shift | KeyModifiers.Alt, ScriptKeyAction.CursorsAtLineEnds)]
    public void TheCursorKeys_Resolve(Key key, KeyModifiers modifiers, ScriptKeyAction action)
    {
        Assert.Equal(action, ScriptTabKeys.Resolve(key, modifiers));
        Assert.True(ScriptTabKeys.IsEditorCommand(action));
        Assert.True(ScriptTabKeys.KeepsCursors(action));
    }

    [Theory]
    [InlineData("Ctrl+Shift+L")]
    [InlineData("Ctrl+Alt+Up")]
    [InlineData("Shift+Alt+I")]
    [InlineData("Alt+click")]
    [InlineData("middle-click")]
    [InlineData("middle-drag")]
    [InlineData("Ctrl+Shift+F3")]
    public void TheCursorKeys_AreInTheThreeHelpLists(string keys)
    {
        Assert.Contains(ScriptTabKeys.Shortcuts, s => s.Keys.Contains(keys, StringComparison.Ordinal));
        Assert.Contains(ShortcutCatalog.Sections.Single(s => s.Title == "Script").Items, s => s.Keys.Contains(keys, StringComparison.Ordinal));
        Assert.Contains($"`{keys}`", File.ReadAllText(Path.Combine(RepoRoot(), "docs", "shortcuts.md")));
    }

    [Fact]
    public void TheHelp_OffersAltClickAndAltDrag_ForTheKeysSomeDriversTake()
    {
        Assert.Contains("Alt+click", ScriptTabKeys.Shortcuts.Single(s => s.Keys == "Ctrl+Alt+Up / Down").Label, StringComparison.Ordinal);
        Assert.Contains("Alt+click", ShortcutCatalog.Sections.Single(s => s.Title == "Script").Items.Single(s => s.Keys == "Ctrl+Alt+Up / Down").Text, StringComparison.Ordinal);
        Assert.Contains("Some graphics drivers", File.ReadAllText(Path.Combine(RepoRoot(), "docs", "shortcuts.md")), StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DbExplorer.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
