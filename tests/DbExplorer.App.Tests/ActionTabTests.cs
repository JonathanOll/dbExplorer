using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

public sealed partial class ActionTabTests : IDisposable
{
    private readonly ScriptTabFixture _fx = new();
    private readonly ScriptTabFixture _other = new();
    private readonly ConnectionTreeViewModel _tree;
    private readonly MainViewModel _main;
    private readonly FakeProductionDialogs _production = new();
    private readonly ConnectionConfig _data, _second, _readOnly, _prod;

    private readonly FakeEditDialogs _edits = new();
    private readonly ScriptLibrary _library, _testSets;
    private readonly RecentScripts _recent;
    private static bool PickAnotherLocation(SaveScriptViewModel dialog)
    {
        dialog.ChooseAnotherLocation();
        return true;
    }

    private const string Insert = "INSERT INTO t VALUES (10, 'ten')";
    private const string Count = "SELECT COUNT(*) AS n FROM t";

    public ActionTabTests()
    {
        _data = TreeFixture.Conn("data", database: _fx.DbFile);
        _second = TreeFixture.Conn("second", database: _other.DbFile);
        _readOnly = TreeFixture.Conn("locked", database: _fx.DbFile) with { ReadOnly = true };
        _prod = TreeFixture.Conn("prod", database: _fx.DbFile) with { Environment = DbEnvironment.Production };
        var config = AppConfig.Empty();
        config.Connections.AddRange([_data, _second, _readOnly, _prod]);
        config.Claude = new ClaudeSettings
        {
            Enabled = true,
            Connections = { [_data.Id] = ClaudeAccess.SchemaAndData, [_second.Id] = ClaudeAccess.Schema, [_prod.Id] = ClaudeAccess.SchemaAndData },
        };
        _tree = _fx.Fx.CreateTree(config);
        _main = new MainViewModel(_tree, _fx.Status);
        _edits.OnSaveScript = PickAnotherLocation;   // the file picker of the test answers
        _main.UseScriptTabs(_fx.Files, _fx.Store, _edits);
        _library = new ScriptLibrary(Path.Combine(_fx.Fx.Dir, "library"));
        _recent = new RecentScripts(Path.Combine(_fx.Fx.Dir, "recent.json"));
        _main.UseScriptLibrary(_library, _recent);
        _testSets = new ScriptLibrary(Path.Combine(_fx.Fx.Dir, "testsets"), ActionSheetFile.Extension);
        _main.UseTestSets(_testSets);
        _main.UseProductionDialogs(_production);
        _main.UseClaude(new ClaudeHooks(
            @"C:\app\DbExplorer.exe", _fx.Fx.Dir, Path.Combine(_fx.Fx.Dir, "claude", "mcp.json"), Path.Combine(_fx.Fx.Dir, "library"),
            new ClaudeActivityLog(Path.Combine(_fx.Fx.Dir, "activity.jsonl")), () => null, _ => { }, _fx.Fx.Dialogs));
    }

    public void Dispose()
    {
        foreach (var tab in _main.Tabs.OfType<ActionTabViewModel>()) tab.CancelRuns();
        foreach (var session in _fx.Fx.Sessions.Open) _fx.Fx.Sessions.Close(session.Config.Id);
        _fx.Fx.Dispose();
        _other.Dispose();
    }

    private static ActionCard Card(ConnectionConfig c, string sql, string label = "Do") => new(label, null, c.Id, c.Name, sql);

    private ActionTabViewModel Open(params ActionCard[] cards) => _main.OpenActionSheet(new ActionSheet("Demo", cards), null)!;

    private FakeDialogs Dialogs => _fx.Fx.Dialogs;

