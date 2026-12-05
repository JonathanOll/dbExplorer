using System.Data.Common;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    public List<object> WriteRequests { get; } = [];

    /// <summary>What a write answers (the editing scenes script a conflict); null: done, one WCU, no item.</summary>
    public Func<object, DocumentWriteResult>? WriteResult { get; set; }

    public Task<DocumentWriteResult> PutItemAsync(PutItemRequest request, CancellationToken ct) => Record(request);
    public Task<DocumentWriteResult> UpdateItemAsync(UpdateItemRequest request, CancellationToken ct) => Record(request);
    public Task<DocumentWriteResult> DeleteItemAsync(DeleteItemRequest request, CancellationToken ct) => Record(request);

    private Task<DocumentWriteResult> Record(object request)
    {
        lock (WriteRequests) WriteRequests.Add(request);
        return Task.FromResult(WriteResult?.Invoke(request) ?? new DocumentWriteResult(WriteOutcome.Done, null, 1));
    }

    public Task TestAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<TableDescription> DescribeTableAsync(string table, CancellationToken ct) => Task.FromResult(table switch
    {
        "customers" => new TableDescription(table,
            [new KeyAttribute("region", "S", KeyRole.Partition), new KeyAttribute("customer_id", "S", KeyRole.Sort)],
            [new IndexDescription("by-email", IndexKind.Global, [new KeyAttribute("email", "S", KeyRole.Partition)], "ALL", null, null)],
            "PAY_PER_REQUEST", null, null, 48_210, 21_400_000, "expires_at", "NEW_AND_OLD_IMAGES", "ACTIVE", TtlStatus.Enabled, false, true,
            "arn:aws:dynamodb:eu-west-3:123456789012:table/customers/stream/2026-11-20T08:15:42.117", "2026-11-20T08:15:42.117"),
        // TTL could not be read (DescribeTimeToLive denied): the panel says unknown, never Off
        "invoices" => new TableDescription(table, [new KeyAttribute("invoice_id", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST",
            null, null, 3_410, 1_900_000, null, null, "ACTIVE", TtlStatus.Unknown, true),
        // big enough for the Scan guard (100 MB by default)
        "events" => new TableDescription(table, [new KeyAttribute("event_id", "S", KeyRole.Partition)], [], "PROVISIONED",
            50, 10, 31_000_000, 4_509_715_660, null, null, "ACTIVE"),
        _ => table == "orders"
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
            null, null, 0, 0, null, null, "ACTIVE"),
    });

    public Task<PartiQlPage> ExecutePartiQlAsync(PartiQlRequest request, CancellationToken ct)
    {
        // what the PartiQL scenes need: a page with a map and a NULL, a page with more behind it, and a server-side rejection
        if (request.Statement.Contains("status = 'late' AND", StringComparison.Ordinal))
            throw new InvalidOperationException("PartiQL: Statement wasn't well formed, can't be processed: line 2:42 no viable alternative at input 'AND' (near the end of the statement).");
        if (request.Statement.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(new PartiQlPage([], null, 1));
        if (!request.Statement.Contains("\"orders\"", StringComparison.Ordinal)) return Task.FromResult(new PartiQlPage([], null, null));
        return Task.FromResult(new PartiQlPage(Orders(), request.Statement.Contains("-- more", StringComparison.Ordinal) ? "next-page" : null, 0.5));
    }

    private static List<DocumentItem> Orders()
    {
        static KeyValuePair<string, DocumentValue> A(string name, DocumentValue value) => new(name, value);
        static DocumentItem Order(string created, string status, string total, DocumentValue shipping) => new(
            [A("customer_id", new DocString("C-1001")), A("created_at", new DocNumber(created)), A("status", new DocString(status)),
             A("total", new DocNumber(total)), A("shipping", shipping)]);
        static DocumentValue Ship(string city, string carrier) => new DocMap([A("city", new DocString(city)), A("carrier", new DocString(carrier))]);
        return
        [
            Order("1764806400", "shipped", "129.90", Ship("Paris", "Colissimo")),
            Order("1764547200", "paid", "54.00", Ship("Paris", "Chronopost")),
            Order("1763942400", "delivered", "310.25", Ship("Lyon", "DHL")),
            Order("1762732800", "cancelled", "18.50", new DocNull()),
            Order("1761696000", "delivered", "76.40", Ship("Nantes", "Colissimo")),
        ];
    }

    public Task<DocumentPage> ReadPageAsync(DocumentPageRequest request, CancellationToken ct) =>
        Task.FromResult(request.Table == "customers" ? Customers() : new DocumentPage([], null, 0, null));

    // Customers of one region: flat attributes, a map, a list, a binary, a NULL and an attribute only some items have.
    private static DocumentPage Customers()
    {
        static KeyValuePair<string, DocumentValue> A(string name, DocumentValue value) => new(name, value);
        static DocumentItem Customer(string id, string name, string email, string city, string[] tags, bool vip, string since, byte[]? avatar,
            DocumentValue? note = null, bool empties = false)
        {
            List<KeyValuePair<string, DocumentValue>> attributes =
            [
                A("region", new DocString("eu-west")), A("customer_id", new DocString(id)), A("name", new DocString(name)),
                A("avatar", avatar is null ? new DocNull() : new DocBinary(avatar)),
                A("address", new DocMap([A("city", new DocString(city)), A("zip", new DocString("750" + id[^2..])), A("country", new DocString("FR")),
                    A("geo", new DocMap([A("lat", new DocNumber("48.8566")), A("lon", new DocNumber("2.3522"))]))])),
                A("tags", new DocList(tags.Select(t => (DocumentValue)new DocString(t)).ToList())),
                A("vip", new DocBool(vip)), A("since", new DocNumber(since)), A("email", new DocString(email)),
            ];
            if (note is not null) attributes.Add(A("note", note));
            // an empty string and an empty set: present but empty, which the item viewer must say without printing the braces
            if (empties) attributes.InsertRange(3, [A("nickname", new DocString("")), A("badges", new DocStringSet([]))]);
            return new DocumentItem(attributes);
        }

        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
        return new DocumentPage(
        [
            Customer("C-1001", "Ada Martin", "ada@example.com", "Paris", ["newsletter", "b2b"], true, "2019", png, empties: true),
            Customer("C-1002", "Basile Roy", "basile@example.com", "Lyon", ["newsletter"], false, "2021", null, new DocNull()),
            Customer("C-1007", "Chloé Petit", "chloe@example.com", "Nantes", [], false, "2020", png),
            Customer("C-1012", "Damien Leroy", "damien@example.com", "Lille", ["b2b", "late-payer", "priority"], true, "2018", null,
                new DocString("Prefers phone calls")),
            Customer("C-1019", "Émilie Garnier", "emilie@example.com", "Bordeaux", ["newsletter"], false, "2022", png),
            Customer("C-1023", "Farid Haddad", "farid@example.com", "Marseille", ["b2b"], true, "2017", null),
        ], new DocumentCursor([A("region", new DocString("eu-west")), A("customer_id", new DocString("C-1023"))]), 8, 1.5);
    }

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

    internal enum DocumentShot { Data, Structure, Item, Export, Sample, TtlUnknown }

    /// <summary>
    /// A DynamoDB table open in its tab, on a hand-built session (nothing reaches AWS). <paramref name="scanConfirm"/> opens a
    /// big table instead and shows the Scan confirmation over it, through the real dialog service. <paramref name="view"/>
    /// shows the Structure sub-tab, or the item viewer on the first customer with its address and geo maps open.
    /// </summary>
    private static async Task<Window?> DocumentTab(Demo d, bool scanConfirm, DocumentShot view = DocumentShot.Data)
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
        var session = new DocumentSession(config, driver, driver, ["customers", "events", "invoices", "orders"]);
        ConnectionTreeViewModel.ApplyDocumentTables(node, session);
        node.State = ConnectionState.Connected;
        node.Children[0].IsExpanded = true;

        var table = scanConfirm ? "events" : view == DocumentShot.TtlUnknown ? "invoices" : "customers";
        d.Main.UseExport(new NoExportDialogs());
        IDialogService dialogs = scanConfirm ? new DbExplorer.App.DialogService(d.Window) : d.Dialogs;
        var tab = new DocumentTabViewModel(config, table, new DocumentTabHooks((_, _) => Task.FromResult(session), dialogs, d.Main.Status));
        d.Main.Tabs.Add(tab);
        d.Main.ActiveTab = tab;
        d.Tree.SelectedNode = node.Children[0].Children.First(c => c.Title == table);
        if (scanConfirm)
        {
            _ = tab.ApplyAsync();   // waits on the dialog, which the shot shows
            await Settle();
            var dialog = d.Window.OwnedWindows.Last();
            // Cancel holds the focus from the start; moved there by keyboard here so the ring the user sees after Tab is drawn
            // (focusing the focused element again would not mark it as keyboard focus)
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToList();
            buttons.First(b => Equals(b.Content, "Scan")).Focus(Avalonia.Input.NavigationMethod.Tab);
            buttons.First(b => Equals(b.Content, "Cancel")).Focus(Avalonia.Input.NavigationMethod.Tab);
            await Settle();
            return dialog;
        }

        tab.PartitionText = "eu-west";
        tab.SortOp = SortOp.BeginsWith;
        tab.SortText = "C-10";
        tab.Filters.Add(new DocumentFilterEditor { Name = "vip", Op = FilterOp.Ne, Value = "false", Type = "BOOL" });
        await tab.ApplyAsync();
        await Settle();
        var tabView = d.Window.GetVisualDescendants().OfType<DocumentTabView>().First();
        if (view is DocumentShot.Structure or DocumentShot.Sample or DocumentShot.TtlUnknown)
        {
            if (view == DocumentShot.Sample) await tab.SampleAsync();
            tabView.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "SubTabs").SelectedIndex = 1;
            await Settle();
            // the sample sits under the other sections: scroll the panel to its end
            if (view == DocumentShot.Sample)
            {
                tabView.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.Extent.Height > v.Viewport.Height + 1).Last().ScrollToEnd();
                await Settle();
            }
        }
        else if (view == DocumentShot.Export)
        {
            var grid = tabView.GetVisualDescendants().OfType<ResultGrid>().First(g => g.Name == "ItemsGrid");
            grid.SelectBlock((0, 0), (2, 2));
            await Settle();
            var rows = tab.Items.Select(i => DocumentExport.CsvRow(i, tab.GridColumns.Select(c => c.Name).ToList())).ToList();
            var vm = new ExportDialogViewModel(tab.CreateExportContext(tab.GridColumns, rows, grid.CurrentSlice()), tab.ExportServices!);
            vm.Format = vm.Formats.First(f => f.Value == DbExplorer.Core.Export.ExportKind.Json);
            var dialog = new ExportDialog { DataContext = vm };
            dialog.Show(d.Window);
            await Settle();
            return dialog;
        }
        else if (view == DocumentShot.Item)
        {
            tab.ShowItemViewer = true;
            await Settle();
            tabView.GetVisualDescendants().OfType<ResultGrid>().First(g => g.Name == "ItemsGrid").SelectRow(0);
            await Settle();
            var address = tab.SelectedItem!.Roots.First(n => n.Name == "address");
            address.IsExpanded = true;
            await Settle();
            address.Children.First(n => n.Name == "geo").IsExpanded = true;
            await Settle();
            // the copy button with the keyboard ring the user sees after Tab (a focus move by keyboard draws it)
            var copy = tabView.GetVisualDescendants().OfType<Button>().First(b => b.Name == "CopyItemButton");
            tabView.GetVisualDescendants().OfType<ToggleButton>().First(b => b.Name == "ItemViewerToggle").Focus(Avalonia.Input.NavigationMethod.Tab);
            copy.Focus(Avalonia.Input.NavigationMethod.Tab);
            await Settle();
        }
        return null;
    }

    internal enum PartiQlShot { Tab, ScanWarning, LoadMore, Error, ScanConfirm }

    /// <summary>
    /// A PartiQL tab on a hand-built DynamoDB session (nothing reaches AWS), after one run of the statement of the shot.
    /// The scan confirmation goes through the real dialog service, Cancel focused as the user sees it after Tab.
    /// </summary>
    private static async Task<Window?> PartiQlTab(Demo d, PartiQlShot shot)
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
        var session = new DocumentSession(config, driver, driver, ["customers", "events", "invoices", "orders"]);
        ConnectionTreeViewModel.ApplyDocumentTables(node, session);
        node.State = ConnectionState.Connected;
        node.Children[0].IsExpanded = true;
        d.Tree.SelectedNode = node;

        var confirm = shot == PartiQlShot.ScanConfirm;
        IDialogService dialogs = confirm ? new DbExplorer.App.DialogService(d.Window) : d.Dialogs;
        var tab = new PartiQlTabViewModel(config, new PartiQlTabHooks((_, _) => Task.FromResult(session), _ => session, dialogs, d.Main.Status), 1)
        {
            Text = shot switch
            {
                PartiQlShot.ScanWarning => "-- every order, whatever the customer\nSELECT * FROM \"orders\";",
                PartiQlShot.LoadMore => "-- more\nSELECT customer_id, created_at, status, total, shipping\nFROM \"orders\"\nWHERE customer_id = 'C-1001';",
                PartiQlShot.Error => "SELECT customer_id, status FROM \"orders\"\nWHERE customer_id = 'C-1001' AND status = 'late' AND",
                PartiQlShot.ScanConfirm => "SELECT * FROM \"events\";",
                _ => "SELECT customer_id, created_at, status, total, shipping\nFROM \"orders\"\nWHERE customer_id = 'C-1001'\nORDER BY created_at DESC;",
            },
        };
        d.Main.Tabs.Add(tab);
        d.Main.ActiveTab = tab;
        await session.DescribeAsync(confirm ? "events" : "orders", CancellationToken.None);   // the live scan warning reads the cached description only
        await Settle();
        tab.CaretOffset = tab.Text.Length - 1;
        tab.UpdateScanWarning();

        if (confirm)
        {
            _ = tab.RunScriptAsync();   // waits on the dialog, which the shot shows
            await Settle();
            var dialog = d.Window.OwnedWindows.Last();
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToList();
            buttons.First(b => Equals(b.Content, "Scan")).Focus(Avalonia.Input.NavigationMethod.Tab);
            buttons.First(b => Equals(b.Content, "Cancel")).Focus(Avalonia.Input.NavigationMethod.Tab);
            await Settle();
            return dialog;
        }

        await tab.RunScriptAsync();
        await Settle();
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
