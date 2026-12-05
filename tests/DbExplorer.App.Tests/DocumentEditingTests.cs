using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>Editing in the document tab: the reasons it is off, and the save, create and delete flows against a scripted client.</summary>
public sealed class DocumentEditingTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly FakeDocumentDriver _driver;
    private readonly TreeFixture _fx;
    private readonly FakeProductionDialogs _prod = new() { Confirm = true };
    private ConnectionConfig _conn;
    private bool _editing = true;

    public DocumentEditingTests()
    {
        _driver = new FakeDocumentDriver { NewClient = () => _client };
        _fx = new TreeFixture(_ => _driver);
        _conn = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
        _client.Descriptions["orders"] = new TableDescription(
            "orders", [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)], [],
            "PAY_PER_REQUEST", null, null, 2, 0, null, null, "ACTIVE");
        _client.Pages[""] = new DocumentPage([Item("a", "1", "x"), Item("b", "2", "y")], null, 2, null);
    }

    public void Dispose()
    {
        _client.WriteGate.TrySetResult();
        _fx.Dispose();
    }

    private static DocumentItem Item(string pk, string sk, string name) => new([
        new("pk", new DocString(pk)), new("sk", new DocNumber(sk)), new("name", new DocString(name))]);

    private DocumentTabViewModel Tab(DocumentQuerySpec? spec = null, bool withGate = true, bool restored = false) =>
        new(_conn, "orders", new DocumentTabHooks(
            (c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status,
            withGate ? new DocumentWriteGate(new ProductionGuard(_prod)) : null,
            id => _fx.Sessions.FindDocument(id),
            _ => _editing), spec, restored);

    private async Task<DocumentTabViewModel> LoadedAsync()
    {
        var tab = Tab();
        await tab.ApplyAsync();
        Assert.Null(tab.ErrorMessage);
        return tab;
    }

    private EditPlan PlanName(DocumentTabViewModel tab, int row, string name)
    {
        var original = tab.Items[row];
        var edited = new DocumentItem([original.Attributes[0], original.Attributes[1], new("name", new DocString(name))]);
        return DocumentEditPlanner.PlanEdit(tab.Description!, original, edited);
    }

    private List<object> Writes
    {
        get { lock (_client.WriteRequests) return [.. _client.WriteRequests]; }
    }

    // ---- reasons ----

    [Fact]
    public void Reasons_DarkCapability_SaysNotAvailable()
    {
        _editing = false;
        var tab = Tab();

        Assert.Equal(ConnectionNodeViewModel.NoEditTipFor(DbKind.DynamoDb), tab.EditDisabledReasonFor(0));
        Assert.Equal(ConnectionNodeViewModel.NoEditTipFor(DbKind.DynamoDb), tab.DeleteDisabledReasonFor([0]));
    }

    [Fact]
    public async Task Reasons_InOrder()
    {
        _conn = _conn with { ReadOnly = true };
        var tab = Tab();
        Assert.Equal("This connection is read-only.", tab.EditDisabledReasonFor(0));

        _conn = _conn with { ReadOnly = false };
        tab = Tab();
        Assert.Equal("Read the table first.", tab.EditDisabledReasonFor(0));

        await tab.ApplyAsync();
        Assert.Null(tab.EditDisabledReasonFor(0));
        Assert.Equal("Select one item.", tab.EditDisabledReasonFor(-1));
        Assert.Equal("Select one item.", tab.EditDisabledReasonFor(5));
        Assert.Equal("Select one item.", tab.DeleteDisabledReasonFor([]));
        Assert.Equal("Delete one item at a time.", tab.DeleteDisabledReasonFor([0, 1]));
        Assert.Null(tab.DeleteDisabledReasonFor([1]));
        Assert.Null(tab.NewDisabledReason);
    }

    [Fact]
    public async Task Reasons_RestoredTabNotLoaded_SaysReadFirst()
    {
        var tab = Tab(restored: true);

        Assert.Equal("Read the table first.", tab.EditDisabledReasonFor(0));
        Assert.Equal("Read the table first.", tab.NewDisabledReason);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Reasons_IndexRead_Refuses()
    {
        _client.Descriptions["orders"] = _client.Descriptions["orders"] with
        {
            Indexes = [new IndexDescription("by-name", IndexKind.Global, [new KeyAttribute("name", "S", KeyRole.Partition)], "ALL", null, null)],
        };
        var tab = Tab(new DocumentQuerySpec("by-name", "x", null, []));

        await tab.ApplyAsync();

        Assert.Equal(DocumentTabViewModel.IndexReadText, tab.EditDisabledReasonFor(0));
    }

    [Fact]
    public async Task Reasons_ReadOnlyFlippedAfterOpen_UsesTheLiveConfig()
    {
        var tab = await LoadedAsync();
        Assert.Null(tab.EditDisabledReasonFor(0));

        _fx.Sessions.FindDocument(_conn.Id)!.UpdateConfig(_conn with { ReadOnly = true });

        Assert.Equal("This connection is read-only.", tab.EditDisabledReasonFor(0));
        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);
        Assert.Equal(DocumentSaveStatus.Refused, result.Status);
        Assert.Empty(Writes);
    }

    // ---- edit ----

    [Fact]
    public async Task Save_SendsThePlannersRequest_AndShowsTheServersItem()
    {
        var tab = await LoadedAsync();
        var plan = PlanName(tab, 0, "z");
        var stored = new DocumentItem([new("pk", new DocString("a")), new("sk", new DocNumber("1.50")), new("name", new DocString("z"))]);
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.Done, stored, 1));

        var result = await tab.SaveEditAsync(plan, 0);

        Assert.True(result.IsDone);
        var sent = Assert.IsType<UpdateItemRequest>(Assert.Single(Writes));
        Assert.Equal(plan.Update, sent);
        var check = Assert.Single(sent.Expected);
        Assert.Equal("name", check.Name);
        Assert.Equal(new DocString("x"), check.Expected);
        Assert.Equal("1.50", Assert.IsType<DocNumber>(tab.Items[0].Attributes[1].Value).Text);
        Assert.Equal("z", tab.Rows[0].Values[tab.GridColumns.Select(c => c.Name).ToList().IndexOf("name")]);
        Assert.Equal(0, tab.SelectedRowIndex);
        Assert.Equal("Saved the item. · 1 WCU", tab.StatusText);
        Assert.Equal(2, tab.Items.Count);
    }

    [Fact]
    public async Task Save_NoChange_SendsNothing()
    {
        var tab = await LoadedAsync();
        var plan = PlanName(tab, 0, "x");

        var result = await tab.SaveEditAsync(plan, 0);

        Assert.Equal(DocumentSaveStatus.Refused, result.Status);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Save_ConditionFailedWithItem_ReportsConflict_AndKeepsTheRow()
    {
        var tab = await LoadedAsync();
        var current = Item("a", "1", "other");
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.ConditionFailed, current, null));

        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Conflict, result.Status);
        Assert.Equal(DocumentTabViewModel.ConflictText, result.Message);
        Assert.Same(current, result.CurrentItem);
        Assert.Equal(new DocString("x"), tab.Items[0].Attributes[2].Value);
    }

    [Fact]
    public async Task Save_ConditionFailedWithoutItem_ReportsMissing_AndKeepsTheRow()
    {
        var tab = await LoadedAsync();
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.ConditionFailed, null, null));

        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Missing, result.Status);
        Assert.Equal("This item no longer exists. Nothing was saved.", result.Message);
        Assert.Equal(2, tab.Items.Count);
    }

    [Fact]
    public async Task Save_Failure_ShowsTheMessage_AndKeepsTheRow()
    {
        var tab = await LoadedAsync();
        _client.WriteScript.Enqueue(new InvalidOperationException("boom"));

        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Failed, result.Status);
        Assert.Contains("boom", result.Message);
        Assert.Equal(new DocString("x"), tab.Items[0].Attributes[2].Value);
    }

    [Fact]
    public async Task Save_CancelledDuringTheCall_IsUnknown()
    {
        var tab = await LoadedAsync();
        _client.WriteGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.WriteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var save = tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);
        await _client.WriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        tab.Close();
        var result = await save.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(DocumentSaveStatus.Unknown, result.Status);
        Assert.Equal(DocumentTabViewModel.UnknownOutcomeText, result.Message);
        Assert.Equal(new DocString("x"), tab.Items[0].Attributes[2].Value);
    }

    [Fact]
    public async Task Save_WhileAnotherRuns_IsIgnored()
    {
        var tab = await LoadedAsync();
        _client.WriteGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.WriteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);
        await _client.WriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var second = await tab.SaveEditAsync(PlanName(tab, 1, "q"), 1);
        _client.WriteGate.SetResult();
        await first;

        Assert.Equal(DocumentSaveStatus.Busy, second.Status);
        Assert.Single(Writes);
    }

    [Fact]
    public async Task Save_SessionClosedMidFlight_ReportsTheClosedConnection()
    {
        var tab = await LoadedAsync();
        _client.WriteScript.Enqueue(new ObjectDisposedException("client"));

        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Failed, result.Status);
        Assert.Equal(DocumentTabViewModel.ConnectionClosedText, result.Message);
    }

    [Fact]
    public async Task Save_WithoutAGate_NeverWrites()
    {
        var tab = Tab(withGate: false);
        await tab.ApplyAsync();

        var result = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Refused, result.Status);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Save_OnProduction_AsksOnce_AndDeclineSendsNothing()
    {
        _conn = _conn with { Environment = DbEnvironment.Production };
        var tab = await LoadedAsync();
        _prod.Confirm = false;

        var declined = await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0);

        Assert.Equal(DocumentSaveStatus.Declined, declined.Status);
        Assert.Empty(Writes);
        var request = Assert.Single(_prod.Requests);
        Assert.Equal("Update 1 item in \"orders\"", request.Action);
        Assert.Equal(["pk = \"a\", sk = 1"], request.Summary);

        _prod.Confirm = true;
        Assert.True((await tab.SaveEditAsync(PlanName(tab, 0, "z"), 0)).IsDone);
        Assert.Single(Writes);
    }

    [Fact]
    public async Task NothingIsWritten_WithoutACommand()
    {
        var tab = await LoadedAsync();
        await tab.RefreshAsync();
        await tab.ApplyAsync();

        Assert.Empty(Writes);
    }

    // ---- create ----

    [Fact]
    public async Task Create_AppendsTheItem_AndSaysToReread()
    {
        var tab = await LoadedAsync();
        var plan = DocumentEditPlanner.PlanCreate(tab.Description!, Item("c", "3", "n"));
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.Done, null, 1));

        var result = await tab.SaveEditAsync(plan, -1);

        Assert.True(result.IsDone);
        var put = Assert.IsType<PutItemRequest>(Assert.Single(Writes));
        Assert.Equal("pk", put.MustNotExistKey);
        Assert.Equal(3, tab.Items.Count);
        Assert.Equal(3, tab.Rows.Count);
        Assert.Equal(2, tab.SelectedRowIndex);
        Assert.Equal("Created. Press F5 to read the table again.", tab.PageHint);
        Assert.StartsWith("Created the item.", tab.StatusText);
    }

    [Fact]
    public async Task Create_ExistingKey_ReportsConflict_AndAppendsNothing()
    {
        var tab = await LoadedAsync();
        var plan = DocumentEditPlanner.PlanCreate(tab.Description!, Item("a", "1", "n"));
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.ConditionFailed, Item("a", "1", "x"), null));

        var result = await tab.SaveEditAsync(plan, -1);

        Assert.Equal(DocumentSaveStatus.Conflict, result.Status);
        Assert.Equal(2, tab.Items.Count);
    }

    // ---- delete ----

    [Fact]
    public async Task Delete_Confirmed_RemovesTheRow()
    {
        var tab = await LoadedAsync();
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.Done, null, 1));

        var result = await tab.DeleteItemAsync(0);

        Assert.True(result.IsDone);
        var request = Assert.IsType<DeleteItemRequest>(Assert.Single(Writes));
        Assert.Equal("a", Assert.IsType<DocString>(request.Key.Attributes[0].Value).Text);
        var confirm = Assert.Single(_fx.Dialogs.ConfirmRequests);
        Assert.Equal("Delete item", confirm.Title);
        Assert.Equal("Delete the item pk = \"a\", sk = 1 from \"orders\"? This cannot be undone.", confirm.Message);
        Assert.Equal(DialogTone.Danger, confirm.Tone);
        Assert.Single(tab.Items);
        Assert.Single(tab.Rows);
        Assert.Equal("Deleted the item. · 1 item shown · 1 WCU", tab.StatusText);
    }

    [Fact]
    public async Task Delete_Declined_SendsNothing()
    {
        var tab = await LoadedAsync();
        _fx.Dialogs.ConfirmResult = false;

        var result = await tab.DeleteItemAsync(0);

        Assert.Equal(DocumentSaveStatus.Declined, result.Status);
        Assert.Empty(Writes);
        Assert.Equal(2, tab.Items.Count);
    }

    [Fact]
    public async Task Delete_OnProduction_UsesOneDialog()
    {
        _conn = _conn with { Environment = DbEnvironment.Production };
        var tab = await LoadedAsync();

        var result = await tab.DeleteItemAsync(1);

        Assert.True(result.IsDone);
        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        var request = Assert.Single(_prod.Requests);
        Assert.Equal("Delete 1 item from \"orders\"", request.Action);
    }

    [Fact]
    public async Task Delete_ReadOnly_NeverAsks_NorWrites()
    {
        var tab = await LoadedAsync();
        _fx.Sessions.FindDocument(_conn.Id)!.UpdateConfig(_conn with { ReadOnly = true });

        var result = await tab.DeleteItemAsync(0);

        Assert.Equal(DocumentSaveStatus.Refused, result.Status);
        Assert.Empty(_fx.Dialogs.ConfirmRequests);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Delete_ConditionFailed_RemovesTheRowToo()
    {
        var tab = await LoadedAsync();
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.ConditionFailed, null, null));

        var result = await tab.DeleteItemAsync(0);

        Assert.Equal(DocumentSaveStatus.Missing, result.Status);
        Assert.Equal("This item no longer exists.", result.Message);
        Assert.Single(tab.Items);
    }

    [Fact]
    public async Task Delete_SeveralRows_IsRefusedByTheGridHost()
    {
        var tab = await LoadedAsync();
        var host = (IDocumentGridHost)tab;

        Assert.Equal("Delete one item at a time.", host.DeleteDisabledReasonFor([0, 1]));
        await host.DeleteRowsAsync([0, 1]);

        Assert.Empty(Writes);
    }
}
