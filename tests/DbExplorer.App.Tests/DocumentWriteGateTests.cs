using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

public class DocumentWriteGateTests
{
    private readonly FakeProductionDialogs _dialogs = new();

    private static ConnectionConfig Doc(DbEnvironment env = DbEnvironment.None, bool readOnly = false, string? endpoint = null) =>
        TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Environment = env,
            ReadOnly = readOnly,
            Aws = new AwsConfig("eu-west-3", Endpoint: endpoint),
        };

    private DocumentWriteGate Gate(Func<Guid, ConnectionConfig?>? latest = null, Func<DateTime>? now = null) =>
        new(new ProductionGuard(_dialogs, latest, now));

    [Fact]
    public async Task ReadOnly_Refuses_WithoutADialog()
    {
        var decision = await Gate().AskAsync(Doc(DbEnvironment.Production, readOnly: true), WriteKind.Update, "orders", ["id = \"a\""], null);

        Assert.Equal(WriteDecision.RefusedReadOnly, decision);
        Assert.Empty(_dialogs.Requests);
        Assert.Equal("This connection is read-only.", DocumentWriteGate.ReadOnlyText);
    }

    [Fact]
    public async Task Development_Allows_WithoutADialog()
    {
        var decision = await Gate().AskAsync(Doc(), WriteKind.Create, "orders", ["id = \"a\""], null);

        Assert.Equal(WriteDecision.Allowed, decision);
        Assert.Empty(_dialogs.Requests);
    }

    [Fact]
    public async Task Production_AsksOnce_WithTheActionLineAndKeyLines()
    {
        _dialogs.Confirm = true;

        var decision = await Gate().AskAsync(Doc(DbEnvironment.Production), WriteKind.Update, "orders", ["pk = \"a\", sk = 3"], null);

        Assert.Equal(WriteDecision.Allowed, decision);
        var request = Assert.Single(_dialogs.Requests);
        Assert.Equal("Update 1 item in \"orders\"", request.Action);
        Assert.Equal(["pk = \"a\", sk = 3"], request.Summary);
    }

    [Fact]
    public async Task ActionLines_ForEachKind()
    {
        _dialogs.Confirm = true;
        var gate = Gate();
        var prod = Doc(DbEnvironment.Production);

        await gate.AskAsync(prod, WriteKind.Create, "orders", ["k"], null);
        await gate.AskAsync(prod, WriteKind.Delete, "orders", ["k"], null);
        await gate.AskAsync(prod, WriteKind.PartiQl, "orders", ["a", "b"], null);

        Assert.Equal(
            ["Create 1 item in \"orders\"", "Delete 1 item from \"orders\"", "Run 2 PartiQL statements that write"],
            _dialogs.Requests.Select(r => r.Action));
    }

    [Fact]
    public async Task ManyItems_AreSummarisedAtEight()
    {
        _dialogs.Confirm = true;
        var items = Enumerable.Range(1, 11).Select(i => $"s{i}").ToList();

        await Gate().AskAsync(Doc(DbEnvironment.Production), WriteKind.PartiQl, "orders", items, null);

        var summary = Assert.Single(_dialogs.Requests).Summary;
        Assert.Equal(9, summary.Count);
        Assert.Equal("… and 3 more", summary[^1]);
    }

    [Fact]
    public async Task Decline_ReturnsDeclined()
    {
        _dialogs.Confirm = false;

        Assert.Equal(WriteDecision.Declined,
            await Gate().AskAsync(Doc(DbEnvironment.Production), WriteKind.Update, "orders", ["k"], null));
    }

    [Fact]
    public async Task WithoutADialog_ProductionIsDeclined() =>
        Assert.Equal(WriteDecision.Declined,
            await new DocumentWriteGate(new ProductionGuard()).AskAsync(Doc(DbEnvironment.Production), WriteKind.Update, "orders", ["k"], null));

    [Fact]
    public async Task LatestSettingsSayingProduction_Asks_EvenWhenTheTabConfigSaysDev()
    {
        var tab = Doc();
        var gate = Gate(_ => tab with { Environment = DbEnvironment.Production });

        await gate.AskAsync(tab, WriteKind.Update, "orders", ["k"], null);

        Assert.Single(_dialogs.Requests);
    }

    [Fact]
    public async Task Snooze_AppliesToSameTabAndConnection_ForFiveMinutes_NotToOthers()
    {
        var now = new DateTime(2026, 1, 1);
        var gate = Gate(now: () => now);
        var shop = Doc(DbEnvironment.Production);
        var approval = new ProductionApproval();
        _dialogs.Confirm = _dialogs.DontAskAgain = true;

        await gate.AskAsync(shop, WriteKind.Update, "orders", ["k"], approval);
        await gate.AskAsync(shop, WriteKind.Update, "orders", ["k"], approval);
        Assert.Single(_dialogs.Requests);

        await gate.AskAsync(shop with { Id = Guid.NewGuid() }, WriteKind.Update, "orders", ["k"], approval);   // another connection
        await gate.AskAsync(shop with { Name = "renamed" }, WriteKind.Update, "orders", ["k"], approval);     // changed config
        await gate.AskAsync(shop, WriteKind.Update, "orders", ["k"], new ProductionApproval());               // another tab
        Assert.Equal(4, _dialogs.Requests.Count);

        now += ProductionGuard.SnoozeDuration;
        await gate.AskAsync(shop, WriteKind.Update, "orders", ["k"], approval);
        Assert.Equal(5, _dialogs.Requests.Count);
    }

    [Fact]
    public async Task Delete_NeverOffersSnooze_AndNeverUsesIt()
    {
        _dialogs.Confirm = _dialogs.DontAskAgain = true;
        var gate = Gate();
        var shop = Doc(DbEnvironment.Production);
        var approval = new ProductionApproval();

        await gate.AskAsync(shop, WriteKind.Update, "orders", ["k"], approval);   // snoozes the tab
        await gate.AskAsync(shop, WriteKind.Delete, "orders", ["k"], approval);

        Assert.Equal(2, _dialogs.Requests.Count);
        Assert.False(_dialogs.Requests[1].CanSnooze);
    }

    [Fact]
    public void ProductionTarget_ForDynamoDb_WithAndWithoutEndpoint()
    {
        var aws = ProductionTarget.Of(Doc(DbEnvironment.Production));
        var local = ProductionTarget.Of(Doc(DbEnvironment.Production, endpoint: "http://127.0.0.1:8000"));

        Assert.Equal(("AWS", "eu-west-3"), (aws.Server, aws.Database));
        Assert.Equal(("http://127.0.0.1:8000", "eu-west-3"), (local.Server, local.Database));
    }

    [Fact]
    public void ProductionTarget_ForSqlKinds_IsUnchanged()
    {
        var sqlite = ProductionTarget.Of(TreeFixture.Conn("a", database: "x.db"));
        var pg = ProductionTarget.Of(TreeFixture.Conn("b", database: "shop", kind: DbKind.Postgres) with { Port = 5432 });

        Assert.Equal("SQLite file", sqlite.Server);
        Assert.Equal(("localhost:5432", "shop"), (pg.Server, pg.Database));
    }

    [Fact]
    public void DocumentNotice_SaysWritesAskForConfirmation_OnlyWhenEditing()
    {
        var c = Doc(DbEnvironment.Production);

        Assert.Equal("Production · Orders (AWS) · eu-west-3", TabViewModel.DocumentNotice(c, editing: false));
        Assert.Equal("Production · Orders (AWS) · eu-west-3. Writes ask for confirmation.", TabViewModel.DocumentNotice(c, editing: true));
        Assert.Equal("Production · Orders (AWS) · eu-west-3. Read-only: writes are refused.",
            TabViewModel.DocumentNotice(c with { ReadOnly = true }, editing: true));
    }
}
