using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>
/// A document tab in the shell: F5, selection, the palette, closing and reopening, the navigator and the production banner.
/// On a tree with a fake document driver (the SQLite shell base has none).
/// </summary>
public sealed class DocumentShellTests : IDisposable
{
    private readonly FakeDocumentDriver _driver = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _doc;
    private readonly ConnectionTreeViewModel _tree;
    private readonly MainViewModel _main;

    public DocumentShellTests()
    {
        _fx = new TreeFixture(_ => _driver);
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _tree = _fx.CreateTree(new AppConfig([], [_doc], new()));
        _main = new MainViewModel(_tree, _fx.Status);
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

    private FakeDocumentClient Client => _driver.Clients.Single();

    private int DescribeCount
    {
        get { lock (Client.Described) return Client.Described.Count; }
    }

    private int ReadCount
    {
        get { lock (Client.Requests) return Client.Requests.Count; }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private async Task<DocumentTabViewModel> OpenLoaded(string table = "orders")
    {
        var tab = _main.OpenDocumentTable(_doc, table);
        await Until(() => _driver.Clients.Count == 1 && !tab.IsLoading && ReadCount >= 1);
        return tab;
    }

    private static KeyBindingService NewBindings() => new(new SettingsService(new AppSettings()));

    [Fact]
    public async Task F5_OnADocumentTab_RefreshesOnce()
    {
        var tab = await OpenLoaded();
        Assert.Equal(1, DescribeCount);

        Assert.True(MainShortcuts.Handle(NewBindings(), _main, Key.F5, KeyModifiers.None));

        await Until(() => DescribeCount == 2 && ReadCount == 2 && !tab.IsLoading);
        await Task.Delay(50);
        Assert.Equal(2, DescribeCount);   // F5 describes again (forced), then reads page 1
        Assert.Equal(2, ReadCount);
    }

    [Fact]
    public async Task RefreshActiveTable_OnADocumentTab_Reads()
    {
        var tab = await OpenLoaded();

        await _main.RefreshActiveTableAsync();

        Assert.Equal(2, ReadCount);
        Assert.Null(tab.ErrorMessage);
    }

    [Fact]
    public async Task Select_ARestoredTab_DoesNotRead()
    {
        var restored = _main.OpenDocumentTable(_doc, "orders", restored: true);
        var other = _main.OpenDocumentTable(_doc, "customers", restored: true);

        _main.ActiveTab = restored;
        _main.ActiveTab = other;
        _main.ActiveTab = restored;
        await Task.Delay(100);

        Assert.Empty(_driver.Clients);   // not even connected
        Assert.True(restored.NotLoaded);
        Assert.Equal(DocumentTabViewModel.NotLoadedText, restored.StatusText);
        Assert.Equal(ConnectionState.Disconnected, _tree.NodeOf(_doc.Id)!.State);
    }

    [Fact]
    public void ContextCategories_ForADocumentTab_IsTable()
    {
        _main.OpenDocumentTable(_doc, "orders", restored: true);

        Assert.Equal(["Table"], _main.ContextCategories());
    }

    [Fact]
    public void Palette_ForADocumentTab_OffersReload_ButNoCompareDiagramOrGridEntry()
    {
        _main.OpenDocumentTable(_doc, "orders", restored: true);
        var commands = _main.Registry.Snapshot();
        AppCommand Command(string id) => commands.Single(c => c.Id == id);

        Assert.True(Command("table.reload").IsEnabled);
        Assert.All(commands.Where(c => c.Category is "Compare" or "Grid"), c => Assert.False(c.IsEnabled, c.Id));
        Assert.All(commands.Where(c => c.Category == "Diagram" && c.Id != "diagram.open"), c => Assert.False(c.IsEnabled, c.Id));
        Assert.Equal("No foreign keys in DynamoDB.", Command("diagram.neighbours").DisabledReason);
        var diagramChoice = Command("diagram.open").Choices!().Single(c => c.Id == $"diagram.open.{_doc.Id}");
        Assert.False(diagramChoice.IsEnabled);
        Assert.All(commands.Where(c => c.Category == "Table" && c.Id != "table.reload"), c => Assert.False(c.IsEnabled, c.Id));
    }

    [Fact]
    public async Task Palette_NextAndPreviousPage_PageADocumentTab()
    {
        static DocumentItem Item(string pk) => new([new KeyValuePair<string, DocumentValue>("pk", new DocString(pk))]);
        var client = new FakeDocumentClient();
        client.Pages[""] = new DocumentPage([Item("p1")], new DocumentCursor([new KeyValuePair<string, DocumentValue>("pk", new DocString("p2"))]), 1, null);
        client.Pages["p2"] = new DocumentPage([Item("p2")], null, 1, null);
        _driver.NewClient = () => client;
        var tab = await OpenLoaded();
        AppCommand Command(string id) => _main.Registry.Snapshot().Single(c => c.Id == id);

        Assert.True(Command("table.next-page").IsEnabled);
        Assert.Equal(DocumentTabViewModel.FirstPageTip, Command("table.previous-page").DisabledReason);

        await Command("table.next-page").Run!();
        Assert.Equal(2, tab.PageNumber);
        Assert.Equal(DocumentTabViewModel.LastPageTip, Command("table.next-page").DisabledReason);
        Assert.True(Command("table.previous-page").IsEnabled);

        await Command("table.previous-page").Run!();
        Assert.Equal(1, tab.PageNumber);
    }

    [Fact]
    public void Palette_NextPage_OnADocumentTabNotRead_SaysToReadFirst()
    {
        _main.OpenDocumentTable(_doc, "orders", restored: true);

        var next = _main.Registry.Snapshot().Single(c => c.Id == "table.next-page");

        Assert.Equal("Read the table first.", next.DisabledReason);
    }

    [Fact]
    public void ProductionNotice_ReadOnly_SaysWritesAreRefused()
    {
        var config = _doc with { Environment = DbEnvironment.Production, ReadOnly = true };

        var tab = new DocumentTabViewModel(config, "orders", new DocumentTabHooks((_, _) => throw new InvalidOperationException(), _fx.Dialogs));

        Assert.Equal("Production · Orders (AWS) · eu-west-3. Read-only: writes are refused.", tab.ProductionNotice);
    }

    [Fact]
    public void ProductionNotice_Writable_NamesTheEndpoint_AndSaysWritesAsk()
    {
        var config = _doc with
        {
            Environment = DbEnvironment.Production,
            ReadOnly = false,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Local, Endpoint: "http://127.0.0.1:8000"),
        };

        var tab = new DocumentTabViewModel(config, "orders", new DocumentTabHooks((_, _) => throw new InvalidOperationException(), _fx.Dialogs));

        Assert.Equal("Production · Orders (AWS) · http://127.0.0.1:8000. Writes ask for confirmation.", tab.ProductionNotice);
    }

    [Fact]
    public async Task CloseThenReopen_BringsTheFilterBarBack_NotLoaded()
    {
        var tab = await OpenLoaded();
        tab.PartitionText = "c-42";
        tab.Filters.Add(new DocumentFilterEditor { Name = "status", Value = "paid" });

        await _main.CloseActiveTabAsync();
        Assert.Empty(_main.Tabs);
        Assert.Equal("Orders (AWS) · orders", Assert.Single(_main.RecentTabs).Title);

        await _main.ReopenClosedTabAsync();

        var reopened = Assert.IsType<DocumentTabViewModel>(Assert.Single(_main.Tabs));
        Assert.NotSame(tab, reopened);
        Assert.True(reopened.NotLoaded);
        Assert.Equal("c-42", reopened.PartitionText);
        Assert.Equal("status", Assert.Single(reopened.Filters).Name);
        await Task.Delay(50);
        Assert.Equal(1, ReadCount);   // reopening is not a read
    }

    [Fact]
    public async Task Close_StopsARunningRead()
    {
        var tab = await OpenLoaded();
        Client.ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Client.ReadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = tab.RefreshAsync();
        await Client.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await _main.CloseActiveTabAsync();

        await next.WaitAsync(TimeSpan.FromSeconds(5));   // the read returns at once although the client never answers
        Assert.Null(tab.ErrorMessage);
        Assert.Empty(_main.Tabs);
    }

    [Fact]
    public async Task Reveal_SelectsTheTableNode()
    {
        var tab = await OpenLoaded();

        Assert.True(_tree.RevealTab(tab));

        var node = Assert.IsType<DocumentTableNodeViewModel>(_tree.SelectedNode);
        Assert.Equal("orders", node.Name);
    }
}
