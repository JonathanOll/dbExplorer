using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Upgrade;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>
/// Every relational feature a DynamoDB connection lacks is dimmed with the spec's sentence, on each surface that offers it
/// (palette, menus, welcome cards, search, document tab). The texts are the spec's, written out here on purpose: a test that
/// compared a constant with itself would not pin them.
/// </summary>
public sealed class DisabledFeatureTests : IDisposable
{
    private const string NoPlan = "DynamoDB provides no execution plan.";
    private const string NoDiagram = "No foreign keys in DynamoDB.";
    private const string NoSqlExport = "Not available for DynamoDB. Export as JSON or CSV.";
    private const string NotAvailable = "Not available for DynamoDB.";
    private const string NoDataSearch = "Would require a full Scan of every table.";
    private const string OneByOne = "DynamoDB items are saved one at a time from the item editor.";

    private readonly FakeDocumentDriver _driver = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _doc;
    private readonly ConnectionConfig _sqlite;
    private readonly ConnectionTreeViewModel _tree;
    private readonly MainViewModel _main;

    public DisabledFeatureTests()
    {
        _fx = new TreeFixture(_ => _driver);
        _doc = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _sqlite = TreeFixture.Conn("Shop", database: _fx.CreateSqliteFile("shop.db"));
        _tree = _fx.CreateTree(new AppConfig([], [_doc, _sqlite], new()));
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

    private AppCommand Command(string id) => _main.Registry.Snapshot().Single(c => c.Id == id);

    private AppCommand Choice(string id, ConnectionConfig connection) =>
        Command(id).Choices!().Single(c => c.Id == $"{id}.{connection.Id}");

    private DocumentTabViewModel OpenDocumentTab() => _main.OpenDocumentTable(_doc, "orders", restored: true);

    private void Select(ConnectionConfig connection) => _tree.SelectedNode = _tree.NodeOf(connection.Id);

    // ---- the table of the spec, one row per line ----

    [Theory]
    [InlineData("palette-estimated-plan", NoPlan)]
    [InlineData("palette-actual-plan", NoPlan)]
    [InlineData("menu-estimated-plan", NoPlan)]
    [InlineData("menu-actual-plan", NoPlan)]
    [InlineData("palette-statistics", NoPlan)]
    [InlineData("menu-statistics", NoPlan)]
    [InlineData("palette-diagram-neighbours", NoDiagram)]
    [InlineData("node-diagram", NoDiagram)]
    [InlineData("grid-copy-as-sql", NoSqlExport)]
    [InlineData("node-groups", NotAvailable)]
    [InlineData("palette-add-to-group", NotAvailable)]
    [InlineData("palette-upgrade", NotAvailable)]
    [InlineData("search-connection", NoDataSearch)]
    [InlineData("palette-add-row", OneByOne)]
    [InlineData("palette-review-save", OneByOne)]
    [InlineData("palette-revert", OneByOne)]
    public void Feature_OnADocumentConnection_SaysWhy(string surface, string expected)
    {
        Assert.Equal(expected, Reason(surface));
    }

    private string? Reason(string surface)
    {
        switch (surface)
        {
            case "palette-estimated-plan": OpenDocumentTab(); return Command("script.estimated-plan").DisabledReason;
            case "palette-actual-plan": OpenDocumentTab(); return Command("script.actual-plan").DisabledReason;
            case "menu-estimated-plan": OpenDocumentTab(); return _main.EstimatedPlanMenuTip;
            case "menu-actual-plan": OpenDocumentTab(); return _main.ActualPlanMenuTip;
            case "palette-statistics": OpenDocumentTab(); return Command("script.statistics").DisabledReason;
            case "menu-statistics": OpenDocumentTab(); return _main.StatisticsMenuTip;
            case "palette-diagram-neighbours": OpenDocumentTab(); return Command("diagram.neighbours").DisabledReason;
            case "node-diagram": return _tree.NodeOf(_doc.Id)!.NoDiagramTip;
            case "grid-copy-as-sql": return ((IDocumentGridHost)OpenDocumentTab()).CopyAsSqlDisabledReason;
            case "node-groups": return _tree.NodeOf(_doc.Id)!.NoGroupsTip;
            case "palette-add-to-group": return Choice("connection.add-to-group", _doc).DisabledReason;
            case "palette-upgrade":
                _tree.Config.DbUpdatePath = _fx.Dir;
                _main.UseUpgrade(new FakeUpgradeDialogs());
                Select(_doc);
                return Command("app.upgrade").DisabledReason;
            case "search-connection":
                _main.ShowSearch(SearchScope.Data);
                return _main.SearchOverlay!.Connections.Single(c => c.Config.Id == _doc.Id).DisabledReason;
            case "grid-edit": return ((IDocumentGridHost)OpenDocumentTab()).EditDisabledReasonFor(0);
            case "palette-add-row": OpenDocumentTab(); return Command("table.add-row").DisabledReason;
            case "palette-review-save": OpenDocumentTab(); return Command("table.review-save").DisabledReason;
            case "palette-revert": OpenDocumentTab(); return Command("table.revert").DisabledReason;
            default: throw new ArgumentOutOfRangeException(nameof(surface));
        }
    }

    [Fact]
    public void GridEdit_OnARestoredTab_SaysReadFirst()
    {
        Assert.Equal(DocumentTabViewModel.ReadFirstText, Reason("grid-edit"));
    }

    [Fact]
    public void TheOldNotAvailableYetText_IsGoneFromTheProduct()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "src"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var hits = Directory.EnumerateFiles(Path.Combine(root!, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("items is not available yet"))
            .ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void Texts_ComeFromOneSource()
    {
        Assert.Equal(NoPlan, ConnectionNodeViewModel.NoPlanTipFor(DbKind.DynamoDb));
        Assert.Equal(NoDiagram, ConnectionNodeViewModel.NoDiagramTipFor(DbKind.DynamoDb));
        Assert.Equal(NoSqlExport, ConnectionNodeViewModel.NoSqlExportTipFor(DbKind.DynamoDb));
        Assert.Equal(NotAvailable, ConnectionNodeViewModel.NotAvailableTip(DbKind.DynamoDb));
        Assert.Equal(NoDataSearch, ConnectionNodeViewModel.NoDataSearchTip);
        Assert.Equal(OneByOne, ConnectionNodeViewModel.ItemEditorTipFor(DbKind.DynamoDb));
    }

    [Fact]
    public void RelationalConnection_KeepsItsFeatures()
    {
        Select(_sqlite);

        Assert.Null(_main.NoScriptsTip);
        Assert.True(_main.CanNewScriptCard);
        Assert.Null(Choice("file.new-script-on", _sqlite).DisabledReason);
        Assert.Null(Choice("connection.add-to-group", _sqlite).DisabledReason);
        Assert.Null(Command("file.new-script").DisabledReason);
        Assert.Equal("IconDatabase", Choice("file.new-script-on", _sqlite).Icon);
        // No script tab: the old reason, never the DynamoDB one.
        Assert.Equal("Open a script tab first", Command("script.estimated-plan").DisabledReason);
        Assert.Equal("Open a script tab first", _main.EstimatedPlanMenuTip);
        _main.ShowSearch(SearchScope.Data);
        Assert.Null(_main.SearchOverlay!.Connections.Single(c => c.Config.Id == _sqlite.Id).DisabledReason);
    }

    // ---- phase-1 leftovers ----

    [Fact]
    public void UpgradeAndSqlScripts_StayGreyOnADocumentConnection()
    {
        Select(_doc);

        Assert.Equal(NotAvailable, _main.NoScriptsTip);
        Assert.False(_main.CanUseScripts);
    }

    [Fact]
    public void NewScript_OnADocumentConnection_IsOpenForPartiQl()
    {
        Select(_doc);

        Assert.Null(Command("file.new-script").DisabledReason);
        Assert.Null(Choice("file.new-script-on", _doc).DisabledReason);
        Assert.Null(_main.NoNewScriptTip);
        Assert.True(_main.CanNewScriptCard);
        Assert.Equal("New PartiQL script", _main.NewScriptLabel);
    }

    [Fact]
    public void PaletteConnectionRows_UseTheEngineIcon()
    {
        Assert.Equal("IconDocumentDb", Choice("file.new-script-on", _doc).Icon);
        Assert.Equal("IconDocumentDb", Choice("connection.connect", _doc).Icon);
        Assert.Equal("IconDatabase", Choice("connection.connect", _sqlite).Icon);
    }

    [Fact]
    public async Task ConnectionPicker_GoesOnToTables_SoItIsNotGreyed_AndUsesTheEngineIcon()
    {
        _tree.SelectedNode = null;
        await _main.ShowTablePickerAsync();

        var picker = Assert.IsType<QuickOpenViewModel>(_main.QuickOpen);
        Assert.Equal("IconDocumentDb", picker.Results.Single(r => r.Label == _doc.Name).Icon);
        Assert.Equal("IconDatabase", picker.Results.Single(r => r.Label == _sqlite.Name).Icon);
    }

    [Fact]
    public async Task SearchCombo_SkipsADocumentConnection_AndRefusesItsSearch()
    {
        OpenDocumentTab();   // the active tab's connection is the preferred one: it must not be chosen
        _main.ShowSearch(SearchScope.Data);
        var search = _main.SearchOverlay!;

        Assert.Equal(_sqlite.Id, search.SelectedConnection!.Id);
        var doc = search.Connections.Single(c => c.Config.Id == _doc.Id);
        Assert.False(doc.IsEnabled);
        search.SelectedChoice = doc;   // a disabled row cannot be picked
        Assert.Equal(_sqlite.Id, search.SelectedConnection!.Id);

        search.SelectedConnection = _doc;   // even if it gets there another way, nothing is read
        search.Query = "x";
        await search.SearchAsync();
        Assert.Equal(NoDataSearch, search.ErrorMessage);
        Assert.Empty(_driver.Clients);
    }

    [Theory]
    [InlineData("history")]
    [InlineData("library")]
    [InlineData("ctrl-o")]
    [InlineData("upgrade")]
    public async Task ScriptEntryPoints_OnADocumentConnection_Refuse(string entry)
    {
        var file = Path.Combine(_fx.Dir, "a.sql");
        File.WriteAllText(file, "SELECT 1;");
        _main.UseScriptTabs(new FakeScriptFiles { OpenPath = file }, null);
        var upgrade = new FakeUpgradeDialogs();
        using var dbUpdate = TempDbUpdateTree.Standard();
        _tree.Config.DbUpdatePath = dbUpdate.Root;
        _main.UseUpgrade(upgrade);
        _main.RefreshUpgradeAvailability();
        Select(_doc);

        switch (entry)
        {
            case "history":
                await _main.OpenHistoryEntryAsync(
                    new HistoryEntry(Guid.NewGuid(), DateTime.UtcNow, _doc.Id, _doc.Name, DbKind.DynamoDb, "eu-west-3", "SELECT 1", 5, 1, null),
                    run: true);
                break;
            case "library":
                await _main.OpenScriptPathAsync(file);
                break;
            case "ctrl-o":
                await _main.OpenScriptFileAsync();
                break;
            case "upgrade":
                Assert.True(_main.OpenUpgradeCommand.CanExecute(null));   // refused by the connection, not by a missing folder
                await _main.OpenUpgradeCommand.ExecuteAsync(null);
                break;
        }

        Assert.Equal(NotAvailable, _fx.Status.Message);
        Assert.Empty(_main.Tabs);
        Assert.Empty(upgrade.Upgrades);
        Assert.Empty(_driver.Clients);
    }

    [Fact]
    public void ClaudeActiveTab_OnADocumentTab_IsNotAvailable_AndNamesNothing()
    {
        _tree.Config.Claude = new ClaudeSettings { Enabled = true, Connections = { [_doc.Id] = ClaudeAccess.SchemaAndData } };
        OpenDocumentTab();

        var reply = _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.ActiveTab));

        Assert.False(reply.Ok);
        Assert.Null(reply.Tab);
        Assert.Contains("not available", reply.Message);
        Assert.DoesNotContain(_doc.Name, reply.Message);
        Assert.DoesNotContain("orders", reply.Message);
    }

    [Fact]
    public void ClaudeSettingsRow_ForADocumentConnection_DoesNotSayInteractiveSignIn()
    {
        var access = new ClaudeSettingsAccess(() => new ClaudeSettings(), () => [_doc, _sqlite], _ => true,
            new ClaudeActivityLog(Path.Combine(_fx.Dir, "activity.jsonl")), "claude mcp add");
        using var vm = new SettingsViewModel(new SettingsContext(new SettingsService(new AppSettings())) { Claude = access }, "claude");
        var page = Assert.IsType<ClaudeSettingsPage>(vm.SelectedPage);
        Assert.DoesNotContain(page.Connections, r => r.Name == _doc.Name);   // filtered out

        var row = new ClaudeConnectionRow(page, _doc);   // the guard holds even if a row were built
        Assert.Equal("Amazon DynamoDB · not available to Claude Code yet", row.Detail);
        Assert.DoesNotContain("interactive", row.Detail);
    }
}
