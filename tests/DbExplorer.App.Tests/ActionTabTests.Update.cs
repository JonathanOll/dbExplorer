using Avalonia.Headless.XUnit;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Tests;

// Claude reading and changing an action tab that is already open.
public sealed partial class ActionTabTests
{
    private static ClaudeAction Same(ActionCardViewModel card, string? sql = null) =>
        new(card.Connection!.Id, card.Label, card.Description, sql ?? card.Sql, null, card.Id);

    private ClaudeAppReply Update(ActionTabViewModel tab, string? title, params ClaudeAction[] actions) =>
        _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.UpdateActions, Title: title, Actions: actions, TabId: tab.Id));

    private ClaudeAppReply Read() => _main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.ActiveTab));

    [AvaloniaFact]
    public async Task ReadingAnActionTab_GivesIdsAndSql_NeverResults()
    {
        var tab = Open(Card(_data, Count, "Count"), Card(_second, Insert, "Add"));
        await tab.Cards[0].RunCommand.ExecuteAsync(null);

        var read = Read();

        Assert.True(read.Ok, read.Message);
        Assert.Null(read.Tab);
        Assert.Equal(tab.Id, read.ActionTab!.TabId);
        Assert.Equal("Demo", read.ActionTab.Title);
        Assert.Equal(tab.Cards.Select(c => c.Id), read.ActionTab.Actions.Select(a => a.Id));
        Assert.Equal([Count, Insert], read.ActionTab.Actions.Select(a => a.Sql));
        Assert.Equal(["data", "second"], read.ActionTab.Actions.Select(a => a.ConnectionName));
        Assert.Equal("half", read.ActionTab.Actions[0].Width);
    }

    [AvaloniaFact]
    public void ATabWithAConnectionThatIsNotAllowed_IsNeitherReadNorChanged_WithOneAnswer()
    {
        var unknown = new ActionCard("x", null, Guid.NewGuid(), "gone", Count);
        var answers = new List<string?>();
        foreach (var card in new[] { Card(_prod, Count), Card(_readOnly, Count), unknown })
        {
            var tab = Open(Card(_data, Count), card);
            var read = Read();
            var update = Update(tab, null, new ClaudeAction(_data.Id, "a", null, Count));
            Assert.False(read.Ok);
            Assert.Null(read.ActionTab);
            Assert.False(update.Ok);
            Assert.Equal(2, tab.Cards.Count);
            answers.Add(read.Message);
            answers.Add(update.Message);
        }
        // Nor does it tell an id that is no tab from a tab that may not be seen.
        answers.Add(_main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.UpdateActions,
            Actions: [new ClaudeAction(_data.Id, "a", null, Count)], TabId: Guid.NewGuid())).Message);
        Assert.Single(answers.Distinct());
    }

    [AvaloniaFact]
    public void Updating_ChecksTheNewConnections()
    {
        var tab = Open(Card(_data, Count));
        foreach (var connection in new[] { _prod, _readOnly })
            Assert.False(Update(tab, null, Same(tab.Cards[0]), new ClaudeAction(connection.Id, "b", null, Count)).Ok);
        Assert.Single(tab.Cards);
        _tree.Config.Claude.Enabled = false;
        Assert.Equal(ClaudePolicy.Disabled, Update(tab, null, Same(tab.Cards[0])).Message);
    }

    private const string Secret = "sealed-blob-1234";

    // What get_active_tab hands to Claude for the SQL of the tab.
    private string Served(int action) => Read().ActionTab!.AsServed(_tree.Config, _tree.Protector).Actions[action].Sql;

    private void StoreASecret() => _tree.Config.Connections.Add(
        _data with { Id = Guid.NewGuid(), Name = "other", ProtectedPassword = Secret });

    [AvaloniaFact]
    public void SendingBackTheMaskedSql_KeepsTheRealOne_AndAnEditedCopyIsRefused()
    {
        StoreASecret();
        var sql = $"SELECT '{Secret}'";
        var tab = Open(Card(_data, sql));
        var served = Served(0);
        Assert.Equal("SELECT '***'", served);

        Assert.True(Update(tab, null, Same(tab.Cards[0], served)).Ok);
        Assert.Equal(sql, tab.Cards[0].Sql);
        Assert.False(tab.CanUndoClaude);

        Assert.False(Update(tab, null, Same(tab.Cards[0], served + " AS a")).Ok);
        Assert.Equal(sql, tab.Cards[0].Sql);

        Assert.True(Update(tab, null, Same(tab.Cards[0], "SELECT 2")).Ok);
        Assert.Equal("SELECT 2", tab.Cards[0].Sql);
    }

    [AvaloniaFact]
    public void ASqlServedCut_CannotBeChanged()
    {
        var sql = "SELECT 1 -- " + new string('a', 60_000);
        var tab = Open(Card(_data, sql));
        var served = Served(0);
        Assert.True(served.Length < sql.Length);

        Assert.True(Update(tab, null, Same(tab.Cards[0], served)).Ok);
        Assert.Equal(sql, tab.Cards[0].Sql);
        var refused = Update(tab, null, Same(tab.Cards[0], served + " edited"));
        Assert.False(refused.Ok);
        Assert.Contains("cut", refused.Message);
        Assert.False(Update(tab, null, Same(tab.Cards[0], "SELECT 2")).Ok);
        Assert.Equal(sql, tab.Cards[0].Sql);
    }

    [AvaloniaFact]
    public void OnlyInvisibleText_IsNeitherSqlNorALabel()
    {
        var tab = Open(Card(_data, Count));
        Assert.False(Update(tab, null, Same(tab.Cards[0], "\u200B")).Ok);
        Assert.False(Update(tab, null, Same(tab.Cards[0]) with { Label = "\u200B" }).Ok);
        Assert.False(_main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenActions,
            Actions: [new ClaudeAction(_data.Id, "a", null, "\u200B")])).Ok);
        Assert.Equal(Count, tab.Cards[0].Sql);
    }

    [AvaloniaFact]
    public async Task Updating_KeepsWhatDidNotChange_AndMarksTheRest()
    {
        var tab = Open(Card(_data, Count, "Count"), Card(_data, Insert, "Add"), Card(_data, "DELETE FROM t", "Delete"));
        var count = tab.Cards[0];
        await count.RunCommand.ExecuteAsync(null);
        count.IsSqlVisible = true;
        var add = tab.Cards[1];
        var id = add.Id;

        var reply = Update(tab, "Better",
            new ClaudeAction(_data.Id, "Count", null, null, null, count.Id),   // SQL left out: kept
            Same(add, sql: "INSERT INTO t VALUES (11, 'eleven')"),
            new ClaudeAction(_data.Id, "Count again\u202E", null, Count + " WHERE id > 0"));

        Assert.True(reply.Ok, reply.Message);
        Assert.Equal(tab.Id, reply.TabId);
        Assert.Equal(tab.Cards.Select(c => c.Id), reply.ActionIds);
        Assert.Same(count, tab.Cards[0]);
        Assert.NotEmpty(count.Results);
        Assert.True(count.IsSqlVisible);
        Assert.Null(count.ChangeMark);
        Assert.Equal(id, tab.Cards[1].Id);
        Assert.Equal("Changed by Claude", tab.Cards[1].ChangeMark);
        Assert.Equal("INSERT INTO t VALUES (11, 'eleven')", tab.Cards[1].Sql);
        Assert.Equal("New", tab.Cards[2].ChangeMark);
        Assert.DoesNotContain('\u202E', tab.Cards[2].Label);
        Assert.Equal("Better", tab.Heading);
        Assert.True(tab.FromClaude);
        Assert.True(tab.CanUndoClaude);
        Assert.Contains("Delete", tab.ClaudeChangeSummary);   // a removed tile is named
        Assert.Equal(3, _fx.Scalar(Count));                   // nothing ran
        Assert.Empty(Dialogs.ConfirmRequests);
    }

    [AvaloniaFact]
    public async Task AMark_GoesOnceRun_OrDismissed()
    {
        var tab = Open(Card(_data, Count));
        Assert.True(Update(tab, null, Same(tab.Cards[0], sql: "SELECT 1"), new ClaudeAction(_data.Id, "b", null, Insert)).Ok);

        await tab.Cards[0].RunCommand.ExecuteAsync(null);
        Assert.Null(tab.Cards[0].ChangeMark);
        Dialogs.ConfirmResult = false;
        await tab.Cards[1].RunCommand.ExecuteAsync(null);
        Assert.Equal("New", tab.Cards[1].ChangeMark);   // declined: not run
        tab.Cards[1].DismissMarkCommand.Execute(null);
        Assert.Null(tab.Cards[1].ChangeMark);

        tab.KeepClaudeChangesCommand.Execute(null);
        Assert.False(tab.CanUndoClaude);
    }

    [AvaloniaFact]
    public async Task Undo_BringsThePreviousVersionBack_WithItsResults()
    {
        var tab = Open(Card(_data, Count, "Count"), Card(_data, Insert, "Add"));
        var (count, add) = (tab.Cards[0], tab.Cards[1]);
        await count.RunCommand.ExecuteAsync(null);
        Assert.True(Update(tab, "Other", new ClaudeAction(_data.Id, "New one", null, Count, "full"),
            Same(count, sql: "SELECT 1")).Ok);

        tab.UndoClaudeChangesCommand.Execute(null);

        Assert.Equal([count, add], tab.Cards);
        Assert.NotEmpty(count.Results);
        Assert.Equal("Demo", tab.Heading);
        Assert.False(tab.FromClaude);
        Assert.False(tab.CanUndoClaude);
    }

    [AvaloniaFact]
    public async Task ARunningAction_IsNotTouched_AndTheUpdateIsRefused()
    {
        var tab = Open(Card(_data, Insert, "Add ten"), Card(_data, Count, "Count"));
        var add = tab.Cards[0];
        var answer = new TaskCompletionSource<bool>();
        Dialogs.OnConfirm = _ => answer.Task;   // the confirmation stays open
        var run = add.RunCommand.ExecuteAsync(null);

        foreach (var actions in new[]
        {
            new[] { Same(add, sql: "DELETE FROM t"), Same(tab.Cards[1]) },
            new[] { Same(tab.Cards[1]) },
        })
        {
            var reply = Update(tab, null, actions);
            Assert.False(reply.Ok);
            Assert.Contains("Add ten", reply.Message);
        }
        Assert.Same(add, tab.Cards[0]);
        // Left as it is: the rest of the tab may change around it.
        Assert.True(Update(tab, null, Same(tab.Cards[1], sql: "SELECT 2"), Same(add)).Ok);
        Assert.Same(add, tab.Cards[1]);

        answer.SetResult(true);
        await run;
        Assert.Equal(4, _fx.Scalar(Count));   // what was confirmed is what ran
    }

    [AvaloniaFact]
    public async Task Undo_IsRefusedWhileATileItWouldDropRuns()
    {
        var tab = Open(Card(_data, Count));
        Assert.True(Update(tab, null, Same(tab.Cards[0]), new ClaudeAction(_data.Id, "b", null, Insert)).Ok);
        var answer = new TaskCompletionSource<bool>();
        Dialogs.OnConfirm = _ => answer.Task;
        var run = tab.Cards[1].RunCommand.ExecuteAsync(null);

        tab.UndoClaudeChangesCommand.Execute(null);

        Assert.Equal(2, tab.Cards.Count);
        Assert.True(tab.CanUndoClaude);
        answer.SetResult(false);
        await run;
    }

    [AvaloniaFact]
    public async Task AnUpdatedSavedTab_IsDirty_AndUndoMakesItCleanAgain()
    {
        var tab = Proposed();
        await SaveTo(tab, "upd.dbxactions");
        Assert.False(tab.HasUnsavedWork);

        Assert.True(Update(tab, null, Same(tab.Cards[0], sql: "SELECT 42"), Same(tab.Cards[1])).Ok);
        Assert.True(tab.HasUnsavedWork);

        tab.UndoClaudeChangesCommand.Execute(null);
        Assert.False(tab.HasUnsavedWork);
    }

    [AvaloniaTheory]
    [InlineData("unknown")]
    [InlineData("twice")]
    [InlineData("sql")]
    [InlineData("width")]
    [InlineData("none")]
    public void AnUpdateThatIsNotReadable_ChangesNothing(string what)
    {
        var tab = Open(Card(_data, Count));
        var card = tab.Cards[0];
        ClaudeAction[] actions = what switch
        {
            "unknown" => [Same(card) with { Id = Guid.NewGuid() }],
            "twice" => [Same(card), Same(card)],
            "sql" => [new ClaudeAction(_data.Id, "new", null, null)],
            "width" => [Same(card) with { Width = "huge" }],
            _ => [],
        };

        Assert.False(Update(tab, null, actions).Ok);
        Assert.Same(card, Assert.Single(tab.Cards));
    }

    [AvaloniaFact]
    public async Task ClosingWithADiscardedChange_ThenReopening_ShowsTheFileAsItIs()
    {
        var tab = Proposed();
        await SaveTo(tab, "discard.dbxactions");
        tab.Cards[0].Width = TileWidth.Full;
        _edits.Choice = SaveChoice.Discard;
        await Close(tab);

        await _main.ReopenClosedTabCommand.ExecuteAsync(null);

        var back = Assert.IsType<ActionTabViewModel>(_main.ActiveTab);
        Assert.NotEqual(TileWidth.Full, back.Cards[0].Width);
        Assert.False(back.IsLayoutDirty);
    }
}
