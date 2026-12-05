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
        Assert.Equal(DocumentTabViewModel.OnlyLoadedText, ctx.AllRowsUnavailable);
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
        Assert.Equal(DocumentTabViewModel.OnlyLoadedText, vm.ScopeNote);

        var table = new ExportDialogViewModel(new ExportContext { Columns = [], Rows = [] }, tab.ExportServices!);
        Assert.Contains(table.Formats, f => f.Value == ExportKind.Xlsx);
        Assert.Contains(table.Formats, f => f.Value == ExportKind.SqlInsert);
        Assert.Null(table.FormatNote);
    }

    [Fact]
    public void SqlTooltip_StaysAccurate() =>
        Assert.Equal("Not available for DynamoDB. Export as JSON or CSV.", ConnectionNodeViewModel.NoSqlExportTipFor(DbKind.DynamoDb));
}
