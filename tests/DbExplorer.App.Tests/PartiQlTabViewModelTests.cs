using DbExplorer.App.ViewModels;
using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;
using DbExplorer.Core.Sessions;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The PartiQL tab: what a run shows, when it asks before a scan, Load more, the live warning and the restore.</summary>
public sealed class PartiQlTabViewModelTests : IDisposable
{
    private const long Gigabyte = 1_073_741_824L;
    private const string Keyed = "SELECT * FROM \"orders\" WHERE pk = 'a'";

    private readonly FakeDocumentClient _client = new();
    private readonly FakeDocumentDriver _driver;
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;
    private int _resolves;

    public PartiQlTabViewModelTests()
    {
        _driver = new FakeDocumentDriver { NewClient = () => _client };
        _fx = new TreeFixture(_ => _driver);
        _conn = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
    }

    public void Dispose()
    {
        _client.DescribeGate.TrySetResult();
        _fx.Dispose();
    }

    private PartiQlTabViewModel Tab(ConnectionConfig? conn = null, ScriptSessionStore? store = null, SavedScript? restored = null) =>
        new(conn ?? _conn, new PartiQlTabHooks(
            (c, ct) =>
            {
                Interlocked.Increment(ref _resolves);
                return _fx.Sessions.GetOrOpenDocumentAsync(c, ct);
            },
            id => _fx.Sessions.FindDocument(id),
            _fx.Dialogs, _fx.Status, store), 1, restored);

