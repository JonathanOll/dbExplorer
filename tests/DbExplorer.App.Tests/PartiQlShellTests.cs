using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>
/// The PartiQL tab inside the shell: New script, the split between New script and Upgrade gates, restore, close and reopen,
/// F5 and the plan menus. The capability is still dark, so most tests switch it on through <c>MainViewModel.CapabilitiesOf</c>.
/// </summary>
public sealed class PartiQlShellTests : IDisposable
{
    private readonly FakeDocumentDriver _driver = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _doc;
    private readonly ConnectionConfig _sqlite;
    private readonly ConnectionTreeViewModel _tree;
    private readonly ScriptSessionStore _store;
    private readonly FakeScriptFiles _files = new();

    public PartiQlShellTests()
    {
        _fx = new TreeFixture(_ => _driver);
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _sqlite = TreeFixture.Conn("Shop", database: _fx.CreateSqliteFile("shop.db"));
        _tree = _fx.CreateTree(new AppConfig([], [_doc, _sqlite], new()));
        _store = new ScriptSessionStore(Path.Combine(_fx.Dir, "scripts"));
    }

    public void Dispose() => _fx.Dispose();

    private ConnectionNodeViewModel DocNode => _tree.NodeOf(_doc.Id)!;

    /// <summary>A shell with PartiQL switched on for DynamoDB (what T10 ships) or left dark.</summary>
    private MainViewModel NewMain(bool partiQl = true)
    {
        var main = new MainViewModel(_tree, _fx.Status);
        main.UseScriptTabs(_files, _store, null);
        if (partiQl)
            main.CapabilitiesOf = kind => kind == DbKind.DynamoDb
                ? EngineCapabilities.For(kind) with { HasPartiQl = true }
                : EngineCapabilities.For(kind);
        return main;
    }

    private static KeyBindingService NewBindings() => new(new SettingsService(new AppSettings()));

    // ---- the gates ----

    [Fact]
    public void Dark_NewScriptOnADocumentConnection_IsRefusedWithTheSameTipAndMessage()
    {
        var main = NewMain(partiQl: false);
        _tree.SelectedNode = DocNode;

        Assert.Null(main.OpenNewScript());

        Assert.Empty(main.Tabs);
        Assert.Equal("Not available for DynamoDB.", _fx.Status.Message);
        Assert.Equal("Not available for DynamoDB.", main.NoNewScriptTip);
        Assert.False(main.CanNewScript);
        Assert.Equal("New SQL script", main.NewScriptLabel);
        Assert.Equal("Not available for DynamoDB.", DocNode.NoNewScriptTip);
    }

    [Fact]
    public void On_NewScriptGate_IsOpen_ButUpgradeKeepsItsSqlGate()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;

