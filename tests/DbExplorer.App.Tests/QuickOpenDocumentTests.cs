using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>Quick open ("Go to table") on a DynamoDB connection: its live tables, its cached names, and the tab it opens.</summary>
public sealed class QuickOpenDocumentTests : IDisposable
{
    private readonly FakeDocumentDriver _driver = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _doc;
    private readonly ConnectionConfig _sqlite;
    private readonly ConnectionTreeViewModel _tree;
    private readonly MainViewModel _main;

    public QuickOpenDocumentTests()
    {
        _fx = new TreeFixture(_ => _driver);
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _sqlite = TreeFixture.Conn("Shop", database: _fx.CreateSqliteFile("shop.db"));
        _tree = _fx.CreateTree(new AppConfig([], [_doc, _sqlite], new()));
        _main = new MainViewModel(_tree, _fx.Status, _fx.Cache);
    }

    public void Dispose()
    {
        foreach (var c in _driver.Clients)
        {
            c.ReadGate.TrySetResult();
            c.DescribeGate.TrySetResult();
        }
        _fx.Dispose();
    }

    private ConnectionNodeViewModel Node => _tree.NodeOf(_doc.Id)!;

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static string[] Labels(QuickOpenViewModel vm) => [.. vm.Results.Select(r => r.Label)];

    /// <summary>Connects the document connection once (which caches its table names), then closes it again.</summary>
    private async Task CacheTheNames()
    {
        await _tree.ConnectAsync(Node);
        _tree.Disconnect(_doc.Id);
        await Until(() => _driver.Clients.All(c => c.Disposed));
    }

    [Fact]
    public async Task PickTable_OnADocumentConnection_ListsItsTables_AndOpensTheTab()
    {
        _tree.SelectedNode = Node;

        await _main.ShowTablePickerAsync();

        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.Equal("Go to table in Orders (AWS)", picker.Title);
        Assert.Equal(["customers", "orders"], Labels(picker).Order());
        Assert.All(picker.Results, r => Assert.Equal("IconTable", r.Icon));

        picker.Query = "cust";
        await picker.ConfirmAsync();

        var tab = Assert.IsType<DocumentTabViewModel>(Assert.Single(_main.Tabs));
        Assert.Equal("customers", tab.Table);
        Assert.Equal(_doc.Id, tab.Connection.Id);
        Assert.Same(tab, _main.ActiveTab);
        Assert.Null(_main.QuickOpen);
        Assert.Single(_driver.Clients);   // the picker reused the connection it had opened
    }

    [Fact]
    public async Task PickTable_FromTheNavigatorMenu_OpensThePicker()
    {
        _tree.PickTableOn(Node);

        await Until(() => _main.QuickOpen is not null);
        Assert.Equal(["customers", "orders"], Labels(_main.QuickOpen!).Order());
        Assert.Equal(ConnectionState.Connected, Node.State);
    }

    [Fact]
    public async Task PickTable_WhenTheConnectionFails_OpensNothing()
    {
        _driver.NewClient = () => new FakeDocumentClient { ListFailure = new InvalidOperationException("no credentials") };
        _tree.SelectedNode = Node;

        await _main.ShowTablePickerAsync();

        Assert.Null(_main.QuickOpen);
        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Empty(_main.Tabs);
    }

    [Fact]
    public async Task ConnectionPicker_OnADocumentConnection_GoesOnToItsTables()
    {
        await _main.ShowTablePickerAsync();   // nothing selected: the list of connections
        var connections = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.Contains(_doc.Name, Labels(connections));
        connections.Query = "Orders";

        await connections.ConfirmAsync();

        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.Equal(["customers", "orders"], Labels(picker).Order());
        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
        Assert.NotEqual("Not available for DynamoDB.", _fx.Status.Message);
    }

    [Fact]
    public async Task AllConnections_ListsDocumentTables_FromTheCache()
    {
        await CacheTheNames();
        var clients = _driver.Clients.Count;

        await _main.ShowAllTablesPickerAsync();

        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.Equal(["Orders (AWS) · customers", "Orders (AWS) · orders"], Labels(picker).Order());
        Assert.Equal("1 connection has no cache yet — open it once", picker.Notice);   // Shop, never connected: Orders is cached
        Assert.Equal(clients, _driver.Clients.Count);   // reading the list connected nothing

        picker.Query = "customers";
        await picker.ConfirmAsync();   // now it connects, then opens the tab

        var tab = Assert.IsType<DocumentTabViewModel>(Assert.Single(_main.Tabs));
        Assert.Equal("customers", tab.Table);
        Assert.Equal(ConnectionState.Connected, Node.State);
        Assert.Equal(clients + 1, _driver.Clients.Count);
    }