    private void Describe(long? size = 0)
    {
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST", null, null, 0, size, null, null, "ACTIVE");
    }

    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attributes) =>
        new(attributes.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private static PartiQlPage Page(string? token, params DocumentItem[] items) => new(items, token, 0.5);

    private async Task<DocumentSession> Connect() => await _fx.Sessions.GetOrOpenDocumentAsync(_conn, CancellationToken.None);

    private static object? Cell(PartiQlResultTab tab, int row, string column)
    {
        var index = tab.Columns.Select(c => c.Name).ToList().IndexOf(column);
        Assert.True(index >= 0, $"no column {column}");
        return tab.Rows[row][index];
    }

    private static PartiQlResultTab Result(PartiQlTabViewModel tab, int at = 0) => Assert.IsType<PartiQlResultTab>(tab.ResultTabs[at]);

    // ---- run ----

    [Fact]
    public async Task Run_OneStatement_ShowsItemsAndHasMore()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")), ("n", new DocNumber("1")))));
        var tab = Tab();
        tab.Text = Keyed;

        await tab.RunScriptCommand.ExecuteAsync(null);

        var result = Result(tab);
        Assert.Single(tab.ResultTabs);
        Assert.False(result.HasError);
        Assert.Single(result.Rows);
        Assert.Equal("a", Cell(result, 0, "pk"));
        Assert.True(result.HasMore);
        Assert.Contains("more available", result.StatusText);
        Assert.Equal(PartiQlRunner.PageSize, _client.PartiQlRequests[0].Limit);
        Assert.False(tab.IsBusy);
        Assert.Same(result, tab.SelectedResultTab);
    }

    [Fact]
    public async Task Run_StatementAtCaret_RunsOnlyThatStatement()
    {
        Describe();
        var tab = Tab();
        tab.Text = Keyed + ";\n\nSELECT * FROM \"orders\" WHERE pk = 'b'";
        tab.CaretOffset = tab.Text.Length - 2;

        await tab.RunStatementCommand.ExecuteAsync(null);

        Assert.Single(_client.PartiQlRequests);
        Assert.Contains("'b'", _client.PartiQlRequests[0].Statement);
    }

    [Fact]
    public async Task Run_Selection_RunsTheSelectedText()
    {
        Describe();
        var tab = Tab();
        tab.Text = Keyed + "; SELECT * FROM \"orders\" WHERE pk = 'b'";
        tab.SelectionStart = 0;
        tab.SelectionLength = Keyed.Length;

        await tab.RunStatementCommand.ExecuteAsync(null);

        Assert.Single(_client.PartiQlRequests);
        Assert.Contains("'a'", _client.PartiQlRequests[0].Statement);
    }

    [Fact]
    public async Task Run_SecondStatementRefused_FirstOkSecondBlockedRunStops()
    {
        Describe();
        var tab = Tab();
        tab.Text = Keyed + ";\n\nDELETE FROM \"orders\" WHERE pk = 'a';\n\nSELECT * FROM \"orders\" WHERE pk = 'c'";

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Equal(2, tab.ResultTabs.Count);
        Assert.False(Result(tab, 0).HasError);
        Assert.True(Result(tab, 1).IsBlocked);
        Assert.True(Result(tab, 1).HasError);
        Assert.StartsWith("Refused:", Result(tab, 1).ErrorText);
        Assert.Single(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Run_ReadOnlyConnection_UsesTheReadOnlyWording()
    {
        Describe();
        var tab = Tab(_conn with { ReadOnly = true });
        tab.Text = "UPDATE \"orders\" SET a = 1 WHERE pk = 'a'";

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Contains("read-only", Result(tab).ErrorText);
        Assert.Empty(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Run_Error_StopsTheRun()
    {
        Describe();
        _client.PartiQlFailure = new InvalidOperationException("PartiQL: bad syntax");
        var tab = Tab();
        tab.Text = Keyed + ";\n\nSELECT * FROM \"orders\" WHERE pk = 'b'";

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Single(tab.ResultTabs);
        Assert.True(Result(tab).HasError);
        Assert.False(Result(tab).IsBlocked);
        Assert.Equal("PartiQL: bad syntax", Result(tab).ErrorText);
        Assert.Single(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Run_Again_ReplacesThePreviousTabs()
    {
        Describe();
        var tab = Tab();
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        var first = tab.ResultTabs[0];

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Single(tab.ResultTabs);
        Assert.NotSame(first, tab.ResultTabs[0]);
    }

    [Fact]
    public async Task Run_ConnectionFails_ErrorTabWithTheStageMessage()
    {
        var failing = new PartiQlTabViewModel(_conn, new PartiQlTabHooks(
            (c, ct) => throw new ConnectionStageException(ConnectionStage.Database, "no route"),
            _ => null, _fx.Dialogs), 1);
        failing.Text = Keyed;

        await failing.RunScriptCommand.ExecuteAsync(null);

        Assert.Single(failing.ResultTabs);
        Assert.Contains("no route", Result(failing).ErrorText);
        Assert.False(failing.IsBusy);
    }

    [Fact]
    public async Task Run_Cancelled_LeavesNoTab()
    {
        Describe();
        _client.DescribeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tab = Tab();
        tab.Text = Keyed;

        var run = tab.RunScriptCommand.ExecuteAsync(null);
        await Task.Delay(200);
        tab.CancelCommand.Execute(null);
        await run;

        Assert.Empty(tab.ResultTabs);
        Assert.False(tab.IsBusy);
        Assert.Empty(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Run_EmptyPageWithToken_KeepsHasMoreAndSaysSo()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1"));
        var tab = Tab();
        tab.Text = Keyed;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.True(Result(tab).HasMore);
        Assert.Contains("No item in this page, but the read is not finished", Result(tab).StatusText);
    }

    [Fact]
    public async Task Run_Cells_MissingIsNullAndNullIsNULL_NumbersUnchanged()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page(null,
            Item(("pk", new DocString("a")), ("big", new DocNumber("12345678901234567890123456789012345678")), ("e", new DocNumber("1E+125"))),
            Item(("pk", new DocString("b")), ("x", new DocNull()))));
        var tab = Tab();
        tab.Text = Keyed;

        await tab.RunScriptCommand.ExecuteAsync(null);

        var r = Result(tab);
        Assert.Equal("12345678901234567890123456789012345678", Cell(r, 0, "big"));
        Assert.Equal("1E+125", Cell(r, 0, "e"));
        Assert.Null(Cell(r, 1, "big"));
        Assert.Equal("NULL", Cell(r, 1, "x"));
        Assert.Equal("pk", r.Columns[0].Name);
    }

    // ---- scan confirmation ----

    [Fact]
    public async Task Scan_BigTable_AsksOnceWithTheGuardMessage()
    {
        Describe(100 * Gigabyte);
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\"";

        await tab.RunScriptCommand.ExecuteAsync(null);

        var asked = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal("Scan table", asked.Title);
        Assert.Equal(ScanGuard.ConfirmMessage("orders", 100 * Gigabyte, null), asked.Message);
        Assert.Equal(DialogTone.Danger, asked.Tone);
        Assert.Single(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Scan_Declined_StopsWithNotRun()
    {
        Describe(100 * Gigabyte);
        _fx.Dialogs.ConfirmResult = false;
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\";\n\n" + Keyed;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Single(tab.ResultTabs);
        Assert.Equal("Not run: the scan was not confirmed.", Result(tab).ErrorText);
        Assert.Empty(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Scan_SmallTableKeyedOrUnknown_AsksNothing()
    {
        Describe(1024);
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\"";
        await tab.RunScriptCommand.ExecuteAsync(null);
        Describe(100 * Gigabyte);
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        _client.DescribeFailure = new InvalidOperationException("no");
        tab.Text = "SELECT * FROM \"other\"";
        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(3, _client.PartiQlRequests.Count);
    }

    [Fact]
    public async Task Scan_LoadMore_NeverAsksAgain()
    {
        Describe(100 * Gigabyte);
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")))));
        _client.PartiQlPages.Enqueue(Page(null, Item(("pk", new DocString("b")))));
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\"";
        await tab.RunScriptCommand.ExecuteAsync(null);

        await Result(tab).LoadMoreCommand.ExecuteAsync(null);

        Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(2, _client.PartiQlRequests.Count);
    }

    // ---- load more ----

    [Fact]
    public async Task LoadMore_AppendsRowsAndFinishesOnNullToken()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")))));
        _client.PartiQlPages.Enqueue(Page(null, Item(("pk", new DocString("b")), ("late", new DocString("x")))));
        var tab = Tab();
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        var result = Result(tab);

        await result.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal("t1", _client.PartiQlRequests[1].NextToken);
        Assert.Equal(2, result.Rows.Count);
        Assert.False(result.HasMore);
        Assert.Equal(["pk", "late"], result.Columns.Select(c => c.Name).ToArray());   // grown, not reordered
        Assert.Null(Cell(result, 0, "late"));
        Assert.Equal("x", Cell(result, 1, "late"));
        Assert.DoesNotContain("more available", result.StatusText);
    }

    [Fact]
    public async Task LoadMore_TwiceQuickly_SendsOneRequest()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")))));
        _client.PartiQlPages.Enqueue(Page(null, Item(("pk", new DocString("b")))));
        var tab = Tab();
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        var result = Result(tab);

        var first = result.LoadMoreCommand.ExecuteAsync(null);
        var second = result.LoadMoreCommand.ExecuteAsync(null);
        await Task.WhenAll(first, second);

        Assert.Equal(2, _client.PartiQlRequests.Count);
        Assert.Equal(2, result.Rows.Count);
    }

    [Fact]
    public async Task LoadMore_StaleToken_KeepsRowsAndReportsTheError()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")))));
        var tab = Tab();
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        var result = Result(tab);
        _client.PartiQlFailure = new InvalidOperationException("PartiQL: bad token");

        await result.LoadMoreCommand.ExecuteAsync(null);

        Assert.Single(result.Rows);
        Assert.Contains("bad token", result.StatusText);
        Assert.False(result.IsLoadingMore);
    }

    [Fact]
    public async Task LoadMore_SessionClosed_IsANoOpWithAStatusMessage()
    {
        Describe();
        _client.PartiQlPages.Enqueue(Page("t1", Item(("pk", new DocString("a")))));
        var tab = Tab();
        tab.Text = Keyed;
        await tab.RunScriptCommand.ExecuteAsync(null);
        _fx.Sessions.Close(_conn.Id);

        await Result(tab).LoadMoreCommand.ExecuteAsync(null);

        Assert.Single(_client.PartiQlRequests);
        Assert.Contains("closed", _fx.Status.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---- live scan warning ----

    private const string WarningText = "This SELECT has no condition on the partition key: it scans the whole table.";

    [Fact]
    public async Task Warning_ScanWithCachedDescription_SetsTheExactText_ClearedWhenKeyed()
    {
        Describe();
        var session = await Connect();
        await session.DescribeAsync("orders", CancellationToken.None);
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\"";

        tab.UpdateScanWarning();
        Assert.Equal(WarningText, tab.ScanWarning);

        tab.Text = Keyed;
        tab.UpdateScanWarning();
        Assert.Null(tab.ScanWarning);
    }

    [Fact]
    public async Task Warning_NoCachedDescriptionOrNoSession_IsNullAndNothingIsFetched()
    {
        var tab = Tab();
        tab.Text = "SELECT * FROM \"orders\"";
        tab.UpdateScanWarning();   // no session at all
        Assert.Null(tab.ScanWarning);

        await Connect();           // a session, but nothing described
        var before = _resolves;
        tab.UpdateScanWarning();
        Assert.Null(tab.ScanWarning);
        Assert.Empty(_client.Described);
        Assert.Equal(before, _resolves);
        Assert.Equal(0, _resolves);
    }

    [Fact]
    public async Task Warning_NotASelect_IsNull()
    {
        Describe();
        var session = await Connect();
        await session.DescribeAsync("orders", CancellationToken.None);
        var tab = Tab();
        tab.Text = "DELETE FROM \"orders\"";

        tab.UpdateScanWarning();

        Assert.Null(tab.ScanWarning);
    }

    [Fact]
    public async Task Completion_NeverResolvesASession()
    {
        await Connect();
        var tab = Tab();
        tab.Text = "SELECT * FROM \"";

        var items = tab.Complete(tab.Text.Length);

        Assert.NotEmpty(items);
        Assert.Equal(0, _resolves);
        Assert.Empty(_client.Described);
    }

    // ---- restore and persistence ----

    [Fact]
    public void Restore_KeepsTextAndDoesNotConnectOrRun()
    {
        var id = Guid.NewGuid();
        var tab = Tab(restored: new SavedScript(id, _conn.Id, "SELECT 1", null));

        Assert.Equal("SELECT 1", tab.Text);
        Assert.Equal(id, tab.Id);
        Assert.Empty(tab.ResultTabs);
        Assert.Equal(0, _resolves);
    }

    [Fact]
    public void Persist_TextSurvivesThroughTheStore()
    {
        var store = new ScriptSessionStore(Path.Combine(_fx.Dir, "scripts"));
        var tab = Tab(store: store);
        tab.Text = Keyed;

        tab.FlushPersist();

        var saved = Assert.Single(store.LoadAll());
        Assert.Equal(tab.Id, saved.TabId);
        Assert.Equal(tab.Text, saved.Text);
        Assert.Null(saved.FilePath);

        tab.Text = "";
        tab.FlushPersist();
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Title_IsPartiQlWithItsNumber() => Assert.Equal("PartiQL 1", Tab().Title);

    // ---- writes ----

    private const string Update = "UPDATE \"orders\" SET a = 1 WHERE pk = 'a'";
    private const string Delete = "DELETE FROM \"orders\" WHERE pk = 'b'";
    private const string Insert = "INSERT INTO \"orders\" VALUE {'pk': 'c'}";

    private readonly FakeProductionDialogs _prod = new() { Confirm = true };

    private PartiQlTabViewModel WritingTab(ConnectionConfig? conn = null, bool editing = true) =>
        new(conn ?? _conn, new PartiQlTabHooks(
            // Like the shell: the live session as it is (its config may be newer than the tab's), opened only when absent.
            async (c, ct) => _fx.Sessions.FindDocument(c.Id) ?? await _fx.Sessions.GetOrOpenDocumentAsync(c, ct),
            id => _fx.Sessions.FindDocument(id),
            _fx.Dialogs, _fx.Status, null, new DocumentWriteGate(new ProductionGuard(_prod)), _ => editing), 1);

    private ConnectionConfig Production => _conn with { Environment = DbEnvironment.Production };

    [Fact]
    public async Task Write_OnDevelopment_RunsWithoutADialog_AndShowsOneLine()
    {
        Describe();
        _client.PartiQlPages.Enqueue(new PartiQlPage([], null, 2.0));
        var tab = WritingTab();
        tab.Text = Update;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_prod.Requests);
        Assert.Equal(Update, Assert.Single(_client.PartiQlRequests).Statement);
        var result = Result(tab);
        Assert.False(result.HasError);
        Assert.False(result.HasMore);
        Assert.Empty(result.Rows);
        Assert.StartsWith("Done · ", result.StatusText);
        Assert.EndsWith(" · 2 WCU", result.StatusText);
    }

    [Fact]
    public async Task Write_OnProduction_AsksOnce_ForARunOfThree_BeforeAnythingRuns()
    {
        Describe();
        var tab = WritingTab(Production);
        tab.Text = $"SELECT * FROM \"orders\" WHERE pk = 'a'; {Update}; {Delete}; {Insert}";

        await tab.RunScriptCommand.ExecuteAsync(null);

        var request = Assert.Single(_prod.Requests);
        Assert.Equal("Run 3 PartiQL statements that write", request.Action);
        Assert.Equal([Update, Delete, Insert], request.Items);
        Assert.Equal(4, _client.PartiQlRequests.Count);
    }

    [Fact]
    public async Task Write_OnProduction_Declined_RunsNothing()
    {
        Describe();
        _prod.Confirm = false;
        var tab = WritingTab(Production);
        tab.Text = $"SELECT * FROM \"orders\" WHERE pk = 'a'; {Update}";

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_client.PartiQlRequests);
        var result = Result(tab);
        Assert.True(result.IsNotRun);
        Assert.Equal("Not run: the write was not confirmed.", result.ErrorText);
    }

    [Fact]
    public async Task Write_ReadOnlyFlippedAfterTheTabOpened_Refuses_WithoutAsking()
    {
        Describe();
        var tab = WritingTab(Production);
        var session = await _fx.Sessions.GetOrOpenDocumentAsync(Production, CancellationToken.None);
        session.UpdateConfig(session.Config with { ReadOnly = true });
        tab.Text = Delete;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_prod.Requests);
        Assert.Empty(_client.PartiQlRequests);
        var result = Result(tab);
        Assert.True(result.IsBlocked);
        Assert.Equal("Refused: this connection is read-only, only SELECT and EXISTS statements run.", result.ErrorText);
    }

    [Fact]
    public async Task Write_ProductionFlippedAfterTheTabOpened_Asks()
    {
        Describe();
        var tab = WritingTab();
        var session = await _fx.Sessions.GetOrOpenDocumentAsync(_conn, CancellationToken.None);
        session.UpdateConfig(session.Config with { Environment = DbEnvironment.Production });
        tab.Text = Update;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Single(_prod.Requests);
        Assert.Single(_client.PartiQlRequests);
    }

    [Fact]
    public async Task Write_WithoutFullKey_IsRefused_AndNotAsked()
    {
        Describe();
        var tab = WritingTab(Production);
        tab.Text = "DELETE FROM \"orders\" WHERE a = 1";

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_prod.Requests);
        Assert.Empty(_client.PartiQlRequests);
        Assert.StartsWith("Refused: UPDATE and DELETE need the full primary key", Result(tab).ErrorText);
    }

    [Fact]
    public async Task Write_DescribedWithDescribeAsync_AndNotByTheLiveWarning()
    {
        Describe();
        var tab = WritingTab();
        tab.Text = Update;
        tab.UpdateScanWarning();
        Assert.Empty(_client.Described);

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Equal(["orders"], _client.Described);
    }

    [Fact]
    public async Task Write_WhileEditingIsOff_Refuses_LikeReadOnly()
    {
        Describe();
        var tab = WritingTab(editing: false);
        tab.Text = Update;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_prod.Requests);
        Assert.Empty(_client.PartiQlRequests);
        Assert.Equal("Refused: this connection is read-only, only SELECT and EXISTS statements run.", Result(tab).ErrorText);
    }

    [Fact]
    public async Task Write_WithTheDefaultHooks_StaysRefused_WhileTheCapabilityIsDark()
    {
        Describe();
        var tab = Tab();
        tab.Text = Delete;

        await tab.RunScriptCommand.ExecuteAsync(null);

        Assert.Empty(_client.PartiQlRequests);
        Assert.True(Result(tab).IsBlocked);
    }
}
