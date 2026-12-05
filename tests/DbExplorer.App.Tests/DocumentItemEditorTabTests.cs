using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>EditItem / NewItem / DuplicateItem on the document tab: they open the editor through <see cref="IEditDialogs"/> and save through the tab.</summary>
public sealed class DocumentItemEditorTabTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly FakeDocumentDriver _driver;
    private readonly TreeFixture _fx;
    private readonly FakeProductionDialogs _prod = new() { Confirm = true };
    private readonly ScriptedEditorDialogs _editors = new();
    private readonly ConnectionConfig _conn;

    public DocumentItemEditorTabTests()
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

    public void Dispose() => _fx.Dispose();

    private static DocumentItem Item(string pk, string sk, string name) => new([
        new("pk", new DocString(pk)), new("sk", new DocNumber(sk)), new("name", new DocString(name))]);

    private async Task<DocumentTabViewModel> LoadedAsync(bool withEditors = true)
    {
        var tab = new DocumentTabViewModel(_conn, "orders", new DocumentTabHooks(
            (c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status,
            new DocumentWriteGate(new ProductionGuard(_prod)), id => _fx.Sessions.FindDocument(id), _ => true,
            withEditors ? _editors : null));
        await tab.ApplyAsync();
        Assert.Null(tab.ErrorMessage);
        return tab;
    }

    private List<object> Writes
    {
        get { lock (_client.WriteRequests) return [.. _client.WriteRequests]; }
    }

    [Fact]
    public async Task EditItem_OpensTheEditorOnTheSelectedItem_AndSavesOneUpdate()
    {
        var tab = await LoadedAsync();
        tab.SelectedRowIndex = 1;
        _client.WriteScript.Enqueue(new DocumentWriteResult(WriteOutcome.Done, Item("b", "2", "zed"), 1));
        _editors.OnEditor = async vm =>
        {
            Assert.Equal(DocumentEditMode.Edit, vm.Mode);
            Assert.Contains("\"y\"", vm.Text);
            vm.Text = vm.Text.Replace("\"y\"", "\"zed\"");
            await vm.SaveCommand.ExecuteAsync(null);
        };

        await tab.EditItemCommand.ExecuteAsync(null);

        var update = Assert.IsType<UpdateItemRequest>(Assert.Single(Writes));
        Assert.Equal("name", Assert.Single(update.Changes).Name);
        Assert.True(Assert.Single(_editors.Opened).Saved);
        Assert.Equal("Saved the item. · 1 WCU", tab.StatusText);
    }

    [Fact]
    public async Task EditRow_FromTheGridHost_OpensTheEditor()
    {
        var tab = await LoadedAsync();

        await ((IDocumentGridHost)tab).EditRowAsync(0);

        Assert.Single(_editors.Opened);
        Assert.Empty(Writes);   // nothing is written without Save
    }

    [Fact]
    public async Task NewItem_StartsFromTheKeyAttributes_AndCreates()
    {
        var tab = await LoadedAsync();
        _editors.OnEditor = async vm =>
        {
            Assert.Equal(DocumentEditMode.Create, vm.Mode);
            Assert.False(vm.CanSave);
            vm.Text = vm.Text.Replace("\"S\": \"\"", "\"S\": \"c\"");
            await vm.SaveCommand.ExecuteAsync(null);
        };

        await tab.NewItemCommand.ExecuteAsync(null);

        var put = Assert.IsType<PutItemRequest>(Assert.Single(Writes));
        Assert.Equal("pk", put.MustNotExistKey);
        Assert.Equal(3, tab.Items.Count);
        Assert.Equal(DocumentTabViewModel.CreatedHintText, tab.PageHint);
    }

    [Fact]
    public async Task DuplicateItem_PrefillsTheSelectedItem_AsACreate()
    {
        var tab = await LoadedAsync();
        tab.SelectedRowIndex = 0;
        _editors.OnEditor = vm =>
        {
            Assert.Equal(DocumentEditMode.Duplicate, vm.Mode);
            Assert.Equal(DocumentTypedJson.Write(tab.Items[0]), vm.Text);
            return Task.CompletedTask;
        };

        await tab.DuplicateItemCommand.ExecuteAsync(null);

        Assert.Single(_editors.Opened);
    }

    [Fact]
    public async Task Cancel_OfAChangedEditor_AsksThroughTheDialogService()
    {
        var tab = await LoadedAsync();
        _editors.OnEditor = async vm =>
        {
            vm.Text = vm.Text.Replace("\"x\"", "\"changed\"");
            await vm.CancelCommand.ExecuteAsync(null);
        };
        _fx.Dialogs.ConfirmResult = false;

        await tab.EditItemAsync(0);

        Assert.Contains(_fx.Dialogs.ConfirmRequests, r => r.Message == "Discard your changes?");
        Assert.False(_editors.Opened[0].IsClosed);
    }

    [Fact]
    public async Task WhenEditingIsOff_NothingOpens_AndTheStatusSaysWhy()
    {
        var tab = new DocumentTabViewModel(_conn with { ReadOnly = true }, "orders", new DocumentTabHooks(
            (c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status,
            new DocumentWriteGate(new ProductionGuard(_prod)), id => _fx.Sessions.FindDocument(id), _ => true, _editors));
        await tab.ApplyAsync();

        await tab.EditItemCommand.ExecuteAsync(null);
        await tab.NewItemCommand.ExecuteAsync(null);

        Assert.Empty(_editors.Opened);
        Assert.Equal(DocumentWriteGate.ReadOnlyText, tab.StatusText);
    }

    [Fact]
    public async Task WithoutADialogService_NothingOpens()
    {
        var tab = await LoadedAsync(withEditors: false);

        await tab.EditItemAsync(0);

        Assert.Empty(_editors.Opened);
        Assert.Empty(Writes);
    }
}