    [Fact]
    public void Opening_RunsAndConnectsNothing()
    {
        var tab = Open(Card(_data, Insert), Card(_data, Count));

        Assert.Same(tab, _main.ActiveTab);
        Assert.Equal(2, tab.Cards.Count);
        Assert.All(tab.Cards, c => Assert.False(c.IsRunning));
        Assert.All(tab.Cards, c => Assert.Empty(c.Results));
        Assert.Null(_tree.FindSession(_data.Id));
        Assert.Equal(3, _fx.Scalar(Count));
        Assert.Empty(Dialogs.ConfirmRequests);
    }

    [Fact]
    public async Task ReadCard_RunsWithoutAsking_AndFillsResults()
    {
        var card = Open(Card(_data, Count)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.ConfirmRequests);
        Assert.Equal(3L, Assert.Single(card.Results).Sets[0].Rows[0][0]);
        Assert.StartsWith("1 row", card.StatusText);
        Assert.False(card.IsRunning);
        Assert.Null(card.ErrorMessage);
    }

    [Fact]
    public async Task WriteCard_Asks_AndRefusalRunsNothing()
    {
        var card = Open(Card(_data, Insert, "Add ten")).Cards[0];
        Dialogs.ConfirmResult = false;

        await card.RunCommand.ExecuteAsync(null);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.Contains("Add ten", request.Title);
        Assert.Contains("data", request.Message);
        Assert.Contains(Insert, request.Detail);
        Assert.Equal(DialogTone.Warning, request.Tone);
        Assert.Equal(3, _fx.Scalar(Count));
        Assert.Equal("Nothing was run.", card.StatusText);

        Dialogs.ConfirmResult = true;
        await card.RunCommand.ExecuteAsync(null);
        Assert.Equal(4, _fx.Scalar(Count));
        Assert.StartsWith("1 row affected", card.StatusText);
    }

