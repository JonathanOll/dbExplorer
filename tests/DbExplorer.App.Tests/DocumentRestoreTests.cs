using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>
/// Document tabs survive closing the app: what the session keeps, and that a restored tab reads nothing until the user asks
/// (or, with the opt-in setting, until a restored Query tab is selected). On a tree with a fake document driver, like
/// <see cref="DocumentShellTests"/>; replaces the global settings, hence the collection.
/// </summary>
[Collection(GlobalSettingsCollection.Name)]
public sealed class DocumentRestoreTests : IDisposable
{
    private readonly SettingsService _previous = SettingsService.Instance;
    private readonly List<TreeFixture> _fixtures = [];
    private readonly ConnectionConfig _doc;

    public DocumentRestoreTests()
    {
        SettingsService.Instance = new SettingsService(new AppSettings());
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
    }

    public void Dispose()
    {
        SettingsService.Instance = _previous;
        foreach (var fx in _fixtures) fx.Dispose();
    }

    /// <summary>One run of the app: its own tree, driver and shell, over a session file shared by every run of the test.</summary>
    private sealed record Run(TreeFixture Fx, FakeDocumentDriver Driver, ConnectionTreeViewModel Tree, MainViewModel Main);

    private string SessionPath => Path.Combine(_fixtures[0].Dir, "session.json");

    private Run NewRun()
    {
        var driver = new FakeDocumentDriver();
        var fx = new TreeFixture(_ => driver);
        _fixtures.Add(fx);
        var tree = fx.CreateTree(new AppConfig([], [_doc], new()));
        return new Run(fx, driver, tree, new MainViewModel(tree, fx.Status));
    }

    /// <summary>A run that restores <paramref name="saved"/> (null: the file as the previous run wrote it).</summary>
    private Run Restarted(SavedTabs? saved = null)
    {
        var run = NewRun();
        var store = new TabSessionStore(SessionPath);
        if (saved is not null) store.Save(saved);
        run.Main.UseTabSession(store, store.Load().Session);
        run.Main.SessionSaveDelay = TimeSpan.FromMinutes(5);   // only explicit flushes write
        run.Main.RestoreTabs();
        return run;
    }

    private static void ReloadRestoredQueries(bool on) =>
        SettingsService.Instance = new SettingsService(new AppSettings() with { Data = new AppSettings().Data with { ReloadRestoredQueries = on } });

    private SavedTab Saved(string table, string partition = "", List<SavedDocumentFilter>? filters = null, string? sortOp = null,
        Guid? connection = null) =>
        new(SavedTabKind.Document, connection ?? _doc.Id, Table: table,
            Document: new SavedDocumentQuery(null, partition, sortOp, sortOp is null ? null : "a", null, filters));

    private static int Reads(Run run) => run.Driver.Clients.Sum(c => { lock (c.Requests) return c.Requests.Count; });