    [Fact]
    public async Task AllConnections_FromADocumentConnection_CanSwitchBackToItsOwnTables()
    {
        await _tree.ConnectAsync(Node);
        _tree.SelectedNode = Node;
        await _main.ShowAllTablesPickerAsync();

        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.True(picker.HasScopes);
        picker.SwitchScope();

        Assert.Equal("Go to table in Orders (AWS)", picker.Title);
        Assert.Equal(["customers", "orders"], Labels(picker).Order());
    }

    [Fact]
    public async Task OpeningADeletedTable_SaysSo()
    {
        await CacheTheNames();
        _driver.NewClient = () => new FakeDocumentClient { Tables = ["orders"] };   // "customers" was dropped meanwhile
        await _main.ShowAllTablesPickerAsync();
        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        picker.Query = "customers";

        await picker.ConfirmAsync();

        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Equal("Table customers no longer exists in Orders (AWS) (the schema changed since it was cached).", _fx.Status.Message);
        Assert.Empty(_main.Tabs);
    }

    [Fact]
    public async Task OpeningACachedTable_WhenTheConnectionFails_OpensNothing()
    {
        await CacheTheNames();
        _driver.NewClient = () => new FakeDocumentClient { ListFailure = new InvalidOperationException("no credentials") };
        await _main.ShowAllTablesPickerAsync();
        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        picker.Query = "orders";

        await picker.ConfirmAsync();

        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Empty(_main.Tabs);
    }

    [Fact]
    public void Scope_ShowsRegionOrEndpoint()
    {
        var region = QuickOpenScope.For(_doc with { Host = "never-shown.example" });
        Assert.Equal("Orders (AWS) / eu-west-3", region.Badge);
        Assert.Equal("eu-west-3", region.Database);

        var local = QuickOpenScope.For(_doc with { Aws = new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys, null, "http://localhost:4566") });
        Assert.Equal("Orders (AWS) / http://localhost:4566", local.Badge);
        Assert.DoesNotContain("never-shown", QuickOpenScope.For(_doc with { Host = "never-shown.example" }).Badge);
    }

    [Fact]
    public void GoToTableMenu_IsEnabledByCapability()
    {
        var doc = Node;
        Assert.True(doc.Capabilities.HasTableTabs);
        Assert.Null(doc.NoTablePickerTip);   // the menu item binds IsEnabled to HasTableTabs and its tooltip to this

        var sqlite = _tree.NodeOf(_sqlite.Id)!;
        Assert.True(sqlite.Capabilities.HasTableTabs);
        Assert.Null(sqlite.NoTablePickerTip);

        var raised = new List<string?>();
        doc.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        doc.Config = _doc with { Name = "Renamed" };
        Assert.Contains(nameof(ConnectionNodeViewModel.NoTablePickerTip), raised);
    }

    [Fact]
    public void NoCache_ShowsTheOpenOnceRow_UntilNamesAreSaved()
    {
        var documents = new QuickOpenDocuments(_ => Task.FromResult<Core.Sessions.DocumentSession?>(null), (_, _) => Task.CompletedTask);

        var before = QuickOpenViewModel.ForAllConnections(_fx.Cache, [_doc], _ => Task.FromResult<Core.Sessions.Session?>(null),
            (_, _) => Task.CompletedTask, _fx.Status, documents: documents);
        Assert.Equal("1 connection has no cache yet — open it once", before.Notice);
        Assert.Empty(before.Results);

        _fx.Cache.SaveTableNames(_doc, ["orders"]);

        var after = QuickOpenViewModel.ForAllConnections(_fx.Cache, [_doc], _ => Task.FromResult<Core.Sessions.Session?>(null),
            (_, _) => Task.CompletedTask, _fx.Status, documents: documents);
        Assert.Null(after.Notice);
        Assert.Equal(["Orders (AWS) · orders"], Labels(after));
    }

    [Fact]
    public void ForDocumentTables_ListsTheSessionTables_AndOpensByName()
    {
        var opened = new List<string>();
        var session = new Core.Sessions.DocumentSession(_doc, _driver, new FakeDocumentClient(), ["b", "a"]);

        var vm = QuickOpenViewModel.ForDocumentTables(session, name =>
        {
            opened.Add(name);
            return Task.CompletedTask;
        });

        Assert.Equal(["a", "b"], Labels(vm).Order());
        vm.Query = "b";
        vm.ConfirmAsync().GetAwaiter().GetResult();
        Assert.Equal(["b"], opened);
    }
}
