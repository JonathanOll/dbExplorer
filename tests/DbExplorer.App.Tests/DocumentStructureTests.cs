using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The Structure sub-tab of a document table: what the cached describe says, as plain text, and its Reload.</summary>
public sealed class DocumentStructureTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;

    public DocumentStructureTests()
    {
        var driver = new FakeDocumentDriver { NewClient = () => _client };
        _fx = new TreeFixture(_ => driver);
        _conn = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
    }

    public void Dispose() => _fx.Dispose();

    private static TableDescription Orders(
        string billing = "PAY_PER_REQUEST", long? rcu = null, long? wcu = null, long? count = 1_234_000, long? size = 21_400_000,
        string? ttl = null, string? stream = null, TtlStatus ttlStatus = TtlStatus.Disabled, bool denied = false, string? arn = null, string? label = null) =>
        new("orders",
            [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)],
            [
                new IndexDescription("by-status", IndexKind.Global,
                    [new KeyAttribute("status", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)], "ALL", 1_200, 48_000),
                new IndexDescription("by-invoice", IndexKind.Local,
                    [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("invoice", "S", KeyRole.Sort)], "KEYS_ONLY", null, null),
            ],
            billing, rcu, wcu, count, size, ttl, stream, "ACTIVE", ttl is null ? ttlStatus : TtlStatus.Enabled, denied, stream is not null, arn, label);

    private static IReadOnlyList<string> Lines(DocumentStructureViewModel structure, string section) =>
        structure.Sections.Single(s => s.Title == section).Rows.Select(r => r.Label.Length == 0 ? r.Text : $"{r.Label}: {r.Text}").ToList();

    [Fact]
    public void Shows_KeysIndexesCapacityAndEstimate()
    {
        var structure = new DocumentStructureViewModel(Orders(ttl: "expires_at", stream: "NEW_AND_OLD_IMAGES"), null);

        Assert.False(structure.Empty);
        Assert.Null(structure.Error);
        Assert.Equal(["Table", "Keys", "Indexes", "Capacity", "Items and size", "Stream and TTL"], structure.Sections.Select(s => s.Title));
        Assert.Equal(["Name: orders", "Status: ACTIVE"], Lines(structure, "Table"));
        Assert.Equal(["pk (S) · partition", "sk (N) · sort"], Lines(structure, "Keys"));
        Assert.Equal(
        [
            "by-status: global · status (S), sk (N) · ALL · about 1,200 items · 46.9 KB",
            "by-invoice: local · pk (S), invoice (S) · KEYS_ONLY",
        ], Lines(structure, "Indexes"));
        Assert.Equal(["On demand"], Lines(structure, "Capacity"));
        Assert.Equal(
        [
            "Items: about 1,234,000 (refreshed by AWS about every 6 hours)",
            "Size: 21,400,000 bytes (20.4 MB)",
        ], Lines(structure, "Items and size"));
        Assert.Equal(
        [
            "Stream: On: NEW_AND_OLD_IMAGES · both images",
            "dbExplorer does not read stream records.",
            "TTL: On: expires_at (epoch seconds)",
            "Expired items can stay visible for up to 48 hours before DynamoDB deletes them.",
        ], Lines(structure, "Stream and TTL"));
    }

    [Fact]
    public void TtlDenied_SaysUnknownNotOff()
    {
        var structure = new DocumentStructureViewModel(Orders(ttlStatus: TtlStatus.Unknown, denied: true), null);

        Assert.Contains("TTL: unknown (dynamodb:DescribeTimeToLive is not allowed)", Lines(structure, "Stream and TTL"));
    }

    [Fact]
    public void TtlNotRead_SaysUnknownWithoutPermissionWording()
    {
        var structure = new DocumentStructureViewModel(Orders(ttlStatus: TtlStatus.Unknown), null);

        Assert.Contains("TTL: unknown (not read)", Lines(structure, "Stream and TTL"));
    }

    [Theory]
    [InlineData("KEYS_ONLY", "only the key attributes")]
    [InlineData("NEW_IMAGE", "the item after the change")]
    [InlineData("OLD_IMAGE", "the item before the change")]
    [InlineData("NEW_AND_OLD_IMAGES", "both images")]
    public void StreamView_SaysWhatItCarries(string view, string meaning)
    {
        var structure = new DocumentStructureViewModel(Orders(stream: view), null);

        Assert.Contains($"Stream: On: {view} · {meaning}", Lines(structure, "Stream and TTL"));
    }

    [Fact]
    public void StreamArn_HasACopyButtonText_AndLabel()
    {
        var structure = new DocumentStructureViewModel(Orders(stream: "KEYS_ONLY", arn: "arn:x", label: "2026-01"), null);

        var rows = structure.Sections.Single(s => s.Title == "Stream and TTL").Rows;
        Assert.Equal("arn:x", rows.Single(r => r.Label == "Stream ARN").CopyText);
        Assert.Contains(rows, r => r is { Label: "Label", Text: "2026-01" });
        Assert.Single(rows, r => r.CopyText is not null);
    }

    [Fact]
    public void StreamOff_HasNoArnNoNote()
    {
        var structure = new DocumentStructureViewModel(Orders(), null);

        Assert.Equal(["Stream: Off", "TTL: Off"], Lines(structure, "Stream and TTL"));
    }

    [Theory]
    [InlineData(TtlStatus.Disabled)]
    [InlineData(TtlStatus.Enabling)]
    [InlineData(TtlStatus.Disabling)]
    [InlineData(TtlStatus.Unknown)]
    public void ExpiryNote_OnlyWhenTtlIsEnabled(TtlStatus status)
    {
        var structure = new DocumentStructureViewModel(Orders(ttlStatus: status), null);

        Assert.DoesNotContain(Lines(structure, "Stream and TTL"), l => l.Contains("48 hours"));
    }

    [Fact]
    public void Provisioned_ShowsRcuWcu()
    {
        var structure = new DocumentStructureViewModel(Orders(billing: "PROVISIONED", rcu: 50, wcu: 10), null);

        Assert.Equal(["Provisioned: 50 RCU / 10 WCU"], Lines(structure, "Capacity"));
    }

    [Fact]
    public void UnknownCountAndSize_SayUnknown()
    {
        var structure = new DocumentStructureViewModel(Orders(count: null, size: null), null);

        Assert.Equal(["Items: unknown", "Size: unknown"], Lines(structure, "Items and size"));
        Assert.Equal(["Stream: Off", "TTL: Off"], Lines(structure, "Stream and TTL"));
    }

    [Fact]
    public void NullDescription_IsEmpty_AndErrorIsShown()
    {
        var empty = new DocumentStructureViewModel(null, null);
        Assert.True(empty.Empty);
        Assert.Empty(empty.Sections);
        Assert.Null(empty.Error);

        var failed = new DocumentStructureViewModel(null, "DynamoDB request: Table orders was not found.");
        Assert.True(failed.Empty);
        Assert.Equal("DynamoDB request: Table orders was not found.", failed.Error);
    }

    [Fact]
    public async Task Structure_FollowsTheTabsDescription_AndItsDescribeError()
    {
        _client.DescribeFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "Table orders was not found.");
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status));
        Assert.True(tab.Structure.Empty);

        await tab.ApplyAsync();
        Assert.Equal("DynamoDB request: Table orders was not found.", tab.Structure.Error);

        _client.DescribeFailure = null;
        _client.Descriptions["orders"] = Orders();
        await tab.RefreshAsync();
        Assert.False(tab.Structure.Empty);
        Assert.Null(tab.Structure.Error);
        Assert.Equal(["pk (S) · partition", "sk (N) · sort"], Lines(tab.Structure, "Keys"));
    }

    [Fact]
    public async Task ReloadCallsTheTabsRefresh()
    {
        _client.Descriptions["orders"] = Orders(size: 0);
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status));
        await tab.ApplyAsync();
        int Described() { lock (_client.Described) return _client.Described.Count; }
        int Reads() { lock (_client.Requests) return _client.Requests.Count; }
        var (described, reads) = (Described(), Reads());

        await tab.Structure.ReloadCommand.ExecuteAsync(null);

        Assert.Equal(described + 1, Described());   // F5's forced describe, not the cached one
        Assert.Equal(reads + 1, Reads());
    }

    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attrs) =>
        new(attrs.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private async Task<DocumentTabViewModel> LoadedTabAsync()
    {
        _client.Descriptions["orders"] = Orders(size: 0);
        _client.Pages[""] = new DocumentPage(
            [Item(("pk", new DocString("a")), ("sk", new DocNumber("1")), ("note", new DocString("x")))], null, 1, null);
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status));
        await tab.ApplyAsync();
        return tab;
    }

    private int ReadCount() { lock (_client.Requests) return _client.Requests.Count; }

    private static string SampleTitle(DocumentStructureViewModel s) => s.Sections.Single(x => x.Title.StartsWith("Attributes seen", StringComparison.Ordinal)).Title;

    [Fact]
    public async Task Sample_IsNotTaken_UntilAsked_AndHasNoSection()
    {
        var tab = await LoadedTabAsync();
        Assert.Equal(1, ReadCount());   // page 1 only
        Assert.Null(tab.Structure.Sample);
        Assert.DoesNotContain(tab.Structure.Sections, s => s.Title.StartsWith("Attributes seen", StringComparison.Ordinal));
        Assert.Contains("one Scan", DocumentStructureViewModel.SampleTooltip);
        Assert.Contains("not the whole table", DocumentStructureViewModel.SampleTooltip);
    }

    [Fact]
    public async Task TakeSampleCommand_ReadsOnePageOfFifty_OnTheTable_AndShowsTheAttributes()
    {
        var tab = await LoadedTabAsync();
        _client.Pages[""] = new DocumentPage(
            [Item(("pk", new DocString("a")), ("sk", new DocNumber("1")), ("note", new DocString("x"))), Item(("pk", new DocString("b")), ("sk", new DocNumber("2")))],
            new DocumentCursor([new("pk", new DocString("b"))]), 2, null);
        var before = ReadCount();

        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);

        Assert.Equal(before + 1, ReadCount());
        DocumentPageRequest request;
        lock (_client.Requests) request = _client.Requests[^1];
        Assert.Equal(("orders", null, null, 0, null, DocumentAttributeSample.Limit), (request.Table, request.Index, request.Key, request.Filters.Count, request.Cursor, request.Limit));
        Assert.Equal("Attributes seen in the first 2 items read", SampleTitle(tab.Structure));
        var lines = Lines(tab.Structure, SampleTitle(tab.Structure));
        Assert.Equal("pk: S · 100% · key", lines[0]);
        Assert.Equal("sk: N · 100% · key", lines[1]);
        Assert.Equal("note: S · 50%", lines[2]);
        Assert.Contains(DocumentStructureViewModel.SampleFootnote, lines);
    }

    [Fact]
    public async Task Sample_OnAnIndexTab_StillScansTheTable()
    {
        var tab = await LoadedTabAsync();
        tab.IndexChoice = 1;
        Assert.Equal("by-status", tab.IndexName);
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        DocumentPageRequest request;
        lock (_client.Requests) request = _client.Requests[^1];
        Assert.Null(request.Index);
        Assert.Null(request.Key);
    }

    [Fact]
    public async Task Sample_SecondClick_ReadsAgain_AndRefreshClearsIt()
    {
        var tab = await LoadedTabAsync();
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        var afterFirst = ReadCount();
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        Assert.Equal(afterFirst + 1, ReadCount());
        Assert.NotNull(tab.Structure.Sample);

        await tab.RefreshAsync();
        Assert.Null(tab.Structure.Sample);
    }

    [Fact]
    public async Task Sample_EmptyTable_SaysSo()
    {
        var tab = await LoadedTabAsync();
        _client.Pages[""] = new DocumentPage([], null, 0, null);
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        Assert.Equal([DocumentStructureViewModel.EmptySampleText], Lines(tab.Structure, SampleTitle(tab.Structure)));
    }

    [Fact]
    public async Task Sample_Denied_ShowsTheMessage_AndKeepsTheOldSample()
    {
        var tab = await LoadedTabAsync();
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        var old = tab.Structure.Sample;
        Assert.DoesNotContain("Query", DocumentStructureViewModel.SampleTooltip);

        _client.ReadFailure = new ConnectionStageException(ConnectionStage.AwsRequest, "not authorized to perform dynamodb:Scan");
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);

        Assert.Same(old, tab.Structure.Sample);
        Assert.Contains("dynamodb:Scan", tab.Structure.SampleError);
        Assert.Contains("Query", tab.Structure.SampleTooltipNow);   // the Query-only hint appears only after a failure
    }

    [Fact]
    public async Task Sample_Cancelled_LeavesThePreviousState()
    {
        var tab = await LoadedTabAsync();
        _client.ReadEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.ReadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        await _client.ReadEntered.Task;
        tab.Cancel();
        await run;

        Assert.Null(tab.Structure.Sample);
        Assert.Null(tab.Structure.SampleError);
        _client.ReadGate.TrySetResult();
    }

    [Fact]
    public async Task Sample_IsCachedOnTheSession_ForCompletion()
    {
        var tab = await LoadedTabAsync();
        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        var session = await _fx.Sessions.GetOrOpenDocumentAsync(_conn, CancellationToken.None);
        Assert.True(session.TryGetSample("orders", out var sample));
        Assert.Equal(1, sample.ItemCount);
    }
}
