using DbExplorer.App.ViewModels;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

/// <summary>Action tabs come back after a restart like script tabs: unsaved ones and unsaved layouts included.</summary>
public sealed class ActionTabRestoreTests : IDisposable
{
    private const string Insert = "INSERT INTO t VALUES (10, 'ten')";
    private const string Count = "SELECT COUNT(*) AS n FROM t";

    private readonly ScriptTabFixture _fx = new();
    private readonly FakeEditDialogs _edits = new();
    private readonly ConnectionConfig _data, _second;
    private readonly AppConfig _config = AppConfig.Empty();
    private readonly ConnectionTreeViewModel _tree;
    private readonly TabSessionStore _session;
    private readonly List<MainViewModel> _mains = [];

    public ActionTabRestoreTests()
    {
        _data = TreeFixture.Conn("data", database: _fx.DbFile);
        _second = TreeFixture.Conn("second", database: _fx.DbFile);
        _config.Connections.AddRange([_data, _second]);
        _tree = _fx.Fx.CreateTree(_config);
        _session = new TabSessionStore(_fx.TempFile("session.json"));
    }

    public void Dispose()
    {
        foreach (var tab in _mains.SelectMany(m => m.Tabs.OfType<ActionTabViewModel>())) tab.Close();
        _fx.Fx.Dispose();
    }

    private string Copies => Path.Combine(_fx.Store.Folder, "actions");

    private string[] CopyFiles() => Directory.Exists(Copies) ? Directory.GetFiles(Copies, "*.json") : [];

    /// <summary>A run of the app over the same data folder, restored.</summary>
    private MainViewModel Run(bool useStore = true)
    {
        var main = new MainViewModel(_tree, _fx.Status);
        main.UseScriptTabs(_fx.Files, useStore ? _fx.Store : null, _edits);
        main.UseTabSession(_session, _session.Load().Session);
        main.SessionSaveDelay = TimeSpan.FromMinutes(5);
        main.RestoreTabs();
        _mains.Add(main);
        return main;
    }

    private static void Quit(MainViewModel main)
    {
        main.PersistScripts();
        main.PersistSession();
    }

    private ActionCard Card(string sql, string label = "Do", ConnectionConfig? on = null) =>
        new(label, null, (on ?? _data).Id, (on ?? _data).Name, sql);

    private static ActionTabViewModel Open(MainViewModel main, params ActionCard[] cards) =>
        main.OpenActionSheet(new ActionSheet("Demo", cards), null)!;

    private async Task<string> Save(ActionTabViewModel tab, string name)
    {
        _fx.Files.SavePath = _fx.TempFile(name);
        await tab.SaveAsAsync();
        return tab.FilePath!;
    }

