using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The document tab: what it reads, when it asks before a Scan, how it pages, and what it says when a read fails.</summary>
public sealed class DocumentTabViewModelTests : IDisposable
{
    private const long Megabyte = 1_048_576L;

    private readonly FakeDocumentClient _client = new();
    private readonly FakeDocumentDriver _driver;
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;

    public DocumentTabViewModelTests()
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
        _client.ReadGate.TrySetResult();
        _client.DescribeGate.TrySetResult();
        _fx.Dispose();
    }

    // ---- helpers ----

    private DocumentTabViewModel Tab(DocumentQuerySpec? spec = null, bool restored = false) =>
        new(_conn, "orders", new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status), spec, restored);

    private void Describe(string pkType = "S", long? size = 0, long? count = 0, string? sortKey = "sk")
    {
        List<KeyAttribute> keys = [new KeyAttribute("pk", pkType, KeyRole.Partition)];
        if (sortKey != null) keys.Add(new KeyAttribute(sortKey, "N", KeyRole.Sort));
        _client.Descriptions["orders"] = new TableDescription(
            "orders", keys, [], "PAY_PER_REQUEST", null, null, count, size, null, null, "ACTIVE");
    }

    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attributes) =>
        new(attributes.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private static DocumentCursor Cursor(string pk) => new([new KeyValuePair<string, DocumentValue>("pk", new DocString(pk))]);

    private static DocumentPage Page(IReadOnlyList<DocumentItem> items, string? next = null, int? scanned = null, double? rcu = null) =>
        new(items, next is null ? null : Cursor(next), scanned ?? items.Count, rcu);

    private static DocumentQuerySpec Query(string partition, params DocumentFilterSpec[] filters) => new(null, partition, null, filters);

    private List<DocumentPageRequest> Requests
    {
        get { lock (_client.Requests) return [.. _client.Requests]; }
    }

    private int DescribeCount
    {
        get { lock (_client.Described) return _client.Described.Count; }
    }

    private static object? Cell(DocumentTabViewModel tab, int row, string column)
    {
        var index = tab.GridColumns.Select(c => c.Name).ToList().IndexOf(column);
        Assert.True(index >= 0, $"no column {column}");
        return tab.Rows[row].Values[index];
    }

    // ---- loading ----

    [Fact]
    public async Task Load_Scan_ShowsRowsAndColumns()
    {
        Describe();
        _client.Pages[""] = Page([
            Item(("name", new DocString("x")), ("pk", new DocString("a")), ("sk", new DocNumber("1"))),
            Item(("pk", new DocString("b")), ("sk", new DocNumber("2")), ("extra", new DocString("y"))),
        ]);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Null(tab.ErrorMessage);
        Assert.Equal(["pk", "sk", "name", "extra"], tab.GridColumns.Select(c => c.Name));
        Assert.Equal(["S", "N", "", ""], tab.GridColumns.Select(c => c.TypeName));
        Assert.Equal([true, true, false, false], tab.GridColumns.Select(c => c.IsPrimaryKey));
        Assert.Equal(2, tab.Rows.Count);
        Assert.Equal(2, tab.Items.Count);
        Assert.Equal("a", Cell(tab, 0, "pk"));
        Assert.Equal("x", Cell(tab, 0, "name"));
        Assert.Equal("y", Cell(tab, 1, "extra"));
        Assert.Equal("Scan", tab.ModeText);
        Assert.Equal("orders", tab.Title);
        var request = Assert.Single(Requests);
        Assert.Equal(100, request.Limit);
        Assert.Null(request.Key);
        Assert.Null(request.Cursor);
        Assert.Equal("orders", request.Table);
        Assert.False(tab.NotLoaded);
        Assert.False(tab.IsLoading);
        Assert.Equal(["orders"], tab.IndexChoices);
    }

    [Fact]
    public async Task Load_Query_WhenThePartitionIsSet()
    {
        Describe();
        _client.Pages[""] = Page([Item(("pk", new DocString("a")), ("sk", new DocNumber("1"))), Item(("pk", new DocString("a")), ("sk", new DocNumber("2")))]);
        var tab = Tab(Query("a"));

        await tab.ApplyAsync();

        Assert.Equal("Query on pk", tab.ModeText);
        Assert.Equal("2 items so far", tab.TotalText);
        var request = Assert.Single(Requests);
        Assert.Equal("pk", request.Key!.PartitionName);
        Assert.Equal(new DocString("a"), request.Key.PartitionValue);
    }

    [Fact]
    public async Task Cells_MissingIsEmpty_NullIsNull_SummariesForNested()
    {
        Describe(sortKey: null);
        var map = new DocMap([new("a", new DocNumber("1")), new("b", new DocNumber("2")), new("c", new DocNumber("3"))]);
        var list = new DocList(Enumerable.Range(0, 5).Select(i => (DocumentValue)new DocNumber(i.ToString())).ToList());
        _client.Pages[""] = Page([
            Item(("pk", new DocString("a")), ("gone", new DocNull()), ("m", map), ("l", list), ("b", new DocBinary(new byte[12]))),
            Item(("pk", new DocString("b")), ("only2", new DocString("z"))),
        ]);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Equal("", Cell(tab, 0, "only2"));
        Assert.Null(Cell(tab, 0, "gone"));
        Assert.Equal("{3 fields}", Cell(tab, 0, "m"));
        Assert.Equal("[5]", Cell(tab, 0, "l"));
        Assert.Equal("<binary 12 bytes>", Cell(tab, 0, "b"));
        Assert.Equal("", Cell(tab, 1, "gone"));
    }

    [Fact]
    public async Task Cells_AreOneLine_ControlCharactersBecomeSpaces()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")), ("note", new DocString("one\r\ntwo\tthree\nfour")))]);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Equal("one  two three four", Cell(tab, 0, "note"));
        // The item itself keeps the full text for the viewer.
        Assert.True(tab.Items[0].TryGet("note", out var full));
        Assert.Equal(new DocString("one\r\ntwo\tthree\nfour"), full);
    }

    // ---- paging ----

    private void ThreePages()
    {
        _client.Pages[""] = Page([Item(("pk", new DocString("p1")))], next: "p2");
        _client.Pages["p2"] = Page([Item(("pk", new DocString("p2")), ("late", new DocString("l")))], next: "p3");
        _client.Pages["p3"] = Page([Item(("pk", new DocString("p3")))]);
    }

    [Fact]
    public async Task Paging_NextPreviousFollowTheCursorStack()
    {
        Describe(sortKey: null);
        ThreePages();
        var tab = Tab();

        await tab.ApplyAsync();
        Assert.Equal(1, tab.PageNumber);
        Assert.True(tab.CanNext);
        Assert.False(tab.CanPrevious);

        await tab.NextPageAsync();
        Assert.Equal(2, tab.PageNumber);
        Assert.Equal("p2", Cell(tab, 0, "pk"));
        Assert.True(tab.CanPrevious);

        await tab.NextPageAsync();
        Assert.Equal(3, tab.PageNumber);
        Assert.False(tab.CanNext);
        Assert.Equal("p3", Cell(tab, 0, "pk"));
        Assert.Single(tab.Rows);   // replaced, not appended
        Assert.Contains("late", tab.GridColumns.Select(c => c.Name));   // columns accumulate

        await tab.PreviousPageAsync();
        Assert.Equal(2, tab.PageNumber);
        Assert.Equal("p2", Cell(tab, 0, "pk"));
        Assert.True(tab.CanNext);

        Assert.Equal(["", "p2", "p3", "p2"], Requests.Select(r => FakeDocumentClient.CursorKey(r.Cursor)));
    }

    [Fact]
    public async Task Paging_AFailedNext_MovesTheCursorStackBack()
    {
        Describe(sortKey: null);
        ThreePages();
        var tab = Tab();
        await tab.ApplyAsync();

        _client.ReadFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "throttled.");
        await tab.NextPageAsync();
        Assert.Equal(1, tab.PageNumber);
        Assert.False(tab.CanPrevious);

        _client.ReadFailure = null;
        await tab.NextPageAsync();

        Assert.Equal(["", "p2", "p2"], Requests.Select(r => FakeDocumentClient.CursorKey(r.Cursor)));
        Assert.Equal(2, tab.PageNumber);
        Assert.Equal("p2", Cell(tab, 0, "pk"));
    }

    /// <summary>
    /// Runs posted continuations on the test thread only when asked, like a busy UI thread: a read can land after a newer
    /// load has already started and stopped.
    /// </summary>
    private sealed class QueueContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public int Pending => _queue.Count;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public void RunUntil(Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!task.IsCompleted)
            {
                Assert.True(DateTime.UtcNow < until, "The task did not end.");
                if (_queue.TryTake(out var work, 10)) work.Callback(work.State);
            }
            task.GetAwaiter().GetResult();
        }

        public void WaitForPost()
        {
            for (var i = 0; Pending == 0; i++)
            {
                Assert.True(i < 500, "Nothing was posted.");
                Thread.Sleep(10);
            }
        }
    }

    [Fact]
    public void Paging_ANextThatLandsAfterANewerReadStopped_MovesTheCursorStackBack()
    {
        var previous = SynchronizationContext.Current;
        var context = new QueueContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Describe(pkType: "N", sortKey: null);
            ThreePages();
            var tab = Tab();
            context.RunUntil(tab.ApplyAsync());

            _client.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _client.ReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var next = tab.NextPageAsync();   // the cursor stack moves to page 2 now
            Assert.True(_client.ReadEntered.Task.Wait(TimeSpan.FromSeconds(10)));
            _client.ReadGate.SetResult();
            context.WaitForPost();            // page 2 has landed; its continuation waits for the "UI thread"

            tab.PartitionText = "abc";        // not a number: the planner stops this Read before any cursor move
            context.RunUntil(tab.ApplyAsync());
            context.RunUntil(next);
            Assert.True(tab.FieldErrors.ContainsKey("Partition"));
            Assert.Equal(1, tab.PageNumber);
            Assert.False(tab.CanPrevious);

            context.RunUntil(tab.NextPageAsync());

            Assert.Equal(["", "p2", "p2"], Requests.Select(r => FakeDocumentClient.CursorKey(r.Cursor)));
            Assert.Equal(2, tab.PageNumber);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public async Task Paging_NeverAsksTheGuard()
    {
        Describe(sortKey: null, size: 200 * Megabyte);
        ThreePages();
        var tab = Tab();

        await tab.ApplyAsync();
        await tab.NextPageAsync();
        await tab.NextPageAsync();
        await tab.PreviousPageAsync();
        await tab.PreviousPageAsync();

        Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(1, tab.PageNumber);
        Assert.Equal(5, Requests.Count);
    }

    [Fact]
    public async Task Query_TotalCountsThePagesReadSincePageOne()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a"))), Item(("pk", new DocString("a")))], next: "p2");
        _client.Pages["p2"] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab(Query("a"));

        await tab.ApplyAsync();
        await tab.NextPageAsync();
        Assert.Equal("3 items so far", tab.TotalText);

        await tab.PreviousPageAsync();
        Assert.Equal("2 items so far", tab.TotalText);
    }

    // ---- the Scan guard ----

    [Fact]
    public async Task Guard_BigScan_AsksOnce_AndCancelDoesNotRead()
    {
        Describe(size: 200 * Megabyte);
        _fx.Dialogs.ConfirmResult = false;
        var tab = Tab();

        await tab.ApplyAsync();

        var asked = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal("Scan table", asked.Title);
        Assert.Equal("Scan", asked.ConfirmText);
        Assert.Equal(DialogTone.Danger, asked.Tone);
        Assert.Equal(ScanGuard.ConfirmMessage("orders", 200 * Megabyte), asked.Message);
        Assert.Empty(Requests);
        Assert.Empty(tab.Rows);
        Assert.Equal("Scan cancelled.", tab.StatusText);
        Assert.Null(tab.ErrorMessage);
    }

    [Fact]
    public async Task Guard_Declined_LeavesThePreviousRows()
    {
        Describe(size: 200 * Megabyte);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab();
        await tab.ApplyAsync();

        _fx.Dialogs.ConfirmResult = false;
        await tab.ApplyAsync();

        Assert.Single(Requests);
        Assert.Single(tab.Rows);
        Assert.Equal("Scan cancelled.", tab.StatusText);
    }

    [Fact]
    public async Task Guard_Confirmed_Reads()
    {
        Describe(size: 200 * Megabyte);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Single(Requests);
        Assert.Single(tab.Rows);
    }

    [Fact]
    public async Task Guard_SmallTable_NoDialog()
    {
        Describe(size: 50 * Megabyte);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        Assert.Single(Requests);
    }

    [Fact]
    public async Task Guard_Query_NoDialog()
    {
        Describe(size: 200 * Megabyte);
        var tab = Tab(Query("a"));

        await tab.ApplyAsync();

        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        Assert.Single(Requests);
    }

    private void DescribeWithIndex(long? tableSize, long? tableCount, long? indexSize, long? indexCount)
    {
        var index = new IndexDescription(
            "byStatus", IndexKind.Global, [new KeyAttribute("status", "S", KeyRole.Partition)], "ALL", indexCount, indexSize);
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [index], "PAY_PER_REQUEST", null, null, tableCount, tableSize,
            null, null, "ACTIVE");
    }

    [Fact]
    public async Task Guard_IndexScan_AsksWithTheIndexSize()
    {
        DescribeWithIndex(tableSize: 10 * Megabyte, tableCount: 5, indexSize: 300 * Megabyte, indexCount: 1_200);
        var tab = Tab(new DocumentQuerySpec("byStatus", "", null, []));

        await tab.ApplyAsync();

        var asked = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(ScanGuard.ConfirmMessage("orders", 300 * Megabyte, "byStatus"), asked.Message);
        Assert.StartsWith("Scan the whole index \"byStatus\" of table \"orders\"?", asked.Message);
        Assert.Equal("about 1,200 (AWS estimate)", tab.TotalText);
    }

    [Fact]
    public async Task Guard_IndexScan_SmallIndexOfABigTable_DoesNotAsk()
    {
        DescribeWithIndex(tableSize: 300 * Megabyte, tableCount: 5, indexSize: 1 * Megabyte, indexCount: 3);
        var tab = Tab(new DocumentQuerySpec("byStatus", "", null, []));

        await tab.ApplyAsync();

        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        Assert.Single(Requests);
        Assert.Equal("about 3 (AWS estimate)", tab.TotalText);
    }

    [Fact]
    public async Task Guard_IndexScan_UnknownIndexSize_FallsBackToTheTable()
    {
        DescribeWithIndex(tableSize: 300 * Megabyte, tableCount: 7, indexSize: null, indexCount: null);
        var tab = Tab(new DocumentQuerySpec("byStatus", "", null, []));

        await tab.ApplyAsync();

        var asked = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(ScanGuard.ConfirmMessage("orders", 300 * Megabyte, "byStatus"), asked.Message);
        Assert.Equal("about 7 (AWS estimate)", tab.TotalText);
    }

    [Fact]
    public async Task Guard_AsksAgainOnRefresh()
    {
        Describe(size: 200 * Megabyte);
        var tab = Tab();

        await tab.ApplyAsync();
        await tab.RefreshAsync();

        Assert.Equal(2, _fx.Dialogs.ConfirmRequests.Count);
        Assert.Equal(2, Requests.Count);
    }

    // ---- short pages, totals, status ----

    [Fact]
    public async Task EmptyPageWithACursor_KeepsNextEnabled_AndSaysSo()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([], next: "p2", scanned: 100);
        var tab = Tab(new DocumentQuerySpec(null, "", null, [new DocumentFilterSpec("status", FilterOp.Eq, "open", "S")]));

        await tab.ApplyAsync();

        Assert.Empty(tab.Rows);
        Assert.True(tab.CanNext);
        Assert.Equal("No matches on this page, but the read is not finished: press Next to keep reading.", tab.PageHint);
    }

    [Fact]
    public async Task ShortPageWithACursor_SaysTheFilterRunsAfterReading()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))], next: "p2", scanned: 100);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.True(tab.CanNext);
        Assert.Equal("This page is short: the filter is applied after reading.", tab.PageHint);
    }

    [Fact]
    public async Task EmptyPageWithoutACursor_SaysNoItems()
    {
        Describe(sortKey: null);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.False(tab.CanNext);
        Assert.Equal("No items", tab.PageHint);
    }

    [Fact]
    public async Task Totals_ScanUsesTheDescribeEstimate()
    {
        Describe(count: 1_234_000);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Equal("about 1,234,000 (AWS estimate)", tab.TotalText);
    }

    [Fact]
    public async Task Status_ShowsReadAndReturned_WhenFiltered()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a"))), Item(("pk", new DocString("b")))], scanned: 40);
        var tab = Tab(new DocumentQuerySpec(null, "", null, [new DocumentFilterSpec("status", FilterOp.Eq, "open", "S")]));

        await tab.ApplyAsync();

        Assert.Contains("Scan", tab.StatusText);
        Assert.Contains("page 1", tab.StatusText);
        Assert.Contains("2 items", tab.StatusText);
        Assert.Contains("read 40, returned 2", tab.StatusText);
    }

    [Fact]
    public async Task Status_WithoutAFilter_DoesNotShowRead()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.DoesNotContain("read ", tab.StatusText);
        Assert.DoesNotContain("RCU", tab.StatusText);
    }

    [Fact]
    public async Task Status_ShowsConsumedCapacity()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))], rcu: 2.5);
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Contains("2.5 RCU", tab.StatusText);
    }

    // ---- input errors ----

    [Fact]
    public async Task InvalidInput_ShowsFieldErrors_AndSendsNothing()
    {
        Describe(pkType: "N", sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocNumber("1")))]);
        var tab = Tab();
        await tab.ApplyAsync();
        Assert.Single(Requests);

        tab.PartitionText = "abc";
        await tab.ApplyAsync();

        Assert.True(tab.FieldErrors.ContainsKey("Partition"));
        Assert.Single(Requests);
        Assert.Single(tab.Rows);

        tab.PartitionText = "1";
        await tab.ApplyAsync();
        Assert.Empty(tab.FieldErrors);
        Assert.Equal(2, Requests.Count);
    }

    [Fact]
    public async Task InvalidInput_ClearsTheBannerOfAnEarlierFailure()
    {
        Describe(pkType: "N", sortKey: null);
        var tab = Tab();
        _client.ReadFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "throttled.");
        await tab.ApplyAsync();
        Assert.NotNull(tab.ErrorMessage);

        tab.PartitionText = "abc";
        await tab.ApplyAsync();

        Assert.True(tab.FieldErrors.ContainsKey("Partition"));
        Assert.Null(tab.ErrorMessage);
    }

    [Fact]
    public async Task DeclinedScan_ClearsTheBannerOfAnEarlierFailure()
    {
        Describe(size: 200 * Megabyte);
        var tab = Tab();
        _client.ReadFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "throttled.");
        await tab.ApplyAsync();
        Assert.NotNull(tab.ErrorMessage);

        _fx.Dialogs.ConfirmResult = false;
        await tab.ApplyAsync();

        Assert.Equal("Scan cancelled.", tab.StatusText);
        Assert.Null(tab.ErrorMessage);
    }

    [Fact]
    public async Task InvalidFilter_PutsTheErrorOnItsEditor()
    {
        Describe(sortKey: null);
        var tab = Tab();
        tab.Filters.Add(new DocumentFilterEditor { Name = "qty", Op = FilterOp.Gt, Value = "many", Type = "N" });

        await tab.ApplyAsync();

        Assert.True(tab.FieldErrors.ContainsKey("Filter0"));
        Assert.NotNull(tab.Filters[0].Error);
        Assert.Empty(Requests);
    }

    // ---- failures ----

    [Fact]
    public async Task Load_TableNotFound_ShowsTheMessage_AndKeepsDescriptionNull()
    {
        _client.DescribeFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "Table orders was not found.");
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Equal("DynamoDB request: Table orders was not found.", tab.ErrorMessage);
        Assert.Null(tab.Description);
        Assert.Empty(Requests);
        Assert.False(tab.NotLoaded);
        Assert.False(tab.IsLoading);
    }

    [Fact]
    public async Task Load_DescribeDenied_ShowsThePermission_AndRefreshRetries()
    {
        Describe(sortKey: null);
        _client.DescribeFailure = new ConnectionStageException(ConnectionStage.AwsPermission, "not allowed to describe orders.");
        var tab = Tab();

        await tab.ApplyAsync();
        Assert.Equal("AWS permission: not allowed to describe orders.", tab.ErrorMessage);
        Assert.Null(tab.Description);

        _client.DescribeFailure = null;
        await tab.RefreshAsync();

        Assert.Null(tab.ErrorMessage);
        Assert.NotNull(tab.Description);
        Assert.Single(Requests);
    }

    [Fact]
    public async Task Load_ReadFails_KeepsPreviousRows_AndShowsTheStageMessage()
    {
        Describe(sortKey: null);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab();
        await tab.ApplyAsync();

        _client.ReadFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "throttled.");
        await tab.ApplyAsync();

        Assert.Equal("DynamoDB request: throttled.", tab.ErrorMessage);
        Assert.Single(tab.Rows);
        Assert.False(tab.NotLoaded);
    }

    [Fact]
    public async Task Load_SessionClosedMidFlight_ShowsTheReconnectMessage()
    {
        Describe(sortKey: null);
        _client.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tab = Tab();

        var load = tab.ApplyAsync();
        await _client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _client.ReadFailure = new ObjectDisposedException("session");
        _client.ReadGate.SetResult();
        await load;

        Assert.Equal("The connection was closed. Press F5 to reconnect and read again.", tab.ErrorMessage);
    }

    [Fact]
    public async Task Load_SessionClosedDuringDescribe_ShowsTheReconnectMessage()
    {
        Describe(sortKey: null);
        _client.DescribeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tab = Tab();

        var load = tab.ApplyAsync();
        for (var i = 0; DescribeCount == 0; i++)
        {
            Assert.True(i < 500, "The describe call never reached the client.");
            await Task.Delay(10);
        }
        _fx.Sessions.Close(_conn.Id);   // cancels the session's shared describe request
        await load.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("The connection was closed. Press F5 to reconnect and read again.", tab.ErrorMessage);
        Assert.Empty(Requests);
        Assert.False(tab.IsLoading);
    }

    [Fact]
    public async Task Load_ConnectionCannotOpen_ShowsTheStageMessage()
    {
        _driver.NewClient = () => new FakeDocumentClient { ListFailure = new ConnectionStageException(ConnectionStage.AwsCredentials, "the SSO session expired.") };
        var tab = Tab();

        await tab.ApplyAsync();

        Assert.Equal("AWS credentials: the SSO session expired.", tab.ErrorMessage);
    }

    // ---- concurrency and lifetime ----

    [Fact]
    public async Task NewerLoad_CancelsTheOlder_AndDropsItsResult()
    {
        Describe(sortKey: null);
        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.ReadGate = firstGate;
        _client.Pages[""] = Page([Item(("pk", new DocString("new")))]);
        var tab = Tab();

        var first = tab.ApplyAsync();
        await _client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        released.SetResult();
        _client.ReadGate = released;
        tab.PartitionText = "new";
        await tab.ApplyAsync();

        // The older load stops waiting at once: its read was cancelled.
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("new", Cell(tab, 0, "pk"));
        Assert.Equal("Query on pk", tab.ModeText);

        // Its answer arriving later changes nothing.
        _client.Pages[""] = Page([Item(("pk", new DocString("old"))), Item(("pk", new DocString("old2")))]);
        firstGate.SetResult();
        await Task.Delay(50);
        Assert.Single(tab.Rows);
        Assert.Equal("new", Cell(tab, 0, "pk"));
        Assert.Null(tab.ErrorMessage);
        Assert.False(tab.IsLoading);
    }

    [Fact]
    public async Task Restored_DoesNotConnectDescribeOrRead_UntilRefresh()
    {
        Describe(sortKey: null);
        var tab = Tab(Query("a"), restored: true);

        Assert.True(tab.NotLoaded);
        Assert.Equal("Not loaded. Press F5 to read.", tab.StatusText);
        Assert.Equal("a", tab.PartitionText);

        await tab.EnsureLoadedAsync();   // what the shell calls when the tab is selected
        Assert.Empty(_driver.Clients);
        Assert.Equal(0, DescribeCount);
        Assert.Empty(Requests);
        Assert.True(tab.NotLoaded);

        await tab.RefreshAsync();
        Assert.Single(_driver.Clients);
        Assert.Equal(1, DescribeCount);
        Assert.Single(Requests);
        Assert.False(tab.NotLoaded);
    }

    [Fact]
    public async Task Fresh_EnsureLoaded_LoadsOnce()
    {
        Describe(sortKey: null);
        var tab = Tab();

        await tab.EnsureLoadedAsync();
        await tab.EnsureLoadedAsync();

        Assert.Single(Requests);
    }

    [Fact]
    public async Task Refresh_DescribesAgain()
    {
        Describe(sortKey: null);
        var tab = Tab();

        await tab.ApplyAsync();
        await tab.ApplyAsync();   // Apply uses the description already known
        Assert.Equal(1, DescribeCount);

        await tab.RefreshAsync();
        Assert.Equal(2, DescribeCount);
    }

    [Fact]
    public async Task Filters_AreSentAsFilters_AndKeyAttributesAreNot()
    {
        Describe();
        var tab = Tab();
        tab.PartitionText = "a";
        tab.SortOp = SortOp.Ge;
        tab.SortText = "5";
        tab.SortText2 = "ignored";
        tab.Filters.Add(new DocumentFilterEditor { Name = "status", Op = FilterOp.Eq, Value = "open", Type = "S" });
        tab.Filters.Add(new DocumentFilterEditor { Name = "qty", Op = FilterOp.Gt, Value = "3", Type = "N" });

        await tab.ApplyAsync();

        var request = Assert.Single(Requests);
        Assert.Equal(
            [new AttributeFilter("status", FilterOp.Eq, new DocString("open")), new AttributeFilter("qty", FilterOp.Gt, new DocNumber("3"))],
            request.Filters);
        Assert.Equal("pk", request.Key!.PartitionName);
        Assert.Equal(new SortCondition("sk", SortOp.Ge, new DocNumber("5"), null), request.Key.Sort);
        Assert.DoesNotContain(request.Filters, f => f.Name is "pk" or "sk");
    }

    [Fact]
    public void CurrentSpec_PassesTheSecondValueOnlyForBetween_AndNoSortWithoutAnOperator()
    {
        var tab = Tab();
        tab.PartitionText = "a";
        tab.SortText = "1";
        tab.SortText2 = "9";
        Assert.Null(tab.CurrentSpec().Sort);

        tab.SortOp = SortOp.Lt;
        Assert.Equal(new DocumentSortSpec(SortOp.Lt, "1", null), tab.CurrentSpec().Sort);

        tab.SortOp = SortOp.Between;
        Assert.Equal(new DocumentSortSpec(SortOp.Between, "1", "9"), tab.CurrentSpec().Sort);
    }

    [Fact]
    public void Spec_FillsTheInputs()
    {
        var spec = new DocumentQuerySpec("byStatus", "open", new DocumentSortSpec(SortOp.Between, "1", "9"),
            [new DocumentFilterSpec("qty", FilterOp.Gt, "3", "N")]);

        var tab = Tab(spec);

        Assert.Equal("byStatus", tab.IndexName);
        Assert.Equal("open", tab.PartitionText);
        Assert.Equal(SortOp.Between, tab.SortOp);
        Assert.Equal("1", tab.SortText);
        Assert.Equal("9", tab.SortText2);
        var filter = Assert.Single(tab.Filters);
        Assert.Equal(("qty", FilterOp.Gt, "3", "N"), (filter.Name, filter.Op, filter.Value, filter.Type));
        Assert.Equal(spec.Filters, tab.CurrentSpec().Filters);
        Assert.False(tab.NotLoaded);
    }

    [Fact]
    public async Task IndexChoices_ListTheTableThenEachIndex()
    {
        var index = new IndexDescription("byStatus", IndexKind.Global, [new KeyAttribute("status", "S", KeyRole.Partition)], "ALL", null, null);
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [index], "PAY_PER_REQUEST", null, null, 0, 0, null, null, "ACTIVE");
        var tab = Tab();
        Assert.Empty(tab.IndexChoices);

        await tab.ApplyAsync();
        Assert.Equal(["orders", "byStatus"], tab.IndexChoices);

        tab.IndexName = "byStatus";
        tab.PartitionText = "open";
        await tab.ApplyAsync();

        Assert.Equal("Query on index byStatus", tab.ModeText);
        Assert.Equal("byStatus", Requests[^1].Index);
    }

    [Fact]
    public async Task Close_CancelsARunningLoad()
    {
        Describe(sortKey: null);
        _client.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Pages[""] = Page([Item(("pk", new DocString("a")))]);
        var tab = Tab();

        var load = tab.ApplyAsync();
        await _client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        tab.Close();
        await load.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(tab.Rows);
        Assert.Null(tab.ErrorMessage);
        Assert.False(tab.IsLoading);

        _client.ReadGate.SetResult();
        await Task.Delay(50);
        Assert.Empty(tab.Rows);
    }

    [Fact]
    public async Task Cancel_StopsTheLoad_WithoutAnError()
    {
        Describe(sortKey: null);
        _client.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tab = Tab();

        var load = tab.ApplyAsync();
        await _client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(tab.IsLoading);
        tab.Cancel();
        await load.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(tab.ErrorMessage);
        Assert.False(tab.IsLoading);
    }
}
