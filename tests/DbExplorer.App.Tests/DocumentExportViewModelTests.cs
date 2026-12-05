using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Export;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>Export of a document tab: typed items, flat CSV, hidden SQL and Excel, no extra request.</summary>
public sealed class DocumentExportViewModelTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;
    private readonly FakeExportDialogs _dialogs = new();

    public DocumentExportViewModelTests()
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

    private static DocumentItem Item(params (string Name, DocumentValue Value)[] a) =>
        new(a.Select(x => new KeyValuePair<string, DocumentValue>(x.Name, x.Value)).ToList());

    private async Task<DocumentTabViewModel> Loaded()
    {
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST", null, null, 0, 0, null, null, "ACTIVE");
        _client.Pages[""] = new DocumentPage(
        [
            Item(("pk", new DocString("a")), ("big", new DocNumber("12345678901234567890123456789012345678")), ("e", new DocNumber("1E+125")),
                 ("m", new DocMap([new KeyValuePair<string, DocumentValue>("k", new DocList([new DocString("x")]))]))),
            Item(("pk", new DocString("b")), ("n", new DocNull()), ("bin", new DocBinary([1, 2, 3]))),
            Item(("pk", new DocString("c"))),
        ], null, 3, null);
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status))
        { ExportServices = new ExportServices(new StatusModel(), _dialogs) };
        await tab.RefreshAsync();
        return tab;
    }

    private static ExportContext Context(DocumentTabViewModel tab, GridSlice? selection = null) =>
        tab.CreateExportContext(tab.GridColumns, [], selection);

    [Fact]
    public async Task Context_BuildsTypedRows_FromItems_WithoutARequest()
    {
        var tab = await Loaded();
        var before = _client.Requests.Count;
        var ctx = Context(tab);
        Assert.Equal(before, _client.Requests.Count);
        Assert.True(ctx.IsDocument);
        Assert.Null(ctx.OpenAllRows);
        Assert.Null(ctx.OpenAllRowsFor);
        Assert.Equal(DocumentTabViewModel.ReadFinishedText, ctx.AllRowsUnavailable);
        Assert.Equal("orders", ctx.BaseName);
        Assert.Equal(["pk"], ctx.KeyColumns);
        var names = ctx.Columns.Select(c => c.Name).ToList();
        Assert.Equal("""{"k":["x"]}""", ctx.Rows[0][names.IndexOf("m")]);
        Assert.Equal("NULL", ctx.Rows[1][names.IndexOf("n")]);
        Assert.Null(ctx.Rows[2][names.IndexOf("n")]);
        Assert.Equal("AQID", ctx.Rows[1][names.IndexOf("bin")]);
    }

    [Fact]
    public async Task Selection_OfTwoRowsAndOneColumn_ExportsThatColumn_AndJsonItemsByRow()
    {
        var tab = await Loaded();
        var col = tab.GridColumns.Select(c => c.Name).ToList().IndexOf("pk");
        var ctx = Context(tab, new GridSlice([0, 2], [col]));
        var (columns, rows) = ctx.Data(ExportScope.Selection, ExportKind.Csv);
        Assert.Equal(["pk"], columns.Select(c => c.Name));
        Assert.Equal(["a", "c"], rows.Select(r => (string?)r[0]));
        var (_, items) = ctx.Data(ExportScope.Selection, ExportKind.DocumentJson);
        Assert.Equal(2, items.Count);
        Assert.Same(tab.Items[2], items[1][0]);
    }

    [Fact]
    public async Task Dialog_WritesNumbersByteExact_AsJson()
    {
        var tab = await Loaded();
        var vm = new ExportDialogViewModel(Context(tab), tab.ExportServices!);
        vm.Format = vm.Formats.Single(f => f.Value == ExportKind.Json);
        var path = Path.Combine(Path.GetTempPath(), $"dbx-{Guid.NewGuid():N}.json");
        _dialogs.Path = path;
        try
        {
            await vm.ExportCommand.ExecuteAsync(null);
            var text = File.ReadAllText(path);
            Assert.Contains("12345678901234567890123456789012345678", text);
            Assert.Contains("1E+125", text);
            Assert.Equal("orders.json", _dialogs.Asked!.Value.Name);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Dialog_HidesSqlAndExcel_AndShowsTheNote()
    {
        var tab = await Loaded();
        var vm = new ExportDialogViewModel(Context(tab), tab.ExportServices!);
        Assert.Equal([ExportKind.Csv, ExportKind.Tsv, ExportKind.Json, ExportKind.Markdown], vm.Formats.Select(f => f.Value));
        Assert.Equal("Sets are written as arrays and binary as base64. Nested values are written as JSON text in CSV.", vm.FormatNote);
        Assert.False(vm.CanAll);
        Assert.Equal(DocumentTabViewModel.ReadFinishedText, vm.ScopeNote);

        var table = new ExportDialogViewModel(new ExportContext { Columns = [], Rows = [] }, tab.ExportServices!);
        Assert.Contains(table.Formats, f => f.Value == ExportKind.Xlsx);
        Assert.Contains(table.Formats, f => f.Value == ExportKind.SqlInsert);
        Assert.Null(table.FormatNote);
    }

    [Fact]
    public void SqlTooltip_StaysAccurate() =>
        Assert.Equal("Not available for DynamoDB. Export as JSON or CSV.", ConnectionNodeViewModel.NoSqlExportTipFor(DbKind.DynamoDb));

    // ---- every page (T4) ----

    private static DocumentCursor Cursor(string key) => new([new KeyValuePair<string, DocumentValue>("pk", new DocString(key))]);

    private const long Megabyte = 1_048_576L;

    private async Task<DocumentTabViewModel> ThreePages(long size = 0)
    {
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST", null, null, 0, size, null, null, "ACTIVE");
        _client.Pages[""] = new DocumentPage([Item(("pk", new DocString("a")))], Cursor("p2"), 1, 0.5);
        _client.Pages["p2"] = new DocumentPage([Item(("pk", new DocString("b")), ("x", new DocNumber("1E+125")))], Cursor("p3"), 1, 0.5);
        _client.Pages["p3"] = new DocumentPage([Item(("pk", new DocString("c")))], null, 1, 0.5);
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status))
        { ExportServices = new ExportServices(new StatusModel(), _dialogs) };
        await tab.RefreshAsync();
        return tab;
    }

    [Fact]
    public async Task All_WritesEveryPage_AsJson_AndReportsCapacity()
    {
        var tab = await ThreePages();
        var ctx = Context(tab);
        Assert.True(ctx.OpenAllRowsFor is not null);
        Assert.Equal(DocumentTabViewModel.AllPagesNote, ctx.AllRowsNote);
        var vm = new ExportDialogViewModel(ctx, tab.ExportServices!);
        Assert.True(vm.CanAll);
        vm.Format = vm.Formats.Single(f => f.Value == ExportKind.Json);
        vm.Scope = ExportScope.All;
        var path = Path.Combine(Path.GetTempPath(), $"dbx-{Guid.NewGuid():N}.json");
        _dialogs.Path = path;
        var before = _client.Requests.Count;
        try
        {
            await vm.ExportCommand.ExecuteAsync(null);
            var text = File.ReadAllText(path);
            Assert.Contains("\"a\"", text);
            Assert.Contains("\"b\"", text);
            Assert.Contains("\"c\"", text);
            Assert.Contains("1E+125", text);
            Assert.Equal(3, _client.Requests.Count - before);
            Assert.Equal("Consumed 1.5 RCU.", ctx.AllRowsReport!());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task All_BigScan_AsksTheScanQuestion_AndDeclineReadsNothing()
    {
        var tab = await ThreePages(200 * Megabyte);
        _fx.Dialogs.ConfirmRequests.Clear();
        _fx.Dialogs.ConfirmResult = false;
        var vm = new ExportDialogViewModel(Context(tab), tab.ExportServices!);
        vm.Scope = ExportScope.All;
        var path = Path.Combine(Path.GetTempPath(), $"dbx-{Guid.NewGuid():N}.csv");
        _dialogs.Path = path;
        var before = _client.Requests.Count;
        await vm.ExportCommand.ExecuteAsync(null);
        var asked = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal(ScanGuard.ConfirmMessage("orders", 200 * Megabyte), asked.Message);
        Assert.Equal(before, _client.Requests.Count);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task All_SmallTable_DoesNotAsk_AndCsvKeepsTheGridColumns()
    {
        var tab = await ThreePages();
        _fx.Dialogs.ConfirmRequests.Clear();
        var vm = new ExportDialogViewModel(Context(tab), tab.ExportServices!);
        vm.Format = vm.Formats.Single(f => f.Value == ExportKind.Csv);
        vm.Scope = ExportScope.All;
        var path = Path.Combine(Path.GetTempPath(), $"dbx-{Guid.NewGuid():N}.csv");
        _dialogs.Path = path;
        try
        {
            await vm.ExportCommand.ExecuteAsync(null);
            Assert.Empty(_fx.Dialogs.ConfirmRequests);
            var lines = File.ReadAllLines(path).Where(l => l.Length > 0).ToList();
            Assert.Equal(4, lines.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task All_Cancelled_LeavesNoFile_AndStopsReading()
    {
        var tab = await ThreePages();
        var vm = new ExportDialogViewModel(Context(tab), tab.ExportServices!);
        vm.Scope = ExportScope.All;
        var path = Path.Combine(Path.GetTempPath(), $"dbx-{Guid.NewGuid():N}.csv");
        _dialogs.Path = path;
        _client.OnRead = () => vm.Cancel();
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.False(File.Exists(path));
        Assert.Contains("cancelled", vm.Error, StringComparison.Ordinal);
        Assert.True(_client.Requests.Count < 4);
    }
}
