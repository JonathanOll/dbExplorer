using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using DbExplorer.App.Views;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>
/// A script tab without an open connection resolves table, view and column names from the metadata cache (completion, hover,
/// go to definition); once connected the live schema replaces them. Real SQLite file, view-model level.
/// </summary>
public class ScriptCachedNamesTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();
    private readonly List<string> _opened = [];
    private TableInfo? _openedInfo;

    public ScriptCachedNamesTests()
    {
        _t.Scalar("""
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers(id), total REAL);
            CREATE VIEW big_orders AS SELECT * FROM orders WHERE total > 100;
            CREATE TABLE scratch (id INTEGER, note TEXT);
            SELECT 0;
            """);
    }

    public void Dispose() => _t.Dispose();

    /// <summary>Connects once (which writes the cache) and closes again: what a restart leaves behind.</summary>
    private async Task CacheAndDisconnect()
    {
        await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        _t.Sessions.Close(_t.Config.Id);
    }

    private ScriptNavigation Navigation => new(
        (session, table) =>
        {
            _opened.Add("table " + table.Name);
            // What the shell's table factory does: the tab looks its table up in the live session.
            _openedInfo = new TableTabViewModel(session, table).Info;
            return Task.CompletedTask;
        },
        (_, table, column) => Record($"column {table.Name}.{column}"),
        (_, view) => Record("view " + view.Name),
        (_, routine) => Record("routine " + routine.Ref.Name));

    private Task Record(string what)
    {
        _opened.Add(what);
        return Task.CompletedTask;
    }

    private ScriptTabViewModel Tab(string text, ScriptTabHooks? hooks = null, ConnectionConfig? config = null) =>
        _t.Track(new ScriptTabViewModel(config ?? _t.Config, null, hooks ?? _t.Hooks with { Navigation = Navigation }, 1) { Text = text });

    private static async Task<ICompletionSchema?> Cached(ScriptTabViewModel tab)
    {
        _ = tab.CompletionSchema;   // the first ask starts the read
        await tab.CachedNamesLoadTask!.WaitAsync(TimeSpan.FromSeconds(10));
        return tab.CompletionSchema;
    }

    private static int At(string text, string word) => text.IndexOf(word, StringComparison.Ordinal) + 1;

    // ---- resolving ----

    [Fact]
    public async Task NoSession_ValidCache_ResolvesATableAViewAndAColumn()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT o.total FROM orders o JOIN big_orders b ON b.id = o.id";
        var tab = Tab(sql);

        Assert.Null(tab.CompletionSchema);   // the read is only started: never blocks
        var schema = await Cached(tab);

        Assert.True(schema!.IsFromCache);
        var table = tab.SymbolAt(At(sql, "orders"));
        Assert.Equal(SqlSymbolKind.Table, table!.Kind);
        Assert.Equal(["id", "customer_id", "total"], table.Table!.Columns.Select(c => c.Name));
        Assert.Equal(SqlSymbolKind.View, tab.SymbolAt(At(sql, "big_orders"))!.Kind);
        var column = tab.SymbolAt(At(sql, "total"));
        Assert.Equal(SqlSymbolKind.Column, column!.Kind);
        Assert.Equal("orders", column.Table!.Ref.Name);
        Assert.Null(tab.GoToDefinitionDisabledReason(At(sql, "orders")));
        Assert.Null(tab.GoToDefinitionDisabledReason(At(sql, "total")));
    }

    [Fact]
    public async Task NoSession_ValidCache_CompletesTableAndColumnNames()
    {
        await CacheAndDisconnect();
        var tab = Tab("");
        var schema = await Cached(tab);

        var tables = SqlCompletion.Complete("SELECT * FROM cu", 16, schema, DbKind.Sqlite);
        Assert.Contains(tables, i => i.Label == "customers" && i.Kind == CompletionKind.Table);

        const string sql = "SELECT o. FROM orders o";
        var columns = SqlCompletion.Complete(sql, 9, schema, DbKind.Sqlite);
        Assert.Contains(columns, i => i.Label == "total" && i.Kind == CompletionKind.Column);
    }

    [Fact]
    public async Task ReadingTheCache_RaisesTheSchemaNotification()
    {
        await CacheAndDisconnect();
        var tab = Tab("");
        var raised = new List<string?>();
        tab.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await Cached(tab);

        Assert.Contains(nameof(ScriptTabViewModel.CompletionSchema), raised);
    }

    [Fact]
    public async Task NoCacheEither_ResolvesNothing_AndKeepsTheConnectMessage()
    {
        const string sql = "SELECT * FROM orders";
        var tab = Tab(sql);

        Assert.Null(await Cached(tab));

        Assert.Null(tab.SymbolAt(At(sql, "orders")));
        Assert.StartsWith("Connect to go to definitions", tab.GoToDefinitionDisabledReason(At(sql, "orders")));
    }

    [Fact]
    public async Task WithACache_AKeyword_SaysToPutTheCaretOnAName_NotToConnect()
    {
        await CacheAndDisconnect();
        var tab = Tab("SELECT * FROM orders");
        await Cached(tab);

        Assert.StartsWith("Put the caret on", tab.GoToDefinitionDisabledReason(2));
    }

    // ---- going there ----

    [Fact]
    public async Task CtrlClick_OnACachedTable_ConnectsThenOpensItsData()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT * FROM orders";
        var tab = Tab(sql);
        await Cached(tab);
        Assert.Equal(0, _t.Resolved);

        await tab.GoToDefinitionAsync(At(sql, "orders"), preferData: true);

        Assert.Equal(1, _t.Resolved);   // connected through the usual path
        Assert.Equal(["table orders"], _opened);
    }

    [Fact]
    public async Task TheTableEditor_NeverReceivesAPlaceholder()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT * FROM orders";
        var tab = Tab(sql);
        await Cached(tab);
        var placeholder = tab.SymbolAt(At(sql, "orders"))!.Table!;
        Assert.All(placeholder.Columns, c => Assert.Equal("", c.DataType));

        await tab.GoToDefinitionAsync(At(sql, "orders"));

        Assert.NotNull(_openedInfo);
        Assert.NotSame(placeholder, _openedInfo);
        Assert.Contains(_openedInfo!.Columns, c => c.Name == "customer_id" && c.DataType.Length > 0);
        Assert.NotEmpty(_openedInfo.ForeignKeys);
    }

    [Fact]
    public async Task ACachedColumn_ConnectsThenOpensItsTable()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT total FROM orders";
        var tab = Tab(sql);
        await Cached(tab);

        await tab.GoToDefinitionAsync(At(sql, "total"));

        Assert.Equal(["column orders.total"], _opened);
        Assert.Equal(1, _t.Resolved);
    }

    [Fact]
    public async Task ACachedTable_DroppedMeanwhile_IsReportedAsGone()
    {
        await CacheAndDisconnect();
        _t.Scalar("DROP TABLE scratch; SELECT 0;");   // changed elsewhere after the cache was written
        const string sql = "SELECT * FROM scratch";
        var tab = Tab(sql);
        await Cached(tab);

        await tab.GoToDefinitionAsync(At(sql, "scratch"));

        Assert.Empty(_opened);
        Assert.Contains("no longer exists", _t.Status.Message);
        Assert.Contains("scratch", _t.Status.Message);
    }

    [Fact]
    public async Task ACachedColumn_DroppedMeanwhile_IsReportedAsGone()
    {
        await CacheAndDisconnect();
        _t.Scalar("ALTER TABLE scratch DROP COLUMN note; SELECT 0;");
        const string sql = "SELECT note FROM scratch";
        var tab = Tab(sql);
        await Cached(tab);

        await tab.GoToDefinitionAsync(At(sql, "note"));

        Assert.Empty(_opened);
        Assert.Contains("scratch.note no longer exists", _t.Status.Message);
    }

    // ---- when the cache must not be used ----

    [Fact]
    public async Task ARepointedConnection_IgnoresTheOldCache()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT * FROM orders";
        var repointed = _t.Config with { Database = _t.TempFile("other.db") };
        var tab = Tab(sql, config: repointed);

        Assert.Null(await Cached(tab));

        Assert.Null(tab.SymbolAt(At(sql, "orders")));
        Assert.StartsWith("Connect to go to definitions", tab.GoToDefinitionDisabledReason(At(sql, "orders")));
    }

    [Fact]
    public async Task Cosmetic_ChangesToTheConnection_KeepTheCache()
    {
        await CacheAndDisconnect();
        var renamed = _t.Config with { Name = "Renamed", Folder = "Work", ReadOnly = true };
        var tab = Tab("", config: renamed);

        Assert.NotNull(await Cached(tab));
    }

    [Fact]
    public async Task AfterConnecting_TheLiveSchemaReplacesTheCachedNames()
    {
        await CacheAndDisconnect();
        var tab = Tab("SELECT 1");
        Assert.True((await Cached(tab))!.IsFromCache);

        await tab.RunStatementAsync();   // resolves and keeps the live session

        var live = tab.CompletionSchema!;
        Assert.False(live.IsFromCache);
        var orders = live.Tables.Single(t => t.Ref.Name == "orders");
        Assert.All(orders.Columns, c => Assert.NotEqual("", c.DataType));
    }

    [Fact]
    public async Task AnOpenSession_WinsOverTheCache_AndTheCacheIsNeverRead()
    {
        await CacheAndDisconnect();
        var reads = 0;
        var hooks = _t.Hooks with { LoadCachedSchema = c => { reads++; return _t.Fx.Cache.Load(c); } };
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var tab = _t.Track(new ScriptTabViewModel(_t.Config, session, hooks, 1));

        Assert.False(tab.CompletionSchema!.IsFromCache);

        Assert.Equal(0, reads);
    }

    // ---- reading ----

    [Fact]
    public async Task TheCache_IsNotReadAtConstruction_AndIsReadOncePerConnection()
    {
        await CacheAndDisconnect();
        var reads = 0;
        var hooks = _t.Hooks with { LoadCachedSchema = c => { Interlocked.Increment(ref reads); return _t.Fx.Cache.Load(c); } };

        var tab = Tab("SELECT * FROM orders", hooks);   // a restored tab: nothing is read yet
        Assert.Equal(0, reads);
        Assert.Null(tab.CachedNamesLoadTask);

        await Cached(tab);
        for (var i = 0; i < 50; i++) _ = tab.SymbolAt(At("SELECT * FROM orders", "orders"));   // keystrokes and hovers

        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task ANoCacheResult_IsMemoisedToo()
    {
        var reads = 0;
        var hooks = _t.Hooks with { LoadCachedSchema = c => { Interlocked.Increment(ref reads); return _t.Fx.Cache.Load(c); } };
        var tab = Tab("", hooks);

        await Cached(tab);
        for (var i = 0; i < 20; i++) _ = tab.CompletionSchema;

        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task AClosedTab_ReadsNothing()
    {
        await CacheAndDisconnect();
        var tab = Tab("");
        tab.Close();

        Assert.Null(tab.CompletionSchema);
        Assert.Null(tab.CachedNamesLoadTask);
    }

    [Fact]
    public async Task WithoutTheHook_NothingIsCached()
    {
        await CacheAndDisconnect();
        var tab = Tab("", _t.Hooks with { LoadCachedSchema = null });

        Assert.Null(tab.CompletionSchema);
        Assert.Null(tab.CachedNamesLoadTask);
    }

    // ---- the hover card ----

    [AvaloniaFact]
    public async Task HoverCard_OfACachedTable_ListsColumnNamesWithoutTypes()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT * FROM orders";
        var tab = Tab(sql);
        await Cached(tab);

        var card = SqlHoverCard.Build(tab.SymbolAt(At(sql, "orders")), null)!;
        var texts = card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

        Assert.Contains("customer_id", texts);
        Assert.Contains("3 columns", texts);
        Assert.DoesNotContain("", texts);                        // no blank type cell
        Assert.DoesNotContain(texts, t => t.Contains("()"));      // no empty parentheses
        Assert.DoesNotContain(texts, t => t.Contains("null"));    // nothing claimed about nullability
    }

    [AvaloniaFact]
    public async Task HoverCard_OfACachedColumn_SaysNothingAboutItsType()
    {
        await CacheAndDisconnect();
        const string sql = "SELECT total FROM orders";
        var tab = Tab(sql);
        await Cached(tab);

        var card = SqlHoverCard.Build(tab.SymbolAt(At(sql, "total")), null)!;
        var texts = card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

        Assert.Contains("total", texts);
        Assert.Contains("in orders", texts);
        Assert.DoesNotContain(texts, t => t.Contains("null"));
        Assert.DoesNotContain("", texts);
    }
}