    private static int Describes(Run run) => run.Driver.Clients.Sum(c => { lock (c.Described) return c.Described.Count; });

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task Restart_RestoresTheDocumentTab_NotLoaded()
    {
        // First run: a tab read once, with a key and a filter typed in, and a second one never read.
        var first = NewRun();
        var store = new TabSessionStore(SessionPath);
        first.Main.UseTabSession(store, null);
        first.Main.RestoreTabs();
        var orders = first.Main.OpenDocumentTable(_doc, "orders");
        await Until(() => Reads(first) == 1 && !orders.IsLoading);
        orders.PartitionText = "c-42";
        orders.Filters.Add(new DocumentFilterEditor { Name = "status", Value = "paid" });
        first.Main.OpenDocumentTable(_doc, "customers", restored: true);
        first.Main.ActiveTab = orders;
        first.Main.PersistSession();

        var text = File.ReadAllText(SessionPath);
        Assert.Contains("\"Kind\": \"Document\"", text);
        Assert.DoesNotContain("Description", text);
        Assert.DoesNotContain("Cursor", text);
        Assert.DoesNotContain("Items", text);

        // Second run: both tabs back as they were typed, nothing connected, described or read, even when selected.
        var second = Restarted();
        Assert.Empty(second.Driver.Clients);
        var restored = Assert.IsType<DocumentTabViewModel>(second.Main.ActiveTab);
        Assert.Equal(["orders", "customers"], second.Main.Tabs.Cast<DocumentTabViewModel>().Select(t => t.Table));
        Assert.Equal("c-42", restored.PartitionText);
        var filter = Assert.Single(restored.Filters);
        Assert.Equal(("status", FilterOp.Eq, "paid", "S"), (filter.Name, filter.Op, filter.Value, filter.Type));

        second.Main.ActiveTab = second.Main.Tabs[1];
        second.Main.ActiveTab = restored;
        await Task.Delay(100);

        Assert.Empty(second.Driver.Clients);
        Assert.Equal(0, Describes(second));
        Assert.True(restored.NotLoaded);
        Assert.Equal(DocumentTabViewModel.NotLoadedText, restored.StatusText);
        Assert.Equal(ConnectionState.Disconnected, second.Tree.NodeOf(_doc.Id)!.State);
    }

    [Fact]
    public async Task Restore_ReloadSetting_OffOnQuery_DoesNotRead()
    {
        ReloadRestoredQueries(false);
        var run = Restarted(new SavedTabs(1, [Saved("orders", "c-42"), Saved("customers")]));

        run.Main.ActiveTab = run.Main.Tabs[0];
        await Task.Delay(100);

        Assert.Empty(run.Driver.Clients);
        Assert.True(((DocumentTabViewModel)run.Main.Tabs[0]).NotLoaded);
    }

    [Fact]
    public async Task Restore_ReloadSetting_On_Query_ReadsOnSelect_Once()
    {
        ReloadRestoredQueries(true);
        // The Query tab is the active one: the start-up restore itself reads nothing (nothing runs before the first paint).
        var run = Restarted(new SavedTabs(0, [Saved("orders", "c-42"), Saved("customers")]));
        await Task.Delay(100);
        Assert.Empty(run.Driver.Clients);

        run.Main.ActiveTab = run.Main.Tabs[1];   // a Scan tab: never read on selection
        run.Main.ActiveTab = run.Main.Tabs[0];
        var orders = (DocumentTabViewModel)run.Main.Tabs[0];
        await Until(() => Reads(run) == 1 && !orders.IsLoading);

        Assert.False(orders.NotLoaded);
        var request = Assert.Single(Assert.Single(run.Driver.Clients).Requests);
        Assert.Equal("orders", request.Table);
        Assert.NotNull(request.Key);   // a Query on the saved key

        run.Main.ActiveTab = run.Main.Tabs[1];
        run.Main.ActiveTab = orders;
        await Task.Delay(100);
        Assert.Equal(1, Reads(run));   // once: selecting it again is not a request to read
        Assert.Equal(1, Describes(run));
    }

    [Fact]
    public async Task Restore_ReloadSetting_On_Scan_StillDoesNotRead()
    {
        ReloadRestoredQueries(true);
        var run = Restarted(new SavedTabs(1, [Saved("orders"), Saved("customers", "  ")]));

        run.Main.ActiveTab = run.Main.Tabs[0];
        run.Main.ActiveTab = run.Main.Tabs[1];
        run.Main.ActiveTab = run.Main.Tabs[0];
        await Task.Delay(100);

        Assert.Empty(run.Driver.Clients);
        Assert.All(run.Main.Tabs, t => Assert.True(((DocumentTabViewModel)t).NotLoaded));
    }

