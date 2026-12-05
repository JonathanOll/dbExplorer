using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Export;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;
using Xunit;

namespace DbExplorer.App.Tests;

public sealed class PartiQlResultExportTests
{
    private static DocumentItem Item(params (string Name, DocumentValue Value)[] a) =>
        new(a.Select(x => new KeyValuePair<string, DocumentValue>(x.Name, x.Value)).ToList());

    private static PartiQlResultTab Tab(params DocumentItem[] items) =>
        new(1, new PartiQlStatementResult(new ScriptStatement("SELECT * FROM t", 0, 15), items, null, null, TimeSpan.Zero, null, false), [], 100);

    [Fact]
    public void Context_TypesTheItems_AndLeavesMissingAttributesNull()
    {
        var tab = Tab(Item(("a", new DocNumber("1E+125"))), Item(("b", new DocString("x"))));
        var ctx = tab.CreateExportContext(tab.Columns, [], null);
        Assert.Equal("PartiQL result", ctx.BaseName);
        Assert.True(ctx.IsDocument);
        Assert.Null(ctx.OpenAllRows);
        Assert.Equal(["a", "b"], ctx.Columns.Select(c => c.Name));
        Assert.Equal("1E+125", ctx.Rows[0][0]);
        Assert.Null(ctx.Rows[0][1]);
        Assert.Null(ctx.Rows[1][0]);
        var (columns, rows) = ctx.Data(ExportScope.Loaded, ExportKind.DocumentJson);
        Assert.Equal(2, rows.Count);
        Assert.Contains("1E+125", Exporter.ToText(new ExportSpec(ExportKind.DocumentJson), columns, rows).TrimEnd());
    }

    [Fact]
    public void Context_OfAnEmptyResult_ExportsAnEmptyArray()
    {
        var tab = Tab();
        var ctx = tab.CreateExportContext(tab.Columns, [], null);
        var (columns, rows) = ctx.Data(ExportScope.Loaded, ExportKind.DocumentJson);
        Assert.Equal("[]",Exporter.ToText(new ExportSpec(ExportKind.DocumentJson), columns, rows).TrimEnd());
    }
}
