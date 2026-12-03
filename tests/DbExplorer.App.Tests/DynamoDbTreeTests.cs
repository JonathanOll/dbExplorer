using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>A DynamoDB connection in the navigator: its tables, and every relational command refusing it.</summary>
public sealed class DynamoDbTreeTests : IDisposable
{
    private readonly FakeDocumentDriver _driver = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _doc;
    private readonly ConnectionConfig _sqlite;
    private readonly ConnectionGroup _group;
    private readonly ConnectionTreeViewModel _tree;

    public DynamoDbTreeTests()
    {
        _fx = new TreeFixture(_ => _driver);
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _sqlite = TreeFixture.Conn("Shop", database: _fx.CreateSqliteFile("shop.db"));
        _group = new ConnectionGroup(Guid.NewGuid(), "Shops", [_sqlite.Id]);
        _tree = _fx.CreateTree(new AppConfig([], [_doc, _sqlite], new()) { Groups = [_group] });
    }

    public void Dispose()
    {
        foreach (var c in _driver.Clients) c.ListGate.TrySetResult();
        _fx.Dispose();
    }

    private ConnectionNodeViewModel Node => _tree.NodeOf(_doc.Id)!;

    private static DocumentTablesNodeViewModel TablesOf(ConnectionNodeViewModel node) =>
        Assert.IsType<DocumentTablesNodeViewModel>(Assert.Single(node.Children));

    [Fact]
    public async Task Connect_DocumentConnection_ShowsTablesNodeWithCount()
    {
        await _tree.ConnectAsync(Node);

        Assert.Equal(ConnectionState.Connected, Node.State);
        var tables = TablesOf(Node);
        Assert.Equal("Tables", tables.Title);
        Assert.Equal(2, tables.TableCount);
        tables.IsExpanded = true;
        Assert.Equal(["customers", "orders"], tables.Children.Select(c => c.Title));
        Assert.All(tables.Children, c => Assert.IsType<DocumentTableNodeViewModel>(c));
        Assert.Equal("Connected to Orders (AWS): 2 tables.", _fx.Status.Message);
    }

    [Fact]
    public async Task Connect_DocumentConnection_ExpandsTheTablesNode_UnderTheLimit()
    {
        await _tree.ConnectAsync(Node);

        Assert.True(TablesOf(Node).IsExpanded);
        Assert.True(Node.IsExpanded);
    }

    [Fact]
    public async Task Connect_DocumentConnection_LoadsNoRoutines_AndWritesNoMetadataCache()
    {
        await _tree.ConnectAsync(Node);
        await Task.Delay(100);   // a background routine load would have written by now

        var cacheDir = Path.Combine(_fx.Dir, "cache");
        var files = Directory.Exists(cacheDir) ? Directory.GetFiles(cacheDir, _doc.Id.ToString("N") + "*") : [];
        Assert.Empty(files);
        Assert.Null(_fx.Sessions.Find(_doc.Id));
        Assert.NotNull(_fx.Sessions.FindDocument(_doc.Id));
    }

    [Fact]
    public async Task Refresh_DocumentConnection_RelistsTables()
    {
        await _tree.ConnectAsync(Node);
        _driver.Clients.Single().Tables = ["orders", "customers", "invoices"];

        await _tree.RefreshCommand.ExecuteAsync(Node);

        var tables = TablesOf(Node);
        Assert.Equal(3, tables.TableCount);
        tables.IsExpanded = true;
        Assert.Equal(["customers", "invoices", "orders"], tables.Children.Select(c => c.Title));
        Assert.Equal("Refreshed Orders (AWS).", _fx.Status.Message);
    }