    [Fact]
    public async Task AnUnsavedTab_ComesBack_InPlace_WithItsLayout_WithoutPrompt_AndRunsNothing()
    {
        var main = Run();
        main.NewScript(_data);
        var tab = Open(main, Card(Insert, "insert"), Card(Count, "check", _second));
        main.NewScript(_data)!.Text = "select 1";
        tab.Move(tab.Cards[1], 0);
        tab.Cards[0].Width = TileWidth.Full;
        tab.Cards[1].IsSqlVisible = true;
        main.ActiveTab = tab;

        Assert.True(await main.ConfirmExitAsync());
        Assert.Equal(0, _edits.AskCount);
        Quit(main);
        var next = Run();

        Assert.Equal(3, next.Tabs.Count);
        var back = Assert.IsType<ActionTabViewModel>(next.Tabs[1]);
        Assert.Same(back, next.ActiveTab);
        Assert.Null(back.FilePath);
        Assert.True(back.HasUnsavedWork);
        Assert.Equal(["check", "insert"], back.Cards.Select(c => c.Label));
        Assert.Equal(TileWidth.Full, back.Cards[0].Width);
        Assert.True(back.Cards[1].IsSqlVisible);
        Assert.False(back.Cards[0].IsSqlVisible);
        Assert.All(back.Cards, c => Assert.Empty(c.Results));
        Assert.Null(_tree.FindSession(_data.Id));
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task AnUnsavedLayoutOfASavedTab_ComesBackDirty_AndGoesCleanWhenPutBack()
    {
        var main = Run();
        var tab = Open(main, Card(Insert, "insert"), Card(Count, "check"));
        var path = await Save(tab, "a.dbxactions");
        Assert.Empty(CopyFiles());
        tab.Move(tab.Cards[1], 0);

        Assert.True(await main.ConfirmExitAsync());
        Assert.Equal(0, _edits.AskCount);
        Quit(main);
        var back = Assert.IsType<ActionTabViewModel>(Assert.Single(Run().Tabs));

        Assert.Equal(path, back.FilePath);
        Assert.True(back.IsLayoutDirty);
        Assert.Equal(["check", "insert"], back.Cards.Select(c => c.Label));
        back.Move(back.Cards[1], 0);
        Assert.False(back.HasUnsavedWork);
    }

    [Fact]
    public async Task ClaudesTab_StaysMarkedAsClaudes_AndAWriteStillAsks()
    {
        _config.Claude = new ClaudeSettings { Enabled = true, Connections = { [_data.Id] = ClaudeAccess.SchemaAndData } };
        var main = Run();
        Assert.True(main.HandleClaudeRequest(new Core.Claude.ClaudeAppRequest(Core.Claude.ClaudeAppRequest.OpenActions,
            Title: "seed", Actions: [new Core.Claude.ClaudeAction(_data.Id, "insert", "adds a row", Insert)])).Ok);
        Quit(main);

        var back = Assert.IsType<ActionTabViewModel>(Assert.Single(Run().Tabs));

        Assert.True(back.FromClaude);
        Assert.Equal("Claude: seed", back.Title);
        _fx.Fx.Dialogs.ConfirmResult = false;
        await back.Cards[0].RunCommand.ExecuteAsync(null);
        Assert.Single(_fx.Fx.Dialogs.ConfirmRequests);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public void ADeletedConnection_DisablesItsCard_AndKeepsTheTab()
    {
        var main = Run();
        Open(main, Card(Count));
        Quit(main);
        _config.Connections.Remove(_data);
        _config.Connections.Add(TreeFixture.Conn("data", database: _fx.DbFile));   // same name: the button must not move to it

        var back = Assert.IsType<ActionTabViewModel>(Assert.Single(Run().Tabs));

        var card = Assert.Single(back.Cards);
        Assert.False(card.CanRun);
        Assert.Contains("no longer exists", card.DisabledReason);
    }

    [Fact]
    public void ACrash_BeforeTheSessionWasWritten_StillBringsTheTabBack()
    {
        var main = Run();
        _session.Save(new SavedTabs(-1, []));
        File.SetLastWriteTimeUtc(_session.FilePath, DateTime.UtcNow.AddMinutes(-1));
        Open(main, Card(Count));   // killed here: no flush, no session write

        Assert.IsType<ActionTabViewModel>(Assert.Single(Run().Tabs));
    }

    [Fact]
    public void WithoutASessionFile_UnsavedTabsStillComeBack()
    {
        var main = Run();
        Open(main, Card(Count));
        File.Delete(_session.FilePath);

        Assert.IsType<ActionTabViewModel>(Assert.Single(Run().Tabs));
    }

    [Fact]
    public async Task TheCopy_IsDeleted_WhenSaved_OrDiscarded()
    {
        var main = Run();
        var tab = Open(main, Card(Count));
        Assert.Single(CopyFiles());
        await Save(tab, "b.dbxactions");
        Assert.Empty(CopyFiles());

        var other = Open(main, Card(Insert));
        _edits.Choice = SaveChoice.Discard;
        await main.CloseTabCommand.ExecuteAsync(other);
        Assert.Equal(1, _edits.AskCount);
        Assert.Empty(CopyFiles());
    }

    [Fact]
    public async Task WithoutAWorkingAutosave_ExitAsks_AndDiscardForgetsTheTab()
    {
        var main = Run(useStore: false);
        Open(main, Card(Count));
        _edits.Choice = SaveChoice.Discard;

        Assert.True(await main.ConfirmExitAsync());
        Assert.Equal(1, _edits.AskCount);
        Quit(main);

        Assert.Empty(Run().Tabs);
    }

    [Fact]
    public void AnOlderBuild_SeesNoNewKind_AndNothingForAnUnsavedTab()
    {
        var main = Run();
        Open(main, Card(Count));
        Quit(main);

        var saved = _session.Load().Session!;
        Assert.Empty(saved.Tabs);
        Assert.Empty(_fx.Store.LoadAll());   // an older build would show a copy found there as a script
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"fromClaude":false,"bound":[],"sheet":{"version":1,"title":"x","actions":null}}""")]
    [InlineData("""{"bound":7,"sheet":7}""")]
    public void AHostileCopy_OpensNothing_IsSaid_AndKept(string text)
    {
        var main = Run();
        Open(main, Card(Count));
        Quit(main);
        var file = Assert.Single(CopyFiles());
        var id = Guid.ParseExact(Path.GetFileNameWithoutExtension(file), "N");
        new ScriptSessionStore(Copies).Save(id, _data.Id, text, null);

        Assert.Empty(Run().Tabs);
        Assert.True(_fx.Status.IsError);
        Assert.Single(CopyFiles());
    }
}