        Assert.Null(main.NoNewScriptTip);
        Assert.True(main.CanNewScript);
        Assert.Equal("New PartiQL script", main.NewScriptLabel);
        Assert.Equal("Not available for DynamoDB.", main.NoScriptsTip);   // Upgrade database is SQL
        Assert.False(main.CanUseScripts);
        Assert.True(main.CanNewScriptCard || !main.HasTarget);
    }

    [Fact]
    public void On_NewScript_OnADocumentConnection_OpensAPartiQlTab()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;

        var tab = Assert.IsType<PartiQlTabViewModel>(main.OpenNewScript());

        Assert.Same(tab, main.ActiveTab);
        Assert.Contains(tab, main.Tabs);
        Assert.Equal(_doc.Id, tab.Connection.Id);
        Assert.Equal("PartiQL 1", tab.Title);
        Assert.Empty(_driver.Clients);   // nothing connects until Run
    }

    [Fact]
    public void On_NewScript_OnSqlite_StillOpensAScriptTab()
    {
        var main = NewMain();
        _tree.SelectedNode = _tree.NodeOf(_sqlite.Id);

        var tab = main.OpenNewScript();

        Assert.IsType<ScriptTabViewModel>(tab);
        Assert.Equal("New SQL script", main.NewScriptLabel);
    }

    [Fact]
    public async Task On_OpenScriptFile_OnAPartiQlConnection_StillRefuses()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        _files.OpenPath = Path.Combine(_fx.Dir, "a.sql");
        File.WriteAllText(_files.OpenPath, "SELECT 1;");

        await main.OpenScriptFileAsync();

        Assert.Empty(main.Tabs);
        Assert.Equal("Not available for DynamoDB.", _fx.Status.Message);
    }

    [Fact]
    public void On_PaletteEntry_ReadsNewPartiQlScript()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;

        var entry = main.Registry.Snapshot().Single(c => c.Id == "file.new-script");

        Assert.Equal("New PartiQL script", entry.Title);
        Assert.Null(entry.DisabledReason);
    }

    // ---- shortcuts and menus ----

    [Fact]
    public void F5_OnAPartiQlTab_IsNotATableReload()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        main.OpenNewScript();

        Assert.False(MainShortcuts.Handle(NewBindings(), main, Key.F5, KeyModifiers.None));
        Assert.False(main.CanReloadActiveTab);
        Assert.Empty(_driver.Clients);
    }

    [Fact]
    public void PlanMenus_OnAPartiQlTab_SayDynamoDbHasNoPlan()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        main.OpenNewScript();

        Assert.False(main.HasActiveScript);   // plan and statistics menus stay SQL only
        Assert.Equal("DynamoDB provides no execution plan.", main.EstimatedPlanMenuTip);
        Assert.Equal("DynamoDB provides no execution plan.", main.ActualPlanMenuTip);
        Assert.Equal("DynamoDB provides no execution plan.", main.StatisticsMenuTip);
    }

    // ---- close, reopen, restore ----

    [Fact]
    public async Task Close_AsksNothing_ForgetsTheAutosave_AndReopenBringsTheTextBack()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        var tab = Assert.IsType<PartiQlTabViewModel>(main.OpenNewScript());
        tab.Text = "SELECT * FROM \"orders\" WHERE pk = 'a'";
        tab.FlushPersist();
        Assert.True(_store.Exists(tab.Id));
        Assert.False(tab.NeedsCloseConfirmation);   // no file to save: the text is kept by reopening
        Assert.False(tab.HasUnsavedWork);

        await main.CloseActiveTabAsync();

        Assert.Empty(main.Tabs);
        Assert.False(_store.Exists(tab.Id));
        await main.ReopenClosedTabAsync();
        var back = Assert.IsType<PartiQlTabViewModel>(Assert.Single(main.Tabs));
        Assert.NotSame(tab, back);
        Assert.Equal("SELECT * FROM \"orders\" WHERE pk = 'a'", back.Text);
        Assert.Empty(back.ResultTabs);
        Assert.Empty(_driver.Clients);   // reopening runs nothing
    }

    [Fact]
    public async Task Close_AnEmptyPartiQlTab_IsNotRemembered()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        main.OpenNewScript();

        await main.CloseActiveTabAsync();

        Assert.Equal(0, main.ClosedTabCount);
    }

    [Fact]
    public void LegacyRestore_RecreatesAPartiQlTabWithItsText_WithoutConnecting()
    {
        var main = NewMain();
        var id = Guid.NewGuid();
        _store.Save(id, _doc.Id, "SELECT * FROM \"orders\" WHERE pk = 'a'", null);

        Assert.Equal(1, main.RestoreScripts());

        var tab = Assert.IsType<PartiQlTabViewModel>(Assert.Single(main.Tabs));
        Assert.Equal(id, tab.Id);
        Assert.Equal("SELECT * FROM \"orders\" WHERE pk = 'a'", tab.Text);
        Assert.Same(tab, main.ActiveTab);
        Assert.Empty(tab.ResultTabs);
        Assert.Empty(_driver.Clients);
    }

    [Fact]
    public void SessionRestore_RecreatesTheRightClassPerConnection_AndSnapshotRoundTrips()
    {
        var first = NewMain();
        _tree.SelectedNode = DocNode;
        var partiQl = Assert.IsType<PartiQlTabViewModel>(first.OpenNewScript());
        partiQl.Text = "SELECT * FROM \"orders\" WHERE pk = 'a'";
        _tree.SelectedNode = _tree.NodeOf(_sqlite.Id);
        var sql = Assert.IsType<ScriptTabViewModel>(first.OpenNewScript());
        sql.Text = "SELECT 1";
        first.PersistScripts();
        var path = Path.Combine(_fx.Dir, "session.json");
        var sessionStore = new TabSessionStore(path);
        sessionStore.Save(new SavedTabs(0, [
            new SavedTab(SavedTabKind.Script, _doc.Id, ScriptId: partiQl.Id),
            new SavedTab(SavedTabKind.Script, _sqlite.Id, ScriptId: sql.Id)]));

        var second = NewMain();
        second.UseTabSession(sessionStore, sessionStore.Load().Session);
        second.SessionSaveDelay = TimeSpan.FromMinutes(5);
        Assert.Equal(2, second.RestoreTabs());

        var restored = Assert.IsType<PartiQlTabViewModel>(second.Tabs[0]);
        Assert.Equal(partiQl.Id, restored.Id);
        Assert.Equal(partiQl.Text, restored.Text);
        var restoredSql = Assert.IsType<ScriptTabViewModel>(second.Tabs[1]);
        Assert.Equal("SELECT 1", restoredSql.Text);
        Assert.Empty(_driver.Clients);
    }

    [Fact]
    public void PersistScripts_FlushesPartiQlTabs()
    {
        var main = NewMain();
        _tree.SelectedNode = DocNode;
        var tab = Assert.IsType<PartiQlTabViewModel>(main.OpenNewScript());
        tab.PersistDelay = TimeSpan.FromMinutes(5);
        tab.Text = "SELECT 1";
        Assert.False(_store.Exists(tab.Id));

        main.PersistScripts();

        Assert.True(_store.Exists(tab.Id));
    }
}