    [Fact]
    public void Restore_ConnectionRemoved_ReportsAProblem_AndKeepsTheOtherTabs()
    {
        var run = Restarted(new SavedTabs(0, [Saved("gone", connection: Guid.NewGuid()), Saved("orders"), Saved("customers", "c-1")]));

        Assert.Equal(["orders", "customers"], run.Main.Tabs.Cast<DocumentTabViewModel>().Select(t => t.Table));
        Assert.Contains(run.Fx.Status.History, e => e.Message.Contains("1 tab(s) were not restored: their connection no longer exists."));
        Assert.Empty(run.Driver.Clients);
    }

    [Fact]
    public void Restore_UnknownFilterOp_IsDropped_WithANote()
    {
        var run = Restarted(new SavedTabs(0,
        [
            Saved("orders", filters:
            [
                new SavedDocumentFilter("status", "Eq", "paid", "S"),
                new SavedDocumentFilter("total", "Around", "10", "N"),   // written by a later version, or edited by hand
                new SavedDocumentFilter("rank", "42", "1", "N"),           // a number is not an operator name
            ]),
            Saved("customers", "c-1", sortOp: "Near"),
            Saved("events", "e-1", sortOp: "BeginsWith"),
        ]));

        var orders = (DocumentTabViewModel)run.Main.Tabs[0];
        Assert.Equal(["status"], orders.Filters.Select(f => f.Name));
        Assert.Equal(DocumentTabViewModel.DroppedFiltersText, orders.PageHint);
        Assert.Equal(DocumentTabViewModel.NotLoadedText, orders.StatusText);
        Assert.True(orders.NotLoaded);

        var customers = (DocumentTabViewModel)run.Main.Tabs[1];
        Assert.Null(customers.SortOp);   // the sort condition is dropped, the key stays
        Assert.Equal("c-1", customers.PartitionText);
        Assert.Equal(DocumentTabViewModel.DroppedFiltersText, customers.PageHint);

        var events = (DocumentTabViewModel)run.Main.Tabs[2];
        Assert.Equal(SortOp.BeginsWith, events.SortOp);
        Assert.Null(events.PageHint);
    }

    [Fact]
    public async Task Restore_ThenF5_ConnectsAndReads()
    {
        var run = Restarted(new SavedTabs(0, [Saved("orders", "c-42")]));
        var tab = (DocumentTabViewModel)run.Main.ActiveTab!;
        Assert.Empty(run.Driver.Clients);

        Assert.True(MainShortcuts.Handle(new KeyBindingService(new SettingsService(new AppSettings())), run.Main, Key.F5, KeyModifiers.None));

        await Until(() => Reads(run) == 1 && !tab.IsLoading);
        Assert.Single(run.Driver.Clients);
        Assert.Equal(1, Describes(run));
        Assert.False(tab.NotLoaded);
        Assert.NotNull(Assert.Single(run.Driver.Clients[0].Requests).Key);
    }

    [Fact]
    public async Task Reopen_ClosedDocumentTab_IsNotLoaded()
    {
        // Even with the opt-in on and a Query typed in: only the session restore arms the read on selection.
        ReloadRestoredQueries(true);
        var run = Restarted(new SavedTabs(-1, []));
        var tab = run.Main.OpenDocumentTable(_doc, "orders");
        await Until(() => Reads(run) == 1 && !tab.IsLoading);
        tab.PartitionText = "c-42";
        run.Main.OpenDocumentTable(_doc, "customers", restored: true);
        run.Main.ActiveTab = tab;

        await run.Main.CloseActiveTabAsync();
        await run.Main.ReopenClosedTabAsync();

        var reopened = run.Main.Tabs.OfType<DocumentTabViewModel>().Single(t => t.Table == "orders");
        Assert.NotSame(tab, reopened);
        Assert.Same(reopened, run.Main.ActiveTab);
        run.Main.ActiveTab = run.Main.Tabs.First(t => t != reopened);
        run.Main.ActiveTab = reopened;
        await Task.Delay(100);

        Assert.True(reopened.NotLoaded);
        Assert.Equal("c-42", reopened.PartitionText);
        Assert.Equal(1, Reads(run));
    }
}