    [Fact]
    public async Task Refresh_DocumentConnection_ClosedDuringTheListing_IsANoOp()
    {
        await _tree.ConnectAsync(Node);
        var client = _driver.Clients.Single();
        client.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = _tree.RefreshCommand.ExecuteAsync(Node);
        await client.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _tree.Disconnect(_doc.Id);
        client.ListFailure = new ObjectDisposedException("DynamoDB client");
        client.ListGate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionState.Disconnected, Node.State);
        Assert.Empty(Node.Children);
        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
    }

    [Fact]
    public async Task Refresh_DocumentConnection_CancelledWhileClosing_IsANoOp()
    {
        await _tree.ConnectAsync(Node);
        var client = _driver.Clients.Single();
        client.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = _tree.RefreshCommand.ExecuteAsync(Node);
        await client.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _tree.Disconnect(_doc.Id);
        client.ListFailure = new OperationCanceledException();
        client.ListGate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionState.Disconnected, Node.State);
        Assert.Empty(Node.Children);
        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
    }

    // A disposed SDK client can fail its request as a network error: the real client then reports "Cannot reach DynamoDB".
    private static ConnectionStageException NetworkFailure() =>
        new(ConnectionStage.AwsEndpoint, "Cannot reach DynamoDB at eu-west-3: A task was canceled.");

    [Fact]
    public async Task Refresh_DocumentConnection_ClosedDuringTheListing_NetworkFailure_ShowsNoError()
    {
        await _tree.ConnectAsync(Node);
        var client = _driver.Clients.Single();
        client.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = _tree.RefreshCommand.ExecuteAsync(Node);
        await client.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _tree.Disconnect(_doc.Id);
        client.ListFailure = NetworkFailure();
        client.ListGate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionState.Disconnected, Node.State);
        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
    }

    [Fact]
    public async Task Refresh_DocumentConnection_SessionReplacedDuringTheListing_ShowsNoError()
    {
        await _tree.ConnectAsync(Node);
        var old = _driver.Clients.Single();
        old.ListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = _tree.RefreshCommand.ExecuteAsync(Node);
        await old.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        _tree.Disconnect(_doc.Id);   // as an edit does before reconnecting
        await _tree.ConnectAsync(Node);
        Assert.Equal(2, _driver.Clients.Count);
        old.ListFailure = NetworkFailure();
        old.ListGate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ConnectionState.Connected, Node.State);
        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Equal(2, TablesOf(Node).TableCount);
    }

    [Fact]
    public async Task Refresh_DocumentConnection_ListingFails_ShowsTheError()
    {
        await _tree.ConnectAsync(Node);
        _driver.Clients.Single().ListFailure = new ConnectionStageException(ConnectionStage.AwsPermission, "ListTables was refused.");

        await _tree.RefreshCommand.ExecuteAsync(Node);

        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Contains("ListTables was refused", _fx.Status.Message);
        Assert.Equal(2, TablesOf(Node).TableCount);
    }

    [Fact]
    public async Task Disconnect_DocumentConnection_DisposesTheClient()
    {
        await _tree.ConnectAsync(Node);
        var client = _driver.Clients.Single();

        _tree.DisconnectNodeCommand.Execute(Node);

        Assert.Equal(ConnectionState.Disconnected, Node.State);
        Assert.Empty(Node.Children);
        Assert.Null(_fx.Sessions.FindAny(_doc.Id));
        for (var i = 0; i < 200 && !client.Disposed; i++) await Task.Delay(10);   // the teardown runs on the thread pool
        Assert.True(client.Disposed);
    }

    [Fact]
    public async Task ConnectFailure_ShowsTheStageMessage()
    {
        _driver.NewClient = () => new FakeDocumentClient
        {
            ListFailure = new ConnectionStageException(ConnectionStage.AwsCredentials,
                "Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry."),
        };

        await _tree.ConnectAsync(Node);

        Assert.Equal(ConnectionState.Failed, Node.State);
        Assert.Contains("aws sso login --profile dev-sso", Node.ErrorMessage);
        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
    }

    [Theory]
    [InlineData("tree-new-script", "Not available for DynamoDB.")]
    [InlineData("main-new-script", "Not available for DynamoDB.")]
    [InlineData("main-open-script-file", "Not available for DynamoDB.")]
    [InlineData("tree-pick-table", "Not available for DynamoDB.")]
    [InlineData("main-table-picker", "Not available for DynamoDB.")]
    [InlineData("diagram", "No foreign keys in DynamoDB.")]
    [InlineData("palette-diagram", "No foreign keys in DynamoDB.")]
    [InlineData("add-to-group", "Not available for DynamoDB.")]
    [InlineData("add-to-group-menu", "Not available for DynamoDB.")]
    [InlineData("ensure-connected", "Not available for DynamoDB.")]
    public async Task RelationalEntryPoints_OnADocumentConnection_Refuse(string entry, string expected)
    {
        var main = new MainViewModel(_tree, _fx.Status);
        var scriptFile = Path.Combine(_fx.Dir, "a.sql");
        File.WriteAllText(scriptFile, "SELECT 1;");
        main.UseScriptTabs(new FakeScriptFiles { OpenPath = scriptFile }, null);
        var diagrams = 0;
        _tree.DiagramOpener = (_, _) => diagrams++;   // after the shell: it wires its own opener
        var editorOpened = false;
        _fx.Dialogs.OnGroupEditor = _ => editorOpened = true;

        switch (entry)
        {
            case "tree-new-script":
                _tree.NewScriptOn(Node);
                break;
            case "main-new-script":
                _tree.SelectedNode = Node;
                Assert.Null(main.NewScript());
                break;
            case "main-open-script-file":
                _tree.SelectedNode = Node;
                await main.OpenScriptFileAsync();
                break;
            case "tree-pick-table":
                _tree.PickTableOn(Node);
                await Task.Delay(50);
                break;
            case "main-table-picker":
                _tree.SelectedNode = Node;
                await main.ShowTablePickerAsync();
                break;
            case "diagram":
                _tree.ShowDiagram(Node);
                break;
            case "palette-diagram":
                var choice = DiagramChoice(main, _doc);
                Assert.Equal("No foreign keys in DynamoDB.", choice.DisabledReason);   // greyed in the palette
                await choice.Run!();   // and refused even if run anyway
                break;
            case "add-to-group":
                Assert.False(_tree.AddToGroup(_doc, _group));
                break;
            case "add-to-group-menu":
                await _tree.AddToGroupCommand.ExecuteAsync(Node);
                break;
            case "ensure-connected":
                Assert.Null(await _tree.EnsureConnectedAsync(_doc));
                break;
        }

        Assert.Equal(expected, _fx.Status.Message);
        Assert.Empty(main.Tabs);
        Assert.Null(main.QuickOpen);
        Assert.Equal(0, diagrams);
        Assert.False(editorOpened);
        Assert.Empty(_fx.Dialogs.ChooseOptions);
        Assert.Equal([_sqlite.Id], _tree.Config.Groups.Single().ConnectionIds);
        Assert.Empty(_driver.Clients);   // nothing was connected on the way
    }

    private static AppCommand DiagramChoice(MainViewModel main, ConnectionConfig connection) =>
        main.Registry.Snapshot().Single(c => c.Id == "diagram.open").Choices!().Single(c => c.Id == $"diagram.open.{connection.Id}");

    [Fact]
    public async Task PaletteDiagram_OnARelationalConnection_StillOpensTheDiagram()
    {
        var main = new MainViewModel(_tree, _fx.Status, _fx.Cache);
        var choice = DiagramChoice(main, _sqlite);
        Assert.True(choice.IsEnabled);

        await choice.Run!();

        var tab = Assert.IsType<DiagramTabViewModel>(Assert.Single(main.Tabs));
        await tab.Pending;
        Assert.Null(tab.Error);
        Assert.Equal(["users"], tab.Scene!.Model.Tables.Select(t => t.Ref.Name));
    }

    [Fact]
    public void Tooltip_DocumentConnection_ShowsRegionAndProfile()
    {
        Assert.Contains("Amazon DynamoDB · eu-west-3 · profile dev-sso", Node.Tooltip);

        Node.Config = _doc with { Aws = new AwsConfig("", AwsAuthKind.Local, Endpoint: "http://127.0.0.1:8000") };
        Assert.Contains("Amazon DynamoDB · http://127.0.0.1:8000", Node.Tooltip);
        Assert.DoesNotContain("profile", Node.Tooltip);

        Node.Config = _doc with { User = "AKIAEXAMPLE", Aws = new AwsConfig("us-east-1", AwsAuthKind.AccessKeys) };
        Assert.Contains("Amazon DynamoDB · us-east-1 · AKIAEXAMPLE", Node.Tooltip);
    }

    [Fact]
    public void ContextMenuFlags_FollowCapabilities()
    {
        var doc = Node;
        Assert.False(doc.Capabilities.HasSqlScripts);
        Assert.False(doc.Capabilities.HasDiagrams);
        Assert.False(doc.Capabilities.HasGroups);
        Assert.Equal("Not available for DynamoDB.", doc.NoScriptsTip);
        Assert.Equal("Not available for DynamoDB.", doc.NoGroupsTip);
        Assert.Equal("No foreign keys in DynamoDB.", doc.NoDiagramTip);

        var sqlite = _tree.NodeOf(_sqlite.Id)!;
        Assert.True(sqlite.Capabilities.HasSqlScripts);
        Assert.True(sqlite.Capabilities.HasDiagrams);
        Assert.True(sqlite.Capabilities.HasGroups);
        Assert.Null(sqlite.NoScriptsTip);
        Assert.Null(sqlite.NoGroupsTip);
        Assert.Null(sqlite.NoDiagramTip);
    }

    [Fact]
    public void Capabilities_AreRaisedWithTheConfig()
    {
        var raised = new List<string?>();
        Node.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Node.Config = _doc with { Name = "Renamed" };

        Assert.Contains(nameof(ConnectionNodeViewModel.Capabilities), raised);
        Assert.Contains(nameof(ConnectionNodeViewModel.NoScriptsTip), raised);
        Assert.Contains(nameof(ConnectionNodeViewModel.NoDiagramTip), raised);
        Assert.Contains(nameof(ConnectionNodeViewModel.NoGroupsTip), raised);
    }

    [Fact]
    public async Task ReadOnlyToggle_OnAConnectedDocumentNode_ReachesTheSession()
    {
        await _tree.ConnectAsync(Node);
        var session = _fx.Sessions.FindDocument(_doc.Id)!;
        Assert.False(session.Config.ReadOnly);

        _tree.ToggleReadOnlyCommand.Execute(Node);
        Assert.True(_fx.Sessions.FindDocument(_doc.Id)!.Config.ReadOnly);
        Assert.Same(session, _fx.Sessions.FindDocument(_doc.Id));

        _tree.UpdateConnection(Node.Config with { Name = "Orders (prod)" });
        Assert.Equal("Orders (prod)", _fx.Sessions.FindDocument(_doc.Id)!.Config.Name);
        Assert.True(_fx.Sessions.FindDocument(_doc.Id)!.Config.ReadOnly);
        Assert.Same(session, _fx.Sessions.FindDocument(_doc.Id));
    }

    [Fact]
    public async Task ConfigEditedWhileConnecting_ReachesTheSession()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeDocumentClient { ListGate = gate };
        _driver.NewClient = () => client;
        var connect = _tree.ConnectAsync(Node);
        await client.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Node.Config = Node.Config with { ReadOnly = true };   // as the read-only toggle does once Rebuild ran
        gate.SetResult();
        await connect;

        Assert.True(_fx.Sessions.FindDocument(_doc.Id)!.Config.ReadOnly);
    }

    [AvaloniaFact]
    public void EngineIcon_FollowsTheFamily_AndRebindsOnKindChange()
    {
        var icon = new EngineIcon { Kind = DbKind.DynamoDb };
        var window = new Window { Content = icon };
        window.Show();
        Assert.True(icon.TryFindResource("IconDocumentDb", out var documentShape));
        Assert.True(icon.TryFindResource("IconDatabase", out var databaseShape));
        Assert.Same(documentShape, icon.Data);

        icon.Kind = DbKind.Postgres;
        Assert.Same(databaseShape, icon.Data);
        icon.Kind = DbKind.DynamoDb;
        Assert.Same(documentShape, icon.Data);
        window.Close();
    }

    [Fact]
    public void GroupEditor_DoesNotOfferDocumentConnections()
    {
        var vm = new GroupEditorViewModel(_tree.Config, null);

        Assert.DoesNotContain(vm.Candidates, c => c.Id == _doc.Id);
        Assert.Contains(vm.Candidates, c => c.Id == _sqlite.Id);
        Assert.Equal(0, vm.HiddenCount);
    }
}
