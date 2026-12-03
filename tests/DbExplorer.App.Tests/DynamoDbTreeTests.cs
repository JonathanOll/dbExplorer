using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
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
    public async Task Connect_DocumentConnection_LoadsNoRoutines_AndWritesOnlyTheTableNames()
    {
        await _tree.ConnectAsync(Node);
        await Task.Delay(100);   // a background routine load would have written by now

        var cacheDir = Path.Combine(_fx.Dir, "cache");
        var files = Directory.Exists(cacheDir) ? Directory.GetFiles(cacheDir, _doc.Id.ToString("N") + "*") : [];
        Assert.Equal(_doc.Id.ToString("N") + ".json", Path.GetFileName(Assert.Single(files)));   // the names, never a .routines.json
        Assert.Equal(["customers", "orders"], _fx.Cache.Load(_doc).Select(t => t.Ref.Name).Order());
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
    public void ReadOnlyTooltip_DoesNotMentionScripts()
    {
        Node.Config = _doc with { ReadOnly = true };
        var lines = Node.Tooltip.Split(Environment.NewLine);
        Assert.Contains("Read-only", lines);
        Assert.DoesNotContain("script", Node.Tooltip, StringComparison.OrdinalIgnoreCase);

        // A relational connection keeps the longer line: its scripts do refuse writes.
        var sqlite = _tree.NodeOf(_sqlite.Id)!;
        sqlite.Config = _sqlite with { ReadOnly = true };
        Assert.Contains("Read-only: no editing, scripts refuse writes", sqlite.Tooltip);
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
        Assert.True(doc.Capabilities.HasTableTabs);   // "Go to table…" stays enabled: the picker lists the tables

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

    // ---- keys and indexes under a table ----

    private static readonly TableDescription Orders = new(
        "orders",
        [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)],
        [new IndexDescription("gsi1", IndexKind.Global, [new KeyAttribute("gk", "S", KeyRole.Partition)], "ALL", null, null)],
        "PAY_PER_REQUEST", null, null, 10, 2048, null, null, "ACTIVE");

    private async Task<(DocumentTableNodeViewModel Table, FakeDocumentClient Client)> ConnectedTableAsync(string name = "orders")
    {
        await _tree.ConnectAsync(Node);
        var client = _driver.Clients.Single();
        client.Descriptions["orders"] = Orders;
        var tables = TablesOf(Node);
        tables.IsExpanded = true;
        return (Assert.IsType<DocumentTableNodeViewModel>(tables.Children.Single(c => c.Title == name)), client);
    }

    private static (DocumentKeysNodeViewModel Keys, DocumentIndexesNodeViewModel Indexes) Groups(DocumentTableNodeViewModel table)
    {
        table.IsExpanded = true;
        Assert.Equal(2, table.Children.Count);
        return (Assert.IsType<DocumentKeysNodeViewModel>(table.Children[0]),
            Assert.IsType<DocumentIndexesNodeViewModel>(table.Children[1]));
    }

    [Fact]
    public async Task ExpandTable_ShowsKeysAndIndexes()
    {
        var (table, _) = await ConnectedTableAsync();
        var (keys, indexes) = Groups(table);
        Assert.Equal("Keys", keys.Title);
        Assert.Equal("Indexes", indexes.Title);

        keys.IsExpanded = true;
        await keys.LoadAsync();
        indexes.IsExpanded = true;
        await indexes.LoadAsync();

        Assert.Equal(["pk (S)", "sk (N)"], keys.Children.Select(c => c.Title));
        Assert.All(keys.Children, c => Assert.IsType<DocumentKeyNodeViewModel>(c));
        Assert.All(keys.Children, c => Assert.Equal("IconKey", ((DocumentKeyNodeViewModel)c).IconKey));
        Assert.Equal(["gsi1 · global · gk (S) · ALL"], indexes.Children.Select(c => c.Title));
        Assert.Equal("IconIndex", Assert.IsType<DocumentIndexNodeViewModel>(Assert.Single(indexes.Children)).IconKey);
    }

    [Fact]
    public async Task Keys_PartitionComesFirst_AndAnIndexListsAllItsKeysAndItsProjection()
    {
        var (table, client) = await ConnectedTableAsync();
        client.Descriptions["orders"] = Orders with
        {
            Keys = [new KeyAttribute("sk", "N", KeyRole.Sort), new KeyAttribute("pk", "S", KeyRole.Partition)],
            Indexes =
            [
                new IndexDescription("gsi1", IndexKind.Global,
                    [new KeyAttribute("gk", "S", KeyRole.Partition), new KeyAttribute("gs", "N", KeyRole.Sort)], "ALL", null, null),
                new IndexDescription("lsi1", IndexKind.Local,
                    [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("ls", "B", KeyRole.Sort)], "KEYS_ONLY", null, null),
            ],
        };
        var (keys, indexes) = Groups(table);

        keys.IsExpanded = true;
        await keys.LoadAsync();
        indexes.IsExpanded = true;
        await indexes.LoadAsync();

        Assert.Equal(["pk (S)", "sk (N)"], keys.Children.Select(c => c.Title));
        Assert.Equal(["gsi1 · global · gk (S), gs (N) · ALL", "lsi1 · local · pk (S), ls (B) · KEYS_ONLY"],
            indexes.Children.Select(c => c.Title));
    }

    [Fact]
    public async Task Indexes_None_ShowsAMessage()
    {
        var (table, client) = await ConnectedTableAsync();
        client.Descriptions["orders"] = Orders with { Indexes = [] };
        var (_, indexes) = Groups(table);

        indexes.IsExpanded = true;
        await indexes.LoadAsync();

        var message = Assert.IsType<MessageNodeViewModel>(Assert.Single(indexes.Children));
        Assert.Equal("No indexes", message.Title);
    }

    [Fact]
    public async Task DescribeFailure_ShowsTheStageMessageInTheNode()
    {
        var (table, client) = await ConnectedTableAsync();
        client.DescribeFailure = new ConnectionStageException(ConnectionStage.AwsPermission, "DescribeTable was refused for orders.");
        var (keys, _) = Groups(table);

        keys.IsExpanded = true;
        await keys.LoadAsync();

        var message = Assert.IsType<MessageNodeViewModel>(Assert.Single(keys.Children));
        Assert.Contains("DescribeTable was refused for orders.", message.Title);
        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);

        // collapse and expand retries, and a failure was not cached
        client.DescribeFailure = null;
        keys.IsExpanded = false;
        keys.IsExpanded = true;
        await keys.LoadAsync();
        Assert.Equal(["pk (S)", "sk (N)"], keys.Children.Select(c => c.Title));
    }

    [Fact]
    public async Task DescribeIsNotCalledUntilExpanded()
    {
        var (table, client) = await ConnectedTableAsync();
        Assert.True(table.HasUnrealizedChildren);
        Assert.Empty(client.Described);

        var (keys, indexes) = Groups(table);   // the table is open: its two groups exist, still nothing described
        Assert.Empty(client.Described);

        keys.IsExpanded = true;
        await keys.LoadAsync();
        Assert.Equal(["orders"], client.Described);

        indexes.IsExpanded = true;   // served by the session's cache
        await indexes.LoadAsync();
        Assert.Equal(["orders"], client.Described);
    }

    [Fact]
    public async Task Describe_AfterADisconnect_ShowsNoError()
    {
        var (table, client) = await ConnectedTableAsync();
        var (keys, _) = Groups(table);
        _tree.Disconnect(_doc.Id);

        keys.IsExpanded = true;
        await keys.LoadAsync();

        Assert.NotEqual(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Empty(client.Described);
    }

    [Fact]
    public async Task Filter_DoesNotMatchTheFixedGroupTitles()
    {
        var (table, _) = await ConnectedTableAsync();
        Groups(table);

        _tree.FilterText = "Keys";

        Assert.True(_tree.NoMatch);
    }
    // ---- opening a table ----

    private static TaskCompletionSource Pending() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static int ReadCount(FakeDocumentClient client)
    {
        lock (client.Requests) return client.Requests.Count;
    }

    [Fact]
    public async Task OpenTable_OnDoubleClick_AddsAnUnloadedThenLoadingTab()
    {
        var main = new MainViewModel(_tree, _fx.Status);
        var (table, client) = await ConnectedTableAsync();
        client.ReadGate = Pending();

        await _tree.OpenDocumentTableAsync(table);   // what Activate (double-click, Enter, menu "Open") calls

        var tab = Assert.IsType<DocumentTabViewModel>(Assert.Single(main.Tabs));
        Assert.Same(tab, main.ActiveTab);
        Assert.Equal("orders", tab.Table);
        Assert.Equal(_doc.Id, tab.Connection.Id);
        Assert.Empty(tab.Rows);
        await client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(tab.IsLoading);

        client.ReadGate.SetResult();
        await Until(() => !tab.IsLoading);
        Assert.Equal(1, ReadCount(client));
        Assert.Null(tab.ErrorMessage);
        Assert.Equal("Scan", tab.ModeText);
        Assert.Null(_fx.Sessions.Find(_doc.Id));   // no relational path was reached
    }

    [Fact]
    public async Task OpenTable_Twice_ReusesTheTab()
    {
        var main = new MainViewModel(_tree, _fx.Status);
        var (table, client) = await ConnectedTableAsync();
        await _tree.OpenDocumentTableAsync(table);
        var first = Assert.IsType<DocumentTabViewModel>(Assert.Single(main.Tabs));
        await Until(() => !first.IsLoading && ReadCount(client) == 1);
        main.NewScript(_sqlite);   // another tab in front

        await _tree.OpenDocumentTableAsync(table);

        Assert.Same(first, Assert.Single(main.Tabs.OfType<DocumentTabViewModel>()));
        Assert.Same(first, main.ActiveTab);
        await Task.Delay(50);
        Assert.Equal(1, ReadCount(client));   // showing it again is not a read
    }

    [Fact]
    public async Task OpenTable_ConnectionFails_ShowsTheStageMessage_AndAddsNoTab()
    {
        var main = new MainViewModel(_tree, _fx.Status);
        var (table, _) = await ConnectedTableAsync();
        _tree.Disconnect(_doc.Id);   // the node was listed by a session that is now closed
        _driver.NewClient = () => new FakeDocumentClient
        {
            ListFailure = new ConnectionStageException(ConnectionStage.AwsCredentials,
                "Your AWS sign-in has expired. Run \"aws sso login --profile dev-sso\" in a terminal, then retry."),
        };

        await _tree.OpenDocumentTableAsync(table);

        Assert.Empty(main.Tabs);
        Assert.Equal(ConnectionState.Failed, Node.State);
        Assert.Equal(StatusSeverity.Error, _fx.Status.Severity);
        Assert.Contains("aws sso login --profile dev-sso", _fx.Status.Message);
    }

    [Fact]
    public async Task OpenTable_ClosesOnDisconnect_Not()
    {
        var main = new MainViewModel(_tree, _fx.Status);
        var (table, client) = await ConnectedTableAsync();
        await _tree.OpenDocumentTableAsync(table);
        var tab = Assert.IsType<DocumentTabViewModel>(Assert.Single(main.Tabs));
        await Until(() => !tab.IsLoading && ReadCount(client) == 1);

        // a read in flight when the connection is closed: the tab stays and says how to read again
        client.ReadGate = Pending();
        client.ReadEntered = Pending();
        var refresh = tab.RefreshAsync();
        await client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _tree.Disconnect(_doc.Id);
        client.ReadFailure = new ObjectDisposedException("DynamoDB client");
        client.ReadGate.SetResult();
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(tab, Assert.Single(main.Tabs));
        Assert.Equal(DocumentTabViewModel.ConnectionClosedText, tab.ErrorMessage);

        // F5 reconnects through the navigator and reads again
        await tab.RefreshAsync();
        Assert.Null(tab.ErrorMessage);
        Assert.Equal(ConnectionState.Connected, Node.State);
        Assert.Equal(2, _driver.Clients.Count);
    }
}