    [Fact]
    public async Task DeleteWithoutWhere_IsNamed()
    {
        var card = Open(Card(_data, "DELETE FROM t")).Cards[0];
        Dialogs.ConfirmResult = false;

        await card.RunCommand.ExecuteAsync(null);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.Contains("DELETE without WHERE", request.Detail);
        Assert.Equal(DialogTone.Danger, request.Tone);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task Production_GoesThroughTheGuard()
    {
        var tab = Open(Card(_data, Count), Card(_prod, Insert));
        Assert.Equal(DbEnvironment.Production, tab.ConnectionEnvironment);
        Assert.Equal(_prod.Id, tab.Connection.Id);

        await tab.Cards[1].RunCommand.ExecuteAsync(null);
        Assert.Single(_production.Requests);
        Assert.Empty(Dialogs.ConfirmRequests);
        Assert.Equal(3, _fx.Scalar(Count));

        _production.Confirm = true;
        await tab.Cards[1].RunCommand.ExecuteAsync(null);
        Assert.Equal(4, _fx.Scalar(Count));
    }

    [Fact]
    public async Task ReadOnlyConnection_RefusesWrites_WithoutAsking()
    {
        var card = Open(Card(_readOnly, Insert)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.Empty(Dialogs.ConfirmRequests);
        Assert.True(Assert.Single(card.Results).IsBlocked);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task DeletedConnection_DisablesTheCard()
    {
        var card = Open(Card(_data, Count), Card(_second, Count)).Cards[0];
        _tree.Config.Connections.RemoveAll(c => c.Id == _data.Id);

        await card.RunCommand.ExecuteAsync(null);

        Assert.False(card.CanRun);
        Assert.Contains("no longer exists", card.DisabledReason);
        Assert.Empty(card.Results);
    }

    [Fact]
    public async Task TwoCards_RunOnTheirOwnDatabases()
    {
        var tab = Open(Card(_data, Insert), Card(_second, "DELETE FROM t WHERE id = 1"));

        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        await tab.Cards[1].RunCommand.ExecuteAsync(null);

        Assert.Equal(4, _fx.Scalar(Count));
        Assert.Equal(2, _other.Scalar(Count));
    }

    [Fact]
    public async Task Card_StopsAtTheFirstError()
    {
        var card = Open(Card(_data, "SELECT nope FROM t;\n" + Insert)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(card.Results).HasError);
        Assert.Equal("Statement 1 failed.", card.StatusText);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task OpenTransaction_IsRolledBack_AndSaid()
    {
        var card = Open(Card(_data, "BEGIN;\n" + Insert)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.Contains("rolled back", card.StatusText);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task Stop_CancelsTheRun_AndCloseCancelsToo()
    {
        var tab = Open(Card(_data, ScriptTabFixture.Endless));
        var card = tab.Cards[0];
        var run = card.RunCommand.ExecuteAsync(null);
        Assert.True(card.IsRunning);
        var second = card.RunCommand.ExecuteAsync(null);   // a double click: ignored

        card.StopCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(card.IsRunning);
        Assert.Equal("Cancelled.", card.StatusText);
        Assert.True(second.IsCompleted);
    }

    [Fact]
    public void OpenInScript_OpensTheSqlOnTheCardsConnection()
    {
        var tab = Open(Card(_data, Count), Card(_second, Insert, "Add"));

        tab.Cards[1].OpenInScriptCommand.Execute(null);

        var script = Assert.IsType<ScriptTabViewModel>(_main.ActiveTab);
        Assert.Equal(_second.Id, script.Connection.Id);
        Assert.Equal(Insert, script.Text);
        Assert.Contains("Add", script.Title);
    }

    [Fact]
    public void Connections_AreFoundByName_WhenTheIdIsUnknown()
    {
        var tab = Open(new ActionCard("a", null, Guid.NewGuid(), "second", Count), new ActionCard("b", null, Guid.Empty, "gone", Count));

        Assert.True(tab.Cards[0].CanRun);
        Assert.False(tab.Cards[1].CanRun);
        Assert.Null(_main.OpenActionSheet(new ActionSheet("x", [new ActionCard("b", null, Guid.Empty, "gone", Count)]), null));
        Assert.True(_fx.Status.IsError);
    }

    [Fact]
    public async Task Confirmation_ShowsAllTheSql_AndNamesDestructiveStatements()
    {
        var sql = string.Concat(Enumerable.Repeat("INSERT INTO t VALUES (11, 'x');\n", 40)) + "DELETE FROM t WHERE id = 11;\nDROP TABLE t;";
        var card = Open(Card(_data, sql)).Cards[0];
        Dialogs.ConfirmResult = false;

        await card.RunCommand.ExecuteAsync(null);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.Contains("DROP TABLE t", request.Detail);
        Assert.Contains("1 DELETE, 1 DROP", request.Message);
        Assert.Equal(DialogTone.Danger, request.Tone);
    }

    [Fact]
    public async Task Confirmation_IgnoresDestructiveWordsInCommentsAndStrings()
    {
        var card = Open(Card(_data, "/* drop table t */ INSERT INTO t VALUES (11, 'truncate') -- delete")).Cards[0];
        Dialogs.ConfirmResult = false;

        await card.RunCommand.ExecuteAsync(null);

        var request = Assert.Single(Dialogs.ConfirmRequests);
        Assert.DoesNotContain("Destructive", request.Message);
        Assert.Equal(DialogTone.Warning, request.Tone);
    }

    [AvaloniaFact]
    public void ConfirmDialog_ScrollsALongDetail()
    {
        var body = DialogShell.Message("m", string.Join("\n", Enumerable.Range(0, 500)));

        var scroll = Assert.Single(((Panel)body).Children.OfType<ScrollViewer>());
        Assert.True(double.IsFinite(scroll.MaxHeight));
    }

    [Fact]
    public async Task Production_ListsDestructiveStatementsFirst_WithTheSummary()
    {
        var sql = string.Concat(Enumerable.Repeat("INSERT INTO t VALUES (11, 'x');\n", 10)) + "-- " + new string('c', 200) + "\nDROP TABLE t;";
        var card = Open(Card(_prod, sql)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        var request = Assert.Single(_production.Requests);
        Assert.Contains("1 DROP", request.Action);
        Assert.StartsWith("DROP TABLE t", request.Summary[0]);
        Assert.Equal(11, request.Items.Count);
    }

    [Fact]
    public async Task UnconfirmedRun_IsReadOnly_ConfirmedOneIsNot()
    {
        var tab = Open(Card(_data, "SELECT * FROM pragma_query_only"), Card(_data, Insert + ";\nSELECT * FROM pragma_query_only"));

        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        await tab.Cards[1].RunCommand.ExecuteAsync(null);

        Assert.Equal(1L, tab.Cards[0].Results[0].Sets[0].Rows[0][0]);
        Assert.Equal(0L, tab.Cards[1].Results[^1].Sets[0].Rows[0][0]);
    }

    [Fact]
    public async Task ManyResults_AreCapped_SetsAndErrorsFirst()
    {
        var sql = string.Concat(Enumerable.Range(11, 60).Select(i => $"INSERT INTO t VALUES ({i}, 'x');\n")) + Count + ";\nSELECT nope FROM t;";
        var card = Open(Card(_data, sql)).Cards[0];

        await card.RunCommand.ExecuteAsync(null);

        Assert.Equal(20, card.Results.Count);
        Assert.Contains(card.Results, r => r.HasSets);
        Assert.True(card.Results[^1].HasError);
        Assert.Equal("and 42 more statements", card.MoreResultsText);
        Assert.Equal("Statement 62 failed.", card.StatusText);
    }

    [Fact]
    public async Task FailedFirstSave_LeavesNoEmptyFileInTheLibrary()
    {
        var tab = Proposed();
        _edits.OnSaveScript = d => d.TryConfirm();
        var path = Path.Combine(_testSets.Root, "seed data.dbxactions");
        Directory.CreateDirectory(path + ".tmp");   // the write throws

        await tab.SaveCommand.ExecuteAsync(null);

        Assert.True(_fx.Status.IsError);
        Assert.Null(tab.FilePath);
        Assert.False(File.Exists(path));
    }

    // ---- Claude ----

    private ClaudeAppReply Ask(params ClaudeAction[] actions) =>
        _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenActions, Title: "seed\u202E data", Actions: actions));

    [Fact]
    public void ClaudeRequest_OpensTheTab_WithCleanedText()
    {
        Assert.True(Ask(
            new ClaudeAction(_data.Id, "in\nsert", "d\u200B", "select 1 -- a\rdelete from t"),
            new ClaudeAction(_second.Id, "check", null, Count)).Ok);

        var tab = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Contains("Claude: seed data", tab.Title);
        Assert.Equal("in sert", tab.Cards[0].Label);
        Assert.Equal("d", tab.Cards[0].Description);
        Assert.Equal("select 1 -- a\ndelete from t", tab.Cards[0].Sql);
        Assert.Null(_tree.FindSession(_data.Id));
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public void ClaudeRequest_IsCheckedAgain()
    {
        var ok = new ClaudeAction(_data.Id, "a", null, Count);
        Assert.False(Ask().Ok);
        Assert.False(Ask(Enumerable.Repeat(ok, 21).ToArray()).Ok);
        Assert.False(Ask(ok, ok with { ConnectionId = _prod.Id }).Ok);
        Assert.False(Ask(ok with { ConnectionId = _readOnly.Id }).Ok);   // not allowed to Claude
        Assert.False(Ask(ok with { Sql = " " }).Ok);
        Assert.False(Ask(ok with { Label = "\u200B" }).Ok);
        Assert.Empty(_main.Tabs);
        for (var i = 0; i < MainViewModel.MaxProposedTabs; i++) Assert.True(Ask(ok).Ok);
        Assert.False(Ask(ok).Ok);
        Assert.False(_main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenScript, _data.Id, Sql: Count)).Ok);
        _tree.Config.Claude.Enabled = false;
        Assert.Equal(ClaudePolicy.Disabled, Ask(ok).Message);
    }

    // ---- files ----

    private string File_(string name) => _fx.TempFile(name);

    private ActionTabViewModel Proposed()
    {
        Assert.True(Ask(new ClaudeAction(_data.Id, "insert", "adds a row", Insert), new ClaudeAction(_second.Id, "check", null, Count)).Ok);
        return (ActionTabViewModel)_main.ActiveTab!;
    }

    private async Task<string> SaveTo(ActionTabViewModel tab, string name)
    {
        _fx.Files.SavePath = File_(name);
        await tab.SaveCommand.ExecuteAsync(null);
        return tab.FilePath!;
    }

    private Task Close(TabViewModel tab) => _main.CloseTabCommand.ExecuteAsync(tab);

    [Fact]
    public async Task SaveThenOpen_GivesTheSameSheet()
    {
        var tab = Proposed();
        var sheet = tab.ToSheet();
        Assert.True(tab.HasUnsavedWork);

        var path = await SaveTo(tab, "seed.dbxactions");

        Assert.False(tab.HasUnsavedWork);
        Assert.Equal("seed.dbxactions", tab.Title);
        Assert.Contains(path, _recent.Items);
        await Close(tab);
        Assert.Empty(_main.Tabs);
        Assert.Equal(0, _edits.AskCount);
        await _main.OpenScriptPathAsync(path);
        var again = Assert.IsType<ActionTabViewModel>(Assert.Single(_main.Tabs));
        Assert.Equal(sheet.Title, again.ToSheet().Title);
        Assert.Equal(sheet.Actions, again.ToSheet().Actions);
        Assert.False(again.HasUnsavedWork);
        Assert.Equal(3, _fx.Scalar(Count));
    }

    [Fact]
    public async Task FileMenuAndCtrlS_ActOnTheActionTab()
    {
        var tab = Proposed();
        Assert.True(_main.CanSaveActive);
        Assert.Equal("_Save actions", _main.SaveMenuHeader);
        _fx.Files.SavePath = File_("menu.dbxactions");
        await _main.SaveActiveCommand.ExecuteAsync(null);
        Assert.Equal(File_("menu.dbxactions"), tab.FilePath);

        _fx.Files.SavePath = File_("other");
        await _main.SaveScriptAsCommand.ExecuteAsync(null);
        Assert.Equal(File_("other.dbxactions"), tab.FilePath);

        File.Delete(tab.FilePath!);
        Assert.True(Views.MainShortcuts.Handle(_main, Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Control));
        await Eventually(() => File.Exists(tab.FilePath!));
    }

    [Fact]
    public async Task Closing_AnUnsavedTab_Asks()
    {
        var tab = Proposed();

        await Close(tab);
        Assert.Contains(tab, _main.Tabs);
        Assert.Equal(1, _edits.AskCount);

        _edits.Choice = SaveChoice.Save;
        _fx.Files.SavePath = null;   // the picker is cancelled
        _edits.OnSaveScript = _ => false;
        await Close(tab);
        Assert.Contains(tab, _main.Tabs);

        _edits.Choice = SaveChoice.Discard;
        Assert.True(await _main.ConfirmExitAsync());
        await Close(tab);
        Assert.Empty(_main.Tabs);
    }

    [Fact]
    public async Task TestSets_ListAndOpenActionFiles_ScriptsDoNot()
    {
        var tab = Proposed();
        _edits.OnSaveScript = d => d.TryConfirm();
        await tab.SaveCommand.ExecuteAsync(null);

        var path = tab.FilePath!;
        Assert.Equal(Path.Combine(_testSets.Root, "seed data.dbxactions"), path);
        Assert.Contains(_testSets.List(), e => e.Path == path);
        Assert.Empty(_library.List());
        Assert.True(_tree.RevealTab(tab));
        Assert.Equal(path, Assert.IsType<ScriptFileNodeViewModel>(_tree.SelectedNode).Path);
        var node = Assert.IsType<ScriptFileNodeViewModel>(_tree.FindScriptNode(path));
        Assert.Equal("IconPlayAll", node.IconKey);

        await Close(tab);
        await _tree.OpenScriptAsync(node);
        Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
    }

    [Fact]
    public async Task TheSameFileTwice_FocusesItsTab()
    {
        var path = await SaveTo(Proposed(), "twice.dbxactions");
        _main.NewScript(_data);

        _fx.Files.OpenPath = path;
        await _main.OpenScriptFileCommand.ExecuteAsync(null);

        Assert.Single(_main.Tabs.OfType<ActionTabViewModel>());
        Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"version\":1,\"title\":\"x\",\"actions\":null}")]
    [InlineData("{\"version\":1,\"actions\":[{\"label\":\"a\",\"connectionName\":\"nope\",\"sql\":\"select 1\"}]}")]
    public async Task ABrokenFile_OpensNothing_AndSaysWhy(string content)
    {
        var path = File_("bad.dbxactions");
        File.WriteAllText(path, content);

        await _main.OpenScriptPathAsync(path);

        Assert.Empty(_main.Tabs);
        Assert.True(_fx.Status.IsError);
    }

    [Fact]
    public async Task ReopenClosedTab_BringsItBack()
    {
        var tab = Proposed();
        await SaveTo(tab, "again.dbxactions");
        await Close(tab);

        await _main.ReopenClosedTabCommand.ExecuteAsync(null);

        var back = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.Equal(File_("again.dbxactions"), back.FilePath);
    }

    [Fact]
    public async Task SessionRestore_BringsSavedAndUnsavedTabsBack()
    {
        var store = new Core.Config.TabSessionStore(File_("session.json"));
        _main.UseTabSession(store, new Core.Config.SavedTabs(-1, []));
        _main.RestoreTabs();
        var path = await SaveTo(Proposed(), "kept.dbxactions");
        Proposed();
        _main.PersistSession();

        var saved = store.Load().Session!;
        Assert.Equal(path, Assert.Single(saved.Tabs).FilePath);

        var next = new MainViewModel(_tree, _fx.Status);
        next.UseTabSession(store, saved);
        Assert.Equal(1, next.RestoreTabs());   // no autosave store given to this one: only the saved tab
        var back = Assert.IsType<ActionTabViewModel>(Assert.Single(next.Tabs));
        Assert.Equal(path, back.FilePath);
        Assert.False(back.HasUnsavedWork);
        Assert.Single(saved.Actions!);
    }

    [Fact]
    public async Task RenamedOrDeletedInTheLibrary_TheTabFollows()
    {
        var tab = Proposed();
        _edits.OnSaveScript = d => d.TryConfirm();
        await tab.SaveCommand.ExecuteAsync(null);

        Assert.False(_tree.MoveScriptNode(tab.FilePath!, _library.CreateFolder(null, "scripts only")));
        Assert.True(_tree.MoveScriptNode(tab.FilePath!, _testSets.CreateFolder(null, "sub")));
        Assert.Equal(Path.Combine(_testSets.Root, "sub", "seed data.dbxactions"), tab.FilePath);
    }

    [Fact]
    public async Task AnActionFileSavedAmongTheScripts_Moves_AndItsOldPathStillOpens()
    {
        var old = await SaveTo(Proposed(), "lib.dbxactions");
        var path = Path.Combine(_library.Root, "lib.dbxactions");
        Directory.CreateDirectory(_library.Root);
        File.Move(old, path);
        await Close((ActionTabViewModel)_main.ActiveTab!);
        _recent.Add(path);

        _main.UseTestSets(_testSets);
        await _main.OpenScriptPathAsync(path);

        var moved = Path.Combine(_testSets.Root, "lib.dbxactions");
        Assert.Equal(moved, Assert.IsType<ActionTabViewModel>(_main.ActiveTab).FilePath);
        Assert.Contains(moved, _recent.Items);
        Assert.DoesNotContain(path, _recent.Items);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline);
            await Task.Delay(10);
        }
    }
}
