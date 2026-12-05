using DbExplorer.App.ViewModels;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>An <see cref="IEditDialogs"/> whose item editor runs a script (the "user") on the view model.</summary>
internal sealed class ScriptedEditorDialogs : IEditDialogs
{
    public Func<DocumentItemEditorViewModel, Task>? OnEditor { get; set; }
    public List<DocumentItemEditorViewModel> Opened { get; } = [];

    public async Task<DocumentItemEditResult> EditDocumentItemAsync(DocumentItemEditorViewModel viewModel)
    {
        Opened.Add(viewModel);
        if (OnEditor is not null) await OnEditor(viewModel);
        return new DocumentItemEditResult(viewModel.Saved);
    }

    public Task<SaveChoice> AskSaveDiscardAsync(string title, string message) => throw new NotSupportedException();
    public Task<bool> ShowSqlPreviewAsync(IReadOnlyList<string> statements, string target) => throw new NotSupportedException();
    public Task<string[]?> ShowVirtualKeyDialogAsync(VirtualKeyDialogViewModel viewModel) => throw new NotSupportedException();
}

/// <summary>The editor's state: text, errors, plan, save outcomes; no window.</summary>
public sealed class DocumentItemEditorViewModelTests
{
    private static readonly TableDescription Table = new(
        "orders", [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)], [],
        "PAY_PER_REQUEST", null, null, 2, 0, null, null, "ACTIVE");

    private static DocumentItem Item(string name = "x") => new([
        new("pk", new DocString("a")), new("sk", new DocNumber("1")), new("name", new DocString(name)), new("old", new DocString("o"))]);

    private static DocumentItemEditorViewModel Edit(
        Func<EditPlan, Task<DocumentSaveResult>>? save = null, DocumentEditMode mode = DocumentEditMode.Edit,
        Func<Task<bool>>? confirm = null, string? text = null) =>
        new(mode, Table, Item(), text, save ?? (_ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Done))), confirm, TimeSpan.Zero);

    private static string Changed(string from, string to) => DocumentTypedJson.Write(Item()).Replace(from, to);

    [Fact]
    public void Edit_StartsWithTheTypedJson_AndNoChangeKeepsSaveOff()
    {
        var vm = Edit();

        Assert.Equal(DocumentTypedJson.Write(Item()), vm.Text);
        Assert.False(vm.CanSave);
        Assert.Equal(DocumentItemEditorViewModel.NoChangeText, vm.SaveTip);
        Assert.Equal("pk = \"a\", sk = 1", vm.KeyText);
        Assert.Equal("Edit item", vm.Title);
        Assert.Equal("orders", vm.TableName);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void ValidEdit_EnablesSave_AndSummarisesTheChange()
    {
        var vm = Edit();

        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");

        Assert.True(vm.CanSave);
        Assert.Empty(vm.Errors);
        Assert.Equal("Set name.", vm.ChangeSummary);
        Assert.Contains("Ctrl+Enter", vm.SaveTip);
        Assert.True(vm.IsDirty);
        Assert.StartsWith("About ", vm.SizeText);
        Assert.Null(vm.OverLimitWarning);
    }

    [Fact]
    public void Summary_SaysSetAndRemoved()
    {
        var vm = Edit();
        var edited = new DocumentItem([new("pk", new DocString("a")), new("sk", new DocNumber("1")), new("name", new DocString("q")), new("extra", new DocNumber("2"))]);

        vm.Text = DocumentTypedJson.Write(edited);

        Assert.Equal("Set name, extra, remove old.", vm.ChangeSummary);
    }

    [Fact]
    public void ParseError_DisablesSave_AndShowsLineAndColumn()
    {
        var vm = Edit();

        vm.Text = "{\n  \"pk\": { \"Q\": \"a\" }\n}";

        Assert.False(vm.CanSave);
        Assert.True(vm.HasErrors);
        var error = vm.Errors[0];
        Assert.Equal(2, error.Line);
        Assert.StartsWith("Line 2, column ", error.Display);
        Assert.Equal(error.Display, vm.SaveTip);
        Assert.Equal("", vm.ChangeSummary);
    }

    [Fact]
    public void KeyChange_ShowsThePlannerError_AndDisablesSave()
    {
        var vm = Edit();

        vm.Text = Changed("\"S\": \"a\"", "\"S\": \"b\"");

        Assert.False(vm.CanSave);
        var error = Assert.Single(vm.Errors);
        Assert.Equal(DocumentEditPlanner.KeyChangeMessage, error.Message);
        Assert.Equal(0, error.Line);
        Assert.Equal(DocumentEditPlanner.KeyChangeMessage, error.Display);
    }

    [Fact]
    public void Duplicate_PreFillsFromTheItem_AndSavesAsACreate()
    {
        EditPlan? sent = null;
        var vm = new DocumentItemEditorViewModel(
            DocumentEditMode.Duplicate, Table, Item(), null,
            plan => { sent = plan; return Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Done)); }, null, TimeSpan.Zero);

        Assert.Equal(DocumentTypedJson.Write(Item()), vm.Text);
        Assert.Equal("Duplicate item", vm.Title);
        Assert.Equal("Create", vm.SaveText);
        Assert.True(vm.CanSave);   // a create is a change even when the text is untouched
        Assert.Equal("New item with 4 attributes.", vm.ChangeSummary);
        Assert.StartsWith("Key: pk (S), sk (N)", vm.KeyText);

        vm.SaveCommand.Execute(null);

        Assert.Equal(EditPlanKind.Create, sent!.Kind);
    }

    [Fact]
    public void Create_Blank_StartsWithTheKeysOnly_AndEmptyKeyIsAnError()
    {
        var vm = new DocumentItemEditorViewModel(
            DocumentEditMode.Create, Table, null, DocumentItemEditorViewModel.BlankText(Table),
            _ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Done)), null, TimeSpan.Zero);

        Assert.Contains("\"pk\"", vm.Text);
        Assert.Contains("\"N\": \"0\"", vm.Text);
        Assert.False(vm.CanSave);
        Assert.Contains(vm.Errors, e => e.Message == DocumentEditPlanner.EmptyKeyMessage);
    }

    [Fact]
    public void OverTheLimit_WarnsButStillSaves()
    {
        var vm = Edit();
        var big = new DocumentItem([new("pk", new DocString("a")), new("sk", new DocNumber("1")), new("name", new DocString(new string('x', 410 * 1024)))]);

        vm.Text = DocumentTypedJson.Write(big);

        Assert.Equal(DocumentEditPlanner.OverLimitWarning, vm.OverLimitWarning);
        Assert.Contains("KB", vm.SizeText);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public async Task Save_Done_Closes()
    {
        var vm = Edit();
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsClosed);
        Assert.True(vm.Saved);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Save_ShowsBusy_AndIgnoresASecondSave()
    {
        var gate = new TaskCompletionSource<DocumentSaveResult>();
        var calls = 0;
        var vm = Edit(_ => { calls++; return gate.Task; });
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");

        var first = vm.SaveCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.False(vm.CanSave);
        Assert.Equal(DocumentItemEditorViewModel.SavingText, vm.SaveTip);
        vm.SaveCommand.Execute(null);
        gate.SetResult(new DocumentSaveResult(DocumentSaveStatus.Done));
        await first;

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Save_Conflict_ShowsTheBanner_AndLoadCurrentReplacesTheTextAndReplans()
    {
        var stored = new DocumentItem([new("pk", new DocString("a")), new("sk", new DocNumber("1")), new("name", new DocString("theirs")), new("old", new DocString("o"))]);
        var vm = Edit(_ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Conflict, DocumentTabViewModel.ConflictText, stored)));
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"mine\"");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Equal(DocumentTabViewModel.ConflictText, vm.Banner);
        Assert.False(vm.BannerIsError);
        Assert.True(vm.CanLoadCurrent);

        vm.LoadCurrentCommand.Execute(null);

        Assert.Equal(DocumentTypedJson.Write(stored), vm.Text);
        Assert.Null(vm.Banner);
        Assert.False(vm.CanLoadCurrent);
        Assert.False(vm.CanSave);   // now identical to what is stored
        Assert.False(vm.IsDirty);

        vm.Text = vm.Text.Replace("theirs", "merged");   // the plan compares with the stored item now

        Assert.Equal("Set name.", vm.ChangeSummary);
    }

    [Fact]
    public async Task Save_ConflictOnACreate_SaysTheKeyExists_AndOffersNoLoad()
    {
        var vm = Edit(
            _ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Conflict, DocumentTabViewModel.ConflictText, Item())),
            DocumentEditMode.Duplicate);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(DocumentItemEditorViewModel.DuplicateKeyText, vm.Banner);
        Assert.True(vm.BannerIsError);
        Assert.False(vm.CanLoadCurrent);
    }

    [Theory]
    [InlineData(DocumentSaveStatus.Missing, false)]
    [InlineData(DocumentSaveStatus.Unknown, false)]
    [InlineData(DocumentSaveStatus.Failed, true)]
    [InlineData(DocumentSaveStatus.Refused, true)]
    public async Task Save_OtherOutcomes_ShowTheirTextInTheBanner(DocumentSaveStatus status, bool error)
    {
        var vm = Edit(_ => Task.FromResult(new DocumentSaveResult(status, "the stage message")));
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsClosed);
        Assert.Equal("the stage message", vm.Banner);
        Assert.Equal(error, vm.BannerIsError);
        Assert.False(vm.CanLoadCurrent);
        Assert.True(vm.CanSave);   // the user may try again
    }

    [Fact]
    public async Task Save_Declined_ShowsNothing()
    {
        var vm = Edit(_ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Declined)));
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Null(vm.Banner);
        Assert.False(vm.IsClosed);
    }

    [Fact]
    public async Task Cancel_AsksOnlyWhenTheTextChanged()
    {
        var asked = 0;
        var answer = false;
        var vm = Edit(confirm: () => { asked++; return Task.FromResult(answer); });

        await vm.CancelCommand.ExecuteAsync(null);
        Assert.True(vm.IsClosed);
        Assert.Equal(0, asked);

        vm = Edit(confirm: () => { asked++; return Task.FromResult(answer); });
        vm.Text = Changed("\"S\": \"x\"", "\"S\": \"z\"");
        await vm.CancelCommand.ExecuteAsync(null);
        Assert.False(vm.IsClosed);
        Assert.Equal(1, asked);

        answer = true;
        await vm.CancelCommand.ExecuteAsync(null);
        Assert.True(vm.IsClosed);
        Assert.False(vm.Saved);
    }
}
