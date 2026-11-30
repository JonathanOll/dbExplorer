using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>The autocomplete of the script editor: when the list opens, how it closes, what Enter / Tab insert.</summary>
public class SqlCompletionViewTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose()
    {
        SetPageSize(new DbExplorer.Core.Model.EditorSettings().CompletionPageSize);
        _t.Dispose();
    }

    private static void SetPageSize(int size) =>
        SettingsService.Instance.Update(s => s with { Editor = s.Editor with { CompletionPageSize = size } });

    private async Task<(Window Window, ScriptTabView View, TextEditor Editor, ScriptTabViewModel Tab)> Open(string text, bool withSession = true)
    {
        var tab = await _t.NewTab(text, withSession);
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        Pump();
        editor.CaretOffset = editor.Text.Length;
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

    // One text input per character, as a keyboard does.
    private static void Type(Window window, string text)
    {
        foreach (var c in text)
        {
            window.KeyTextInput(c.ToString());
            Pump();
        }
    }

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null);
        Pump();
    }

    private static void CtrlSpace(Window window) => Press(window, Key.Space, PhysicalKey.Space, RawInputModifiers.Control);

    private static string[] Offered(ScriptTabView view) =>
        Shown(view).Select(d => ((SqlCompletionData)d).Item.Label).ToArray();

    // CurrentList is only set once the list has been filtered by typing.
    private static IList<AvaloniaEdit.CodeCompletion.ICompletionData> Shown(ScriptTabView view) =>
        view.OpenCompletion!.CompletionList.CurrentList ?? view.OpenCompletion.CompletionList.CompletionData;

    [AvaloniaFact]
    public async Task CtrlSpace_OpensTheListAtTheCaret_WithoutTakingTheFocus()
    {
        var (window, view, editor, _) = await Open("SELECT * FROM ");

        CtrlSpace(window);

        Assert.NotNull(view.OpenCompletion);
        Assert.Contains("big", Offered(view));
        Assert.Contains("t", Offered(view));
        Assert.True(editor.TextArea.IsFocused);
        Assert.Equal("SELECT * FROM ", editor.Text);   // the chord types nothing
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlSpace_WithoutALoadedSchema_OffersKeywordsFunctionsAndSnippetsOnly()
    {
        var (window, view, _, _) = await Open("SELECT ", withSession: false);

        CtrlSpace(window);

        Assert.NotNull(view.OpenCompletion);
        Assert.All(Shown(view), d =>
            Assert.True(((SqlCompletionData)d).Item.Kind is CompletionKind.Keyword or CompletionKind.Function or CompletionKind.Snippet));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dot_AfterAName_OpensTheColumnsOfTheAlias_AndEnterInsertsOne()
    {
        var (window, view, editor, tab) = await Open("SELECT x FROM t x");
        editor.CaretOffset = "SELECT x".Length;

        Type(window, ".");

        Assert.NotNull(view.OpenCompletion);
        Assert.Equal(["id", "name"], Offered(view));
        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Null(view.OpenCompletion);
        Assert.Equal("SELECT x.id FROM t x", editor.Text);
        Assert.Equal("SELECT x.id".Length, editor.CaretOffset);
        Assert.Equal(editor.Text, tab.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlSpace_AfterAStar_ExpandsItToTheColumns()
    {
        var (window, view, editor, _) = await Open("SELECT * FROM t");
        editor.CaretOffset = "SELECT *".Length;

        CtrlSpace(window);
        Assert.NotNull(view.OpenCompletion);
        Assert.Equal(CompletionKind.Expansion, ((SqlCompletionData)Shown(view)[0]).Item.Kind);
        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Equal("SELECT id, name FROM t", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ASnippet_IsInsertedWithItsFields_TheFirstOneSelected()
    {
        var (window, _, editor, _) = await Open("sel");
        var template = SqlSnippets.For(DbKind.Sqlite).Single(s => s.Trigger == "sel").Template;
        var data = new SqlCompletionData(new CompletionItem(template, "sel", CompletionKind.Snippet, null, 0, 3));

        data.Complete(editor.TextArea, new AvaloniaEdit.Document.TextSegment { StartOffset = 0, Length = 3 }, EventArgs.Empty);
        Pump();

        Assert.Equal("SELECT *\nFROM table", editor.Text.Replace("\r\n", "\n"));
        Assert.Equal("*", editor.SelectedText);   // the first field, ready to be typed over
        window.Close();
    }

    [AvaloniaFact]
    public void AnItemWithADescription_HasADetailPane()
    {
        var item = new SqlCompletionData(new CompletionItem("id", "id", CompletionKind.Column, "INTEGER · PK", 0, 0) { Description = "t.id\nINTEGER · not null" });

        var pane = Assert.IsType<StackPanel>(Assert.IsType<Border>(item.DetailPane).Child);
        Assert.Equal(2, pane.Children.Count);
        Assert.Null(item.Description);   // AvaloniaEdit's row-following tooltip stays unused: the view shows the pane
        Assert.Null(new SqlCompletionData(new CompletionItem("x", "x", CompletionKind.Keyword, null, 0, 0)).DetailPane);
    }

    [AvaloniaFact]
    public async Task TheDetailPane_ShowsBesideTheList_TopAligned()
    {
        var (window, view, editor, _) = await Open("SELECT x. FROM t x");
        editor.CaretOffset = "SELECT x.".Length;

        CtrlSpace(window);

        var detail = view.OpenDetail;
        Assert.NotNull(detail);
        var list = view.OpenCompletion!.CompletionList;
        var listTop = view.PointToClient(TopLevel.GetTopLevel(list)!.PointToScreen(list.TranslatePoint(new Point(), TopLevel.GetTopLevel(list)!)!.Value));
        Assert.Equal(listTop.Y, detail!.PlacementRect!.Value.Y, 0.5);                             // top-aligned with the list
        Assert.Equal(listTop.X + list.Bounds.Width + 6, detail.PlacementRect!.Value.X, 0.5);      // right of it
        Press(window, Key.Escape, PhysicalKey.Escape);
        Assert.Null(view.OpenDetail);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_KeepsTheCompletionRanking_FuzzyMatchesSurvive()
    {
        var (window, view, _, _) = await Open("SELECT * FROM ");
        CtrlSpace(window);

        Type(window, "bg");   // not a prefix nor a substring of "big": AvaloniaEdit's filter would drop it

        Assert.NotNull(view.OpenCompletion);
        Assert.Equal("big", Offered(view)[0]);
        Assert.Same(Shown(view)[0], view.OpenCompletion!.CompletionList.SelectedItem);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_TheRowsShownAreTheNewItems_AndDownWalksThem()
    {
        var (window, view, _, _) = await Open("SELECT ");
        Type(window, "co");   // opens on many items
        var list = view.OpenCompletion!.CompletionList;

        Type(window, "n");    // fewer items: the list box must show them, not the rows of "co"

        var data = list.CompletionData;
        var rows = list.ListBox!.GetRealizedContainers().Select(c => c.DataContext).ToList();
        Assert.Equal(data.Cast<object>(), rows);
        Assert.True(data.Count > 2);
        for (var i = 1; i < data.Count; i++)
        {
            Press(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.Same(data[i], list.SelectedItem);
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_FastWhileTheListNarrows_DoesNotThrow()
    {
        var (window, view, _, _) = await Open("SELECT ");
        Type(window, "co");

        foreach (var c in "un") window.KeyTextInput(c.ToString());   // the refresh lags behind the keys
        Pump();

        Assert.NotNull(view.OpenCompletion);
        Assert.Equal("COUNT", Offered(view)[0]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheList_ShowsOnePageOfTheSizeSet()
    {
        SetPageSize(20);
        var (window, view, _, _) = await Open("SELECT ");

        CtrlSpace(window);   // far more than 20 keywords, functions and snippets fit here

        Assert.Equal(20, Shown(view).Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ScrollingToTheBottom_LoadsTheNextPage_AndStaysInPlace()
    {
        SetPageSize(20);
        var (window, view, _, _) = await Open("SELECT ");
        CtrlSpace(window);
        var list = view.OpenCompletion!.CompletionList;
        var first = Shown(view).ToList();
        var selected = list.SelectedItem;
        var scroll = list.ScrollViewer!;

        scroll.Offset = scroll.Offset.WithY(scroll.Extent.Height - scroll.Viewport.Height);
        Pump();

        Assert.Equal(40, Shown(view).Count);
        Assert.Equal(first, Shown(view).Take(20));   // the first page is kept as it was: the new items come after it
        Assert.Same(selected, list.SelectedItem);
        Assert.True(scroll.Offset.Y > 0);            // not back at the top
        var rows = list.ListBox!.GetRealizedContainers().Select(c => c.DataContext).ToList();
        Assert.All(rows, r => Assert.Contains(r, Shown(view)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Down_OnTheLastItem_LoadsTheNextPage_InsteadOfWrappingToTheTop()
    {
        SetPageSize(20);
        var (window, view, _, _) = await Open("SELECT ");
        CtrlSpace(window);
        var list = view.OpenCompletion!.CompletionList;
        for (var i = 1; i < 20; i++) Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Same(Shown(view)[19], list.SelectedItem);

        Press(window, Key.Down, PhysicalKey.ArrowDown);

        Assert.Equal(40, Shown(view).Count);
        Assert.Same(Shown(view)[20], list.SelectedItem);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_AfterMorePagesLoaded_StartsAgainWithOnePage()
    {
        SetPageSize(20);
        var (window, view, _, _) = await Open("SELECT ");
        CtrlSpace(window);
        for (var i = 1; i <= 20; i++) Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal(40, Shown(view).Count);

        Type(window, "c");

        Assert.Equal(20, Shown(view).Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_KeepsTheItemTheUserMovedTo()
    {
        var (window, view, _, _) = await Open("SELECT * FROM t WHERE ");
        CtrlSpace(window);
        Assert.Equal(["id", "name"], Offered(view).Take(2));
        Press(window, Key.Down, PhysicalKey.ArrowDown);

        Type(window, "a");   // AND, AS... now lead; "name" only contains the letter

        Assert.NotEqual("name", Offered(view)[0]);
        Assert.Equal("name", ((SqlCompletionData)view.OpenCompletion!.CompletionList.SelectedItem).Item.Label);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Dot_NotAfterAName_OpensNothing()
    {
        var (window, view, _, _) = await Open("SELECT 1");

        Type(window, ".");
        Type(window, "5");

        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TwoLetters_OpenTheList_OneLetterDoesNot()
    {
        var (window, view, _, _) = await Open("SELECT * FROM ");

        Type(window, "b");
        Assert.Null(view.OpenCompletion);

        Type(window, "i");
        Assert.NotNull(view.OpenCompletion);
        Assert.Equal("big", Offered(view)[0]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Enter_ReplacesExactlyTheTypedPrefix()
    {
        var (window, view, editor, _) = await Open("SELECT * FROM ");
        Type(window, "bi");

        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Equal("SELECT * FROM big", editor.Text);   // no line break, nothing left of "bi"
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tab_Accepts_TheSelectedItem()
    {
        var (window, view, editor, _) = await Open("SELECT * FROM ");
        CtrlSpace(window);
        Type(window, "t");
        Assert.NotNull(view.OpenCompletion);

        Press(window, Key.Tab, PhysicalKey.Tab);

        Assert.Equal("SELECT * FROM t", editor.Text);
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("SELECT id FROM t;\n\nSELECT * FROM ")]
    [InlineData("SELECT id FROM t;\r\nSELECT * FROM ")]
    public async Task Accepting_InALaterStatement_KeepsEverythingBeforeTheWord(string text)
    {
        var (window, view, editor, tab) = await Open(text);
        Type(window, "bi");
        Assert.NotNull(view.OpenCompletion);

        Press(window, Key.Enter, PhysicalKey.Enter);

        Assert.Equal(text + "big", editor.Text);
        Assert.Equal(editor.Text.Length, editor.CaretOffset);
        Assert.Equal(editor.Text, tab.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Accepting_AfterAClosedQuotedName_KeepsItsClosingQuote()
    {
        var (window, _, editor, _) = await Open("SELECT \"name\"");
        var caret = editor.CaretOffset;
        var quoted = new SqlCompletionData(new CompletionItem("\"x\"", "x", CompletionKind.Column, null, caret, 0));

        quoted.Complete(editor.TextArea, new AvaloniaEdit.Document.TextSegment { StartOffset = caret, Length = 0 }, EventArgs.Empty);

        Assert.Equal("SELECT \"name\"\"x\"", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TextReplacedWhileTheListIsOpen_ClosesIt()
    {
        var (window, view, _, tab) = await Open("SELECT * FROM ");
        Type(window, "bi");
        Assert.NotNull(view.OpenCompletion);

        tab.Text = "select *\nfrom bi";   // what Format SQL does
        Pump();

        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(" ")]
    [InlineData(",")]
    [InlineData("(")]
    [InlineData(";")]
    public async Task ANonIdentifierCharacter_ClosesTheListWithoutAccepting(string typed)
    {
        var (window, view, editor, _) = await Open("SELECT * FROM ");
        Type(window, "bi");
        Assert.NotNull(view.OpenCompletion);

        Type(window, typed);

        var closer = typed == "(" ? ")" : "";   // the editor closes the parenthesis
        Assert.Equal("SELECT * FROM bi" + typed + closer, editor.Text);   // "bi" was not completed to "big"
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Escape_ClosesTheListAndKeepsTheText()
    {
        var (window, view, editor, _) = await Open("SELECT * FROM ");
        Type(window, "bi");
        Assert.NotNull(view.OpenCompletion);

        Press(window, Key.Escape, PhysicalKey.Escape);

        Assert.Null(view.OpenCompletion);
        Assert.Equal("SELECT * FROM bi", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task UpAndDown_MoveTheSelection_TypingNarrowsTheList()
    {
        var (window, view, _, _) = await Open("SELECT * FROM ");
        CtrlSpace(window);
        var list = view.OpenCompletion!.CompletionList;
        var first = list.SelectedItem;

        Press(window, Key.Down, PhysicalKey.ArrowDown);
        Assert.NotSame(first, list.SelectedItem);
        Press(window, Key.Up, PhysicalKey.ArrowUp);
        Assert.Same(first, list.SelectedItem);

        var all = Shown(view).Count;
        Type(window, "b");
        Assert.NotNull(view.OpenCompletion);
        Assert.True(Shown(view).Count < all);
        Assert.StartsWith("b", Offered(view)[0], StringComparison.OrdinalIgnoreCase);   // the best matches lead

        Type(window, "zz");   // nothing matches: the list closes
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("SELECT 'abc")]
    [InlineData("SELECT * FROM t -- abc")]
    [InlineData("SELECT * FROM t /* abc")]
    public async Task NeverOpensInsideAStringOrAComment(string text)
    {
        var (window, view, _, _) = await Open(text);

        Type(window, "de");
        Assert.Null(view.OpenCompletion);
        CtrlSpace(window);
        Assert.Null(view.OpenCompletion);
        Type(window, ".");
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AsYouType_DoesNotOpenWhileTheScriptRuns()
    {
        var (window, view, _, tab) = await Open(ScriptTabFixture.Endless);
        var run = tab.RunStatementAsync();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!tab.IsRunning && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(tab.IsRunning);

        Type(window, " FROM bi");
        Assert.Null(view.OpenCompletion);

        tab.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        window.Close();
    }

    [Fact]
    public void CtrlSpace_IsMappedAndListedAmongTheShortcuts()
    {
        Assert.Equal(ScriptKeyAction.Complete, ScriptTabKeys.Resolve(Key.Space, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.None, ScriptTabKeys.Resolve(Key.Space, KeyModifiers.None));
        Assert.Contains(ScriptTabKeys.Shortcuts, s => s.Keys == "Ctrl+Space");
        Assert.Contains(ShortcutCatalog.Sections.SelectMany(x => x.Items), i => i.Keys == "Ctrl+Space");
    }
}
