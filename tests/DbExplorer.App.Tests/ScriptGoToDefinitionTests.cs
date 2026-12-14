using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.Tests;

/// <summary>Go to definition (F12, Ctrl+click, the editor menu) and the hover card of the script editor, on a real SQLite file.</summary>
[Collection(GlobalSettingsCollection.Name)]
public class ScriptGoToDefinitionTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();
    private readonly SettingsService _previous = SettingsService.Instance;
    private readonly List<string> _opened = [];

    public ScriptGoToDefinitionTests()
    {
        SettingsService.Instance = new SettingsService(new AppSettings());
        _t.Scalar("""
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers(id), total REAL);
            CREATE VIEW big_orders AS SELECT * FROM orders WHERE total > 100;
            SELECT 0;
            """);
    }

    public void Dispose()
    {
        SettingsService.Instance = _previous;
        _t.Dispose();
    }

    private ScriptNavigation Navigation => new(
        (_, table) => Record("table " + table.Name),
        (_, table, column) => Record($"column {table.Name}.{column}"),
        (_, view) => Record("view " + view.Name),
        (_, routine) => Record("routine " + routine.Ref.Name));

    private Task Record(string what)
    {
        _opened.Add(what);
        return Task.CompletedTask;
    }

    private async Task<ScriptTabViewModel> Tab(string text, bool navigation = true)
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var hooks = navigation ? _t.Hooks with { Navigation = Navigation } : _t.Hooks;
        return _t.Track(new ScriptTabViewModel(_t.Config, session, hooks, 1) { Text = text });
    }

    private static int At(string text, string word, int nth = 0)
    {
        var at = -1;
        for (var i = 0; i <= nth; i++) at = text.IndexOf(word, at + 1, StringComparison.Ordinal);
        return at + 1;
    }

    // ---- view-model routing ----

    [Fact]
    public async Task Table_OpensItsData()
    {
        const string sql = "SELECT * FROM orders";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "orders"));
        Assert.Equal(["table orders"], _opened);
    }

    [Fact]
    public async Task Column_OpensItsTableOnTheColumn()
    {
        const string sql = "SELECT o.total FROM orders o";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "total"));
        Assert.Equal(["column orders.total"], _opened);
    }

    [Fact]
    public async Task View_OpensItsDefinition()
    {
        const string sql = "SELECT * FROM big_orders";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "big_orders"));
        Assert.Equal(["view big_orders"], _opened);
    }

    [Fact]
    public async Task View_WithPreferData_OpensItsData()
    {
        const string sql = "SELECT * FROM big_orders";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "big_orders"), preferData: true);
        Assert.Equal(["table big_orders"], _opened);
    }

    [Fact]
    public async Task View_ByDefault_StillOpensItsDefinition()
    {
        const string sql = "SELECT * FROM big_orders";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "big_orders"), preferData: false);
        Assert.Equal(["view big_orders"], _opened);
    }

    [Fact]
    public async Task Column_WithPreferData_StillOpensItsTableOnTheColumn()
    {
        const string sql = "SELECT o.total FROM orders o";
        var tab = await Tab(sql);
        await tab.GoToDefinitionAsync(At(sql, "total"), preferData: true);
        Assert.Equal(["column orders.total"], _opened);
    }

    [Fact]
    public async Task Alias_PutsTheCaretOnItsDeclaration()
    {
        const string sql = "SELECT o.total FROM orders o";
        var tab = await Tab(sql);
        (int Start, int End)? revealed = null;
        tab.RevealRequested += (start, end) => revealed = (start, end);

        await tab.GoToDefinitionAsync(At(sql, "o."));

        var declaration = sql.LastIndexOf(" o", StringComparison.Ordinal) + 1;
        Assert.Equal((declaration, declaration + 1), revealed);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task Cte_PutsTheCaretOnItsDeclaration()
    {
        const string sql = "WITH recent AS (SELECT id FROM orders) SELECT * FROM recent";
        var tab = await Tab(sql);
        (int Start, int End)? revealed = null;
        tab.RevealRequested += (start, end) => revealed = (start, end);

        await tab.GoToDefinitionAsync(At(sql, "recent", nth: 1));

        Assert.Equal((5, 5 + "recent".Length), revealed);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task CteColumn_PutsTheCaretOnItsDefinition()
    {
        const string sql = "WITH recent AS (SELECT id, total AS amount FROM orders) SELECT r.amount FROM recent r";
        var tab = await Tab(sql);
        (int Start, int End)? revealed = null;
        tab.RevealRequested += (start, end) => revealed = (start, end);

        await tab.GoToDefinitionAsync(At(sql, "amount", nth: 1));

        var definition = sql.IndexOf("amount", StringComparison.Ordinal);
        Assert.Equal((definition, definition + "amount".Length), revealed);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task Keyword_SaysWhyAndOpensNothing()
    {
        const string sql = "SELECT * FROM orders";
        var tab = await Tab(sql);
        Assert.NotNull(tab.GoToDefinitionDisabledReason(2));
        Assert.Null(tab.GoToDefinitionDisabledReason(At(sql, "orders")));

        await tab.GoToDefinitionAsync(2);

        Assert.Empty(_opened);
        Assert.Contains("caret on a table", _t.Status.Message);
    }

    [Fact]
    public async Task BuiltInFunction_HasNoDefinition()
    {
        const string sql = "SELECT coalesce(total, 0) FROM orders";
        var tab = await Tab(sql);
        Assert.Contains("built-in", tab.GoToDefinitionDisabledReason(At(sql, "coalesce")));
    }

    [Fact]
    public async Task WithoutNavigation_OnlySaysSo()
    {
        const string sql = "SELECT * FROM orders";
        var tab = await Tab(sql, navigation: false);
        await tab.GoToDefinitionAsync(At(sql, "orders"));
        Assert.Contains("cannot open", _t.Status.Message);
    }

    [Fact]
    public void F12_IsGoToDefinition_InTheFlyoutToo()
    {
        Assert.Equal(ScriptKeyAction.GoToDefinition, ScriptTabKeys.Resolve(Key.F12, KeyModifiers.None));
    }

    // ---- the view ----

    private async Task<(Window Window, TextEditor Editor, ScriptTabView View)> Open(string text)
    {
        var tab = await Tab(text);
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Pump();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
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

    private static IEnumerable<string> Texts(Control card) =>
        card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "");

    [AvaloniaFact]
    public async Task Hover_OnATable_ShowsItsColumnsKeysAndReferences()
    {
        const string sql = "SELECT * FROM orders";
        var (window, _, view) = await Open(sql);

        Assert.True(view.ShowHoverAt(At(sql, "orders")));
        Pump();

        var card = view.OpenHoverCard!;
        var texts = Texts(card).ToList();
        Assert.Contains(texts, t => t.EndsWith("orders", StringComparison.Ordinal));
        Assert.Contains("customer_id", texts);
        Assert.Contains(texts, t => t.Contains("customers.id"));
        Assert.Contains(card.GetLogicalDescendants().OfType<PathIcon>(), i => i.Classes.Contains("key"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Hover_OnAKeyword_ShowsNothing_AndTypingHidesTheCard()
    {
        const string sql = "SELECT * FROM orders";
        var (window, editor, view) = await Open(sql);

        Assert.False(view.ShowHoverAt(1));
        Assert.True(view.ShowHoverAt(At(sql, "orders")));
        editor.Document.Insert(editor.Document.TextLength, " ");
        Pump();

        Assert.Null(view.OpenHoverCard);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlHover_UnderlinesANameThatCanBeGoneTo_NotAKeyword()
    {
        const string sql = "SELECT * FROM orders";
        var (window, _, view) = await Open(sql);

        view.CtrlHoverAt(At(sql, "orders"));
        Assert.Equal((sql.IndexOf("orders", StringComparison.Ordinal), "orders".Length), view.LinkRange);

        view.CtrlHoverAt(1);
        Assert.Null(view.LinkRange);
        window.Close();
    }

    private static Point PointOf(Window window, TextEditor editor, int offset)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var location = editor.Document.GetLocation(offset);
        var p = view.GetVisualPosition(new TextViewPosition(location), VisualYPosition.LineMiddle) - view.ScrollOffset;
        return view.TranslatePoint(p, window)!.Value;
    }

    private static void CtrlClick(Window window, Point at)
    {
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.Control);
        window.MouseUp(at, MouseButton.Left, RawInputModifiers.Control);
        Pump();
    }

    [AvaloniaFact]
    public async Task CtrlClick_OnATable_OpensItsData()
    {
        const string sql = "SELECT * FROM orders";
        var (window, editor, _) = await Open(sql);

        CtrlClick(window, PointOf(window, editor, At(sql, "orders")));

        Assert.Equal(["table orders"], _opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlClick_OnAView_OpensItsData_WhileF12KeepsItsDefinition()
    {
        const string sql = "SELECT * FROM big_orders";
        var (window, editor, _) = await Open(sql);

        CtrlClick(window, PointOf(window, editor, At(sql, "big_orders")));
        Assert.Equal(["table big_orders"], _opened);

        _opened.Clear();
        editor.CaretOffset = At(sql, "big_orders");
        Pump();
        window.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F12, RawInputModifiers.None);
        Pump();
        Assert.Equal(["view big_orders"], _opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlClick_OnAKeyword_DoesNotNavigate()
    {
        const string sql = "SELECT * FROM orders";
        var (window, editor, _) = await Open(sql);

        CtrlClick(window, PointOf(window, editor, 2));

        Assert.Empty(_opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task F12_InTheEditor_GoesToTheTableAtTheCaret()
    {
        const string sql = "SELECT * FROM orders";
        var (window, editor, _) = await Open(sql);
        editor.CaretOffset = At(sql, "orders");
        Pump();

        window.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F12, RawInputModifiers.None);
        Pump();

        Assert.Equal(["table orders"], _opened);
        window.Close();
    }
}
