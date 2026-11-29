using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Folding;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>
/// Code folding in the script editor (sent as real keys: Ctrl+Shift+[ / ], Ctrl+K Ctrl+0 / Ctrl+J), folds that survive edits
/// elsewhere, and the marks of the overview ruler.
/// </summary>
public class ScriptFoldingTests : IDisposable
{
    private const string Script = "SELECT a,\n       b\nFROM t;\n\nSELECT CASE\n    WHEN x = 1 THEN 'one'\n    ELSE 'other'\nEND AS v\nFROM t;\n";

    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private async Task<(Window Window, ScriptTabView View, TextEditor Editor, ScriptTabViewModel Tab)> Open(string text)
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
        return (window, view, editor, tab);
    }

    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.Control)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    // A key as Windows reports it on another layout: its virtual key (Avalonia's Key) and the physical key it sits on.
    private static void PressAs(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
        Pump();
    }

    private static FoldingSection[] Folds(ScriptTabView view) => view.Folding!.AllFoldings.ToArray();

    [AvaloniaFact]
    public async Task OnAzerty_CtrlShiftParen_Folds_CtrlShiftCaret_Unfolds()
    {
        var (window, view, editor, _) = await Open(Script);
        editor.CaretOffset = Script.IndexOf("WHEN", StringComparison.Ordinal);
        const RawInputModifiers ctrlShift = RawInputModifiers.Control | RawInputModifiers.Shift;

        // AZERTY: the ")" key (where US has "-") is VK_OEM_4, the dead "^" key (where US has "[") is VK_OEM_6.
        PressAs(window, Key.OemOpenBrackets, PhysicalKey.Minus, ctrlShift);
        Assert.Single(Folds(view), f => f.IsFolded);

        PressAs(window, Key.OemCloseBrackets, PhysicalKey.BracketLeft, ctrlShift);
        Assert.DoesNotContain(Folds(view), f => f.IsFolded);
        Assert.Equal(Script, editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheNumpadPair_AndCtrlK_CtrlL_FoldOnAnyLayout()
    {
        var (window, view, editor, _) = await Open(Script);
        editor.CaretOffset = Script.IndexOf("WHEN", StringComparison.Ordinal);
        const RawInputModifiers ctrlShift = RawInputModifiers.Control | RawInputModifiers.Shift;

        Press(window, PhysicalKey.NumPadSubtract, ctrlShift);
        Assert.Single(Folds(view), f => f.IsFolded);
        Press(window, PhysicalKey.NumPadAdd, ctrlShift);
        Assert.DoesNotContain(Folds(view), f => f.IsFolded);

        Press(window, PhysicalKey.K);
        Press(window, PhysicalKey.L);
        Assert.Single(Folds(view), f => f.IsFolded);
        Press(window, PhysicalKey.K);
        Press(window, PhysicalKey.L);
        Assert.DoesNotContain(Folds(view), f => f.IsFolded);
        Assert.Equal(Script, editor.Text);   // neither the numpad nor the chord types anything
        window.Close();
    }

    [AvaloniaFact]
    public async Task Attach_ComputesTheFoldRanges()
    {
        var (window, view, _, _) = await Open(Script);

        var folds = Folds(view);
        Assert.Contains(folds, f => Script[..f.StartOffset].EndsWith("SELECT a,", StringComparison.Ordinal));
        Assert.Contains(folds, f => Script[..f.StartOffset].EndsWith("SELECT CASE", StringComparison.Ordinal));
        Assert.All(folds, f => Assert.False(f.IsFolded));
        Assert.All(folds, f => Assert.Matches(@"^… \d+ lines?$", f.Title));
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlShiftBracket_FoldsTheBlockAtTheCaret_AndTheOtherUnfoldsIt()
    {
        var (window, view, editor, _) = await Open(Script);
        editor.CaretOffset = Script.IndexOf("WHEN", StringComparison.Ordinal);

        Press(window, PhysicalKey.BracketLeft, RawInputModifiers.Control | RawInputModifiers.Shift);

        var folded = Assert.Single(Folds(view), f => f.IsFolded);
        Assert.Equal(Script.IndexOf("SELECT CASE", StringComparison.Ordinal) + "SELECT CASE".Length, folded.StartOffset);
        Assert.True(editor.CaretOffset <= folded.StartOffset);   // never left in the hidden text
        Assert.Equal(Script, editor.Text);   // a fold edits nothing

        Press(window, PhysicalKey.BracketRight, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.DoesNotContain(Folds(view), f => f.IsFolded);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlK_Ctrl0_FoldsAll_CtrlK_CtrlJ_UnfoldsAll()
    {
        var (window, view, editor, _) = await Open(Script);

        Press(window, PhysicalKey.K);
        Press(window, PhysicalKey.Digit0);

        Assert.All(Folds(view), f => Assert.True(f.IsFolded));
        Assert.Equal(Script, editor.Text);   // the chord's second key reaches neither the editor nor the zoom

        Press(window, PhysicalKey.K);
        Press(window, PhysicalKey.J);

        Assert.All(Folds(view), f => Assert.False(f.IsFolded));
        Assert.Equal(Script, editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AFold_SurvivesEditsElsewhere()
    {
        var (window, view, editor, tab) = await Open(Script);
        editor.CaretOffset = Script.IndexOf("WHEN", StringComparison.Ordinal);
        Assert.True(view.FoldAtCaret());

        editor.Document.Insert(0, "-- a new first line\n");
        editor.Document.Insert(editor.Document.TextLength, "SELECT 2;\n");
        view.UpdateFoldsNow();

        var folded = Assert.Single(Folds(view), f => f.IsFolded);
        Assert.EndsWith("SELECT CASE", editor.Text[..folded.StartOffset], StringComparison.Ordinal);
        // The statement's range (the widest of its first line): it ends before its ';', which stays visible.
        Assert.StartsWith(";\nSELECT 2;", editor.Text[folded.EndOffset..], StringComparison.Ordinal);
        Assert.Equal(editor.Text, tab.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_RecomputesTheRanges_AfterAPause()
    {
        var (window, view, editor, _) = await Open("SELECT 1;");
        Assert.Empty(Folds(view));

        editor.Document.Insert(editor.Document.TextLength, "\nSELECT a,\n       b\nFROM t;");
        for (var i = 0; i < 40 && Folds(view).Length == 0; i++)
        {
            await Task.Delay(50);
            Pump();
        }

        Assert.Single(Folds(view));
        window.Close();
    }

    [AvaloniaFact]
    public async Task FoldAll_FromTheMenu_AndTheTabKeepsItsFoldsWhenShownAgain()
    {
        var (window, view, _, tab) = await Open(Script);
        view.SetAllFolded(true);
        var content = (ContentControl)window.Content!;

        content.Content = null;
        Pump();
        content.Content = tab;
        Pump();

        var again = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        Assert.NotEmpty(Folds(again));
        Assert.All(Folds(again), f => Assert.True(f.IsFolded));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ruler_ShowsTheRunResults_TheErrorAndTheCaretStatement()
    {
        var (window, view, editor, tab) = await Open("SELECT 1;\nSELECT nope FROM missing_table;\nSELECT 3;");
        await tab.RunScriptAsync();
        Pump();
        editor.CaretOffset = tab.Text.IndexOf("SELECT 3", StringComparison.Ordinal);
        tab.RefreshCaretStatementNow();
        Pump();
        view.RefreshRuler();

        var ruler = view.FindControl<OverviewRuler>("Ruler")!;
        Assert.Contains(new RulerMark(1, 1, RulerMarkKind.RunOk), ruler.Marks);
        Assert.Contains(new RulerMark(2, 2, RulerMarkKind.RunError), ruler.Marks);
        Assert.Contains(new RulerMark(3, 3, RulerMarkKind.CaretStatement), ruler.Marks);
        var bars = ruler.Bars();
        var ok = bars.Single(b => b.Kind == RulerMarkKind.RunOk);
        var error = bars.Single(b => b.Kind == RulerMarkKind.RunError);
        Assert.True(ok.Top < error.Top);   // in the order of the lines
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ruler_ShowsEveryCursor()
    {
        var (window, view, editor, _) = await Open("SELECT x\nFROM t\nWHERE x = 1\nAND x = 2;");
        editor.CaretOffset = 7;
        view.RunCursorCommand(ScriptKeyAction.SelectAllOccurrences);
        view.RefreshRuler();

        var ruler = view.FindControl<OverviewRuler>("Ruler")!;
        Assert.Equal([1, 3, 4], ruler.Marks.Where(m => m.Kind == RulerMarkKind.Cursor).Select(m => m.FirstLine).Order());
        window.Close();
    }

    [Theory]
    [InlineData("Ctrl+Shift+[ / ]")]
    [InlineData("Ctrl+Shift+Num - / Num +")]
    [InlineData("Ctrl+K, Ctrl+L")]
    [InlineData("Ctrl+K, Ctrl+0")]
    [InlineData("Ctrl+K, Ctrl+J")]
    public void TheFoldKeys_AreInTheThreeHelpLists(string keys)
    {
        Assert.Contains(ScriptTabKeys.Shortcuts, s => s.Keys == keys);
        Assert.Contains(ShortcutCatalog.Sections.Single(s => s.Title == "Script").Items, s => s.Keys == keys);
        var doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "shortcuts.md"));
        string[] parts = keys switch
        {
            "Ctrl+Shift+[ / ]" => ["`Ctrl+Shift+[`", "`Ctrl+Shift+]`"],
            "Ctrl+Shift+Num - / Num +" => ["`Ctrl+Shift+Num -`", "`Ctrl+Shift+Num +`"],
            _ => ["`" + keys + "`"],
        };
        foreach (var part in parts)
            Assert.Contains(part, doc);
    }

    [Fact]
    public void TheFoldKeys_Resolve()
    {
        Assert.Equal(ScriptKeyAction.Fold, ScriptTabKeys.Resolve(Key.OemOpenBrackets, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.Unfold, ScriptTabKeys.Resolve(Key.OemCloseBrackets, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.FoldAll, ScriptTabKeys.ResolveChord(Key.D0, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.UnfoldAll, ScriptTabKeys.ResolveChord(Key.J, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.ZoomReset, ScriptTabKeys.Resolve(Key.D0, KeyModifiers.Control));   // outside the chord: unchanged
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DbExplorer.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }
}
