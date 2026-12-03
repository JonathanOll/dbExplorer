using System.Data.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace UiShots;

/// <summary>A PostgreSQL-like engine with canned views and routines (no server needed).</summary>
internal sealed class SampleRoutineDriver : IDbDriver
{
    private readonly IDbDriver _postgres = new PostgresDriver();

    public static readonly IReadOnlyList<TableInfo> Tables =
    [
        Table("invoices", false, "id", "order_id", "total", "issued"),
        Table("orders", false, "id", "customer_id", "total", "status"),
        Table("payments", false, "id", "invoice_id", "amount"),
        Table("open_orders", true, "id", "customer_id", "total"),
        Table("order_totals_by_month", true, "month", "total"),
    ];

    private static TableInfo Table(string name, bool view, params string[] columns) => new(
        new TableRef("public", name), view,
        columns.Select((c, i) => new ColumnInfo(c, "text", typeof(string), true, i == 0, i)).ToList(), [], []);

    public DbKind Kind => DbKind.Postgres;
    public bool HasRoutines => true;
    public string ParamPrefix => _postgres.ParamPrefix;
    public string Quote(string identifier) => _postgres.Quote(identifier);
    public string QuoteTable(TableRef t) => _postgres.QuoteTable(t);
    public string CastToText(string quotedColumn) => _postgres.CastToText(quotedColumn);
    public string EscapeLike(string text) => _postgres.EscapeLike(text);
    public string PageSql(string selectSql, string orderBy, int offset, int limit) => _postgres.PageSql(selectSql, orderBy, offset, limit);

    public DbConnection CreateConnection(ConnectionConfig cfg, string? plainPassword) =>
        new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");

    public Task<IReadOnlyList<TableInfo>> LoadSchemaAsync(DbConnection c, CancellationToken ct) => Task.FromResult(Tables);

    public Task<IReadOnlyList<RoutineInfo>> LoadRoutinesAsync(DbConnection c, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RoutineInfo>>(
        [
            new(new TableRef("public", "close_order"), RoutineKind.Procedure, "order_id integer", 1),
            new(new TableRef("public", "purge_old_orders"), RoutineKind.Procedure, "", 2),
            new(new TableRef("public", "order_total"), RoutineKind.Function, "order_id integer", 3),
            new(new TableRef("public", "order_total"), RoutineKind.Function, "order_id integer, currency text", 4),
            new(new TableRef("public", "vat_amount"), RoutineKind.Function, "amount numeric", 5),
        ]);

    public Task<string> LoadRoutineDefinitionAsync(DbConnection c, RoutineInfo routine, CancellationToken ct) =>
        Task.FromResult("""
            CREATE OR REPLACE FUNCTION public.order_total(order_id integer)
             RETURNS numeric
             LANGUAGE sql
             STABLE
            AS $function$
              -- invoiced amount of one order
              SELECT coalesce(sum(total), 0) FROM invoices i WHERE i.order_id = order_total.order_id
            $function$
            """);
}

/// <summary>A document driver whose client lists nothing and reaches no AWS endpoint: the scene builds its session by hand.</summary>
internal sealed class SampleDocumentDriver : IDocumentDriver, IDocumentClient
{
    public DbKind Kind => DbKind.DynamoDb;
    public IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret) => this;
    public Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task TestAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<TableDescription> DescribeTableAsync(string table, CancellationToken ct) => Task.FromResult(table == "orders"
        ? new TableDescription(table,
            [new KeyAttribute("customer_id", "S", KeyRole.Partition), new KeyAttribute("created_at", "N", KeyRole.Sort)],
            [
                new IndexDescription("status-index", IndexKind.Global, [new KeyAttribute("status", "S", KeyRole.Partition),
                    new KeyAttribute("created_at", "N", KeyRole.Sort)], "ALL", null, null),
                new IndexDescription("by-invoice", IndexKind.Local, [new KeyAttribute("customer_id", "S", KeyRole.Partition),
                    new KeyAttribute("invoice_id", "S", KeyRole.Sort)], "KEYS_ONLY", null, null),
            ],
            "PAY_PER_REQUEST", null, null, 1200, 480_000, null, null, "ACTIVE")
        : new TableDescription(table, [new KeyAttribute("id", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST",
            null, null, 0, 0, null, null, "ACTIVE"));

    public Task<DocumentPage> ReadPageAsync(DocumentPageRequest request, CancellationToken ct) =>
        Task.FromResult(new DocumentPage([], null, 0, null));

    public void Dispose() { }
}

internal static partial class Scenes
{
    /// <summary>
    /// A DynamoDB connection in the Production folder, connected, its three tables listed. <paramref name="menu"/> opens its
    /// context menu (relational items dimmed) with the tooltip of the dimmed "New SQL script"; otherwise the row's tooltip shows.
    /// </summary>
    private static async Task<Window?> NavigatorDynamoDb(Demo d, bool menu, bool keys = false)
    {
        var config = new ConnectionConfig(new Guid("6d1f0c2e-6a55-4e1b-9a63-0f2f5b8a7c11"), "Orders (AWS)", DbKind.DynamoDb, "Production",
            null, null, "eu-west-3", null, null, false, false, true)
        {
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        d.Tree.Config.Connections.Add(config);
        d.Tree.Rebuild();
        await Open(d);
        d.AllConnectionNodes().First(n => n.Config == d.Shop).IsExpanded = false;
        var node = d.AllConnectionNodes().First(n => n.Config.Id == config.Id);
        var driver = new SampleDocumentDriver();
        ConnectionTreeViewModel.ApplyDocumentTables(node, new DocumentSession(config, driver, driver, ["customers", "invoices", "orders"]));
        node.State = ConnectionState.Connected;
        node.Children[0].IsExpanded = true;
        d.Tree.SelectedNode = node;
        if (keys)
        {
            // the "orders" table open, with its keys and its two indexes described
            var orders = (DocumentTableNodeViewModel)node.Children[0].Children.Single(c => c.Title == "orders");
            orders.IsExpanded = true;
            foreach (var group in orders.Children.OfType<DocumentDescribedNodeViewModel>())
            {
                group.IsExpanded = true;
                await group.LoadAsync();
            }

            await Settle();
            return null;
        }

        await Settle();

        var row = d.Window.GetVisualDescendants().OfType<ConnectionRow>().First(r => r.DataContext == node);
        if (!menu)
        {
            var tipped = row.GetVisualDescendants().OfType<Grid>().First(g => ToolTip.GetTip(g) is not null);   // the tip sits on the row's grid
            ToolTip.SetPlacement(tipped, PlacementMode.Right);
            ToolTip.SetIsOpen(tipped, true);
            await Settle();
            if (ToolTipOf(tipped) is { } rowTip && TopLevel.GetTopLevel(rowTip) is { } rowHost) Overlays.Add(rowHost);
            return null;
        }

        var owner = (Control)row.GetVisualParent()!;
        var contextMenu = owner.ContextMenu ?? throw new InvalidOperationException("the connection row has no context menu");
        contextMenu.Placement = PlacementMode.RightEdgeAlignedTop;
        contextMenu.Open(owner);
        await Settle();
        if (TopLevel.GetTopLevel(contextMenu) is { } menuHost) Overlays.Add(menuHost);
        var script = contextMenu.Items.OfType<MenuItem>().First(i => Equals(i.Header, "New SQL script"));
        ToolTip.SetPlacement(script, PlacementMode.Right);
        ToolTip.SetIsOpen(script, true);
        await Settle();
        if (ToolTipOf(script) is { } tip && TopLevel.GetTopLevel(tip) is { } tipHost) Overlays.Add(tipHost);
        return null;
    }

    // The ToolTip control of an element is kept in a non-public attached property.
    private static Control? ToolTipOf(Control control) =>
        typeof(ToolTip).GetField("ToolTipProperty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?.GetValue(null) is AvaloniaProperty property ? control.GetValue(property) as Control : null;

    private static Session SampleSession(Demo d)
    {
        var config = d.AllConnectionNodes().First(n => n.Config.Name == "Billing").Config;
        return new Session(config, new SampleRoutineDriver(), SampleRoutineDriver.Tables);
    }

    private static async Task<Window?> ObjectsTree(Demo d)
    {
        await Open(d);
        var node = d.AllConnectionNodes().First(n => n.Config.Name == "Billing");
        ConnectionTreeViewModel.ApplySchema(node, SampleSession(d));
        node.State = ConnectionState.Connected;
        d.AllConnectionNodes().First(n => n.Config == d.Shop).IsExpanded = false;
        var schema = node.Children[0];
        schema.IsExpanded = true;
        foreach (var group in schema.Children.OfType<ObjectGroupNodeViewModel>().ToList()) group.IsExpanded = true;
        foreach (var group in schema.Children.OfType<RoutineGroupNodeViewModel>()) await group.LoadAsync();
        d.Tree.SelectedNode = schema.Children.OfType<RoutineGroupNodeViewModel>().Last().Children[0];
        await Settle();
        return null;
    }

    private static async Task<Window?> ObjectDefinition(Demo d)
    {
        await ObjectsTree(d);
        await d.Tree.OpenDefinitionAsync(d.Tree.SelectedNode);
        await Settle();
        return null;
    }

    private static async Task<Window?> QuickOpenObjectsScene(Demo d, string query)
    {
        await Open(d);
        await OpenTable(d, "customers");
        var session = SampleSession(d);
        await session.LoadRoutinesAsync(CancellationToken.None);
        var objects = new QuickOpenObjects((_, _) => Task.CompletedTask, (_, _, _) => Task.CompletedTask);
        var picker = QuickOpenViewModel.ForTables(session, (_, _) => Task.CompletedTask, objects: objects)
            .UseTypeFilter(query == "order" ? QuickOpenTypes.None : QuickOpenTypes.Procedures);
        picker.ScopeHint = "Search all connections";
        d.Main.QuickOpen = picker;
        picker.Query = query;
        await Settle();
        return null;
    }
}
