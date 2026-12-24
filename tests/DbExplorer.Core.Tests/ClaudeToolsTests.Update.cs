using DbExplorer.Core.Claude;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public sealed partial class ClaudeToolsTests
{
    private ClaudeActionTab ActionTab(params Guid[] connections) => new(Guid.NewGuid(), "seed",
        connections.Select((c, i) => new ClaudeActionInfo(Guid.NewGuid(), c, "x", "a" + i, null, $"select {i} -- {Password}")).ToList());

    [Fact]
    public async Task ActiveActionTab_IsCheckedAgain_AndScrubbed()
    {
        var tab = ActionTab(_schema.Id, _data.Id);
        _app.Reply = new ClaudeAppReply(true) { ActionTab = tab };
        var read = await Ok("get_active_tab");
        Assert.Equal(tab.TabId.ToString(), read.GetProperty("tab").GetString());
        var first = read.GetProperty("actions")[0];
        Assert.Equal(tab.Actions[0].Id.ToString(), first.GetProperty("id").GetString());
        Assert.Equal("schema", first.GetProperty("connection").GetString());
        Assert.Equal("select 0 -- ***", first.GetProperty("sql").GetString());

        foreach (var other in new[] { _prod.Id, _hidden.Id, Guid.NewGuid() })
        {
            _app.Reply = new ClaudeAppReply(true) { ActionTab = ActionTab(_data.Id, other) };
            Assert.DoesNotContain("select", await Refused("get_active_tab"));
        }
    }

    [Fact]
    public async Task ActiveActionTab_GivesThePresentation_Scrubbed()
    {
        var tab = ActionTab(_data.Id);
        tab = tab with
        {
            Description = $"intro {Password}", Icon = "money",
            Actions = [tab.Actions[0] with { Section = $"s {Password}", Icon = "add", Note = $"note {Password}" }],
        };
        _app.Reply = new ClaudeAppReply(true) { ActionTab = tab };

        var read = await Ok("get_active_tab");

        Assert.Equal(("intro ***", "money"), (read.GetProperty("description").GetString(), read.GetProperty("icon").GetString()));
        var action = read.GetProperty("actions")[0];
        Assert.Equal("s ***", action.GetProperty("section").GetString());
        Assert.Equal("add", action.GetProperty("icon").GetString());
        Assert.Equal("note ***", action.GetProperty("note").GetString());
    }

    [Fact]
    public async Task UpdateActions_TakesAnEmptyTextAsARemoval()
    {
        _app.Reply = new ClaudeAppReply(true);
        var id = Guid.NewGuid().ToString();

        var reply = await Call("update_action_tab", new
        {
            tab = Guid.NewGuid().ToString(), description = "", icon = "",
            actions = new object[] { new { id, label = "a", connection = "schema", section = "", icon = "", note = "" } },
        });

        Assert.False(reply.IsError, reply.Text);
        var request = Assert.Single(_app.Requests);
        Assert.Equal(("", ""), (request.Description, request.Icon));
        var action = request.Actions![0];
        Assert.Equal(("", "", ""), (action.Section, action.Icon, action.Note));
    }

    [Fact]
    public async Task ActiveActionTab_CutsLongSql_AndSaysSo()
    {
        var tab = ActionTab(_data.Id, _data.Id);
        tab = tab with { Actions = [tab.Actions[0] with { Sql = new string('a', 90_000) }, tab.Actions[1]] };
        _app.Reply = new ClaudeAppReply(true) { ActionTab = tab };

        var actions = (await Ok("get_active_tab")).GetProperty("actions");

        Assert.True(actions[0].GetProperty("sql_cut").GetBoolean());
        Assert.True(actions[0].GetProperty("sql").GetString()!.Length <= ClaudeText.MaxOutput);
        Assert.False(actions[1].TryGetProperty("sql_cut", out _));
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("label")]
    public async Task OpeningOrUpdating_WithOnlyInvisibleText_IsRefused(string field)
    {
        var action = new { label = field == "label" ? "\u200B" : "a", connection = "data", sql = field == "sql" ? "\u200B" : "select 1" };

        await Refused("open_action_tab", new { actions = new object[] { action } });
        await Refused("update_action_tab", new
        {
            tab = Guid.NewGuid().ToString(),
            actions = new object[] { new { id = Guid.NewGuid().ToString(), action.label, action.connection, action.sql } },
        });
        Assert.Empty(_app.Requests);
    }

    [Fact]
    public async Task UpdateActions_SendsTheNewList_AndSaysNothingRan()
    {
        var (tab, id, added) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _app.Reply = new ClaudeAppReply(true) { TabId = tab, ActionIds = [id, added] };

        var reply = await Call("update_action_tab", new
        {
            tab = tab.ToString(),
            actions = new object[]
            {
                new { id = id.ToString(), label = "keep", connection = "schema" },
                new { label = "new", connection = "data", sql = "delete from customer" },
            },
        });

        Assert.False(reply.IsError, reply.Text);
        Assert.Contains("Nothing was run", reply.Text);
        Assert.Contains(added.ToString(), reply.Text);
        var request = Assert.Single(_app.Requests);
        Assert.Equal((ClaudeAppRequest.UpdateActions, tab, (string?)null), (request.Op, request.TabId!.Value, request.Title));
        Assert.Equal(
        [
            new ClaudeAction(_schema.Id, "keep", null, null, id),
            new ClaudeAction(_data.Id, "new", null, "delete from customer"),
        ], request.Actions!);
    }

    [Fact]
    public async Task UpdateActions_TakesItsArgumentsAsHostile()
    {
        _app.Reply = new ClaudeAppReply(true);
        var tab = Guid.NewGuid().ToString();
        foreach (var arguments in new object[]
        {
            new { actions = new[] { Action() } },
            new { tab = "the seed tab", actions = new[] { Action() } },
            new { tab },
            new { tab, actions = Array.Empty<object>() },
            new { tab, actions = Enumerable.Repeat(Action(), 21).ToArray() },
            new { tab, actions = new object[] { new { label = "a", connection = "schema" } } },
            new { tab, actions = new object[] { new { label = "a", connection = "schema", id = "one" } } },
            new { tab, actions = new[] { Action("prod") } },
            new { tab, actions = new[] { Action("hidden") } },
            new { tab, actions = Enumerable.Repeat(Action(sql: new string('a', 100_000)), 11).ToArray() },
        })
            await Refused("update_action_tab", arguments);
        Assert.Empty(_app.Requests);
    }

    [Fact]
    public async Task Checks_AreSent_AndReadBack()
    {
        _app.Reply = new ClaudeAppReply(true);
        var checks = new object[] { new { column = "got", @operator = "equals", other_column = "want" } };
        var rows = new { @operator = "equals", value = 0 };

        var reply = await Call("open_action_tab", new
        {
            actions = new object[] { new { label = "a", connection = "schema", sql = "select 1", checks, expect_rows = rows } },
        });

        Assert.False(reply.IsError, reply.Text);
        var sent = Assert.Single(_app.Requests).Actions![0].Checks!;
        Assert.Equal(new ActionChecks([new ActionCheck("got", CheckOperator.Equals, "want")], new ExpectRows(CheckOperator.Equals, 0)), sent);

        var tab = ActionTab(_data.Id);
        _app.Reply = new ClaudeAppReply(true) { ActionTab = tab with { Actions = [tab.Actions[0] with { Checks = sent }] } };
        var action = (await Ok("get_active_tab")).GetProperty("actions")[0];
        Assert.Equal("want", action.GetProperty("checks")[0].GetProperty("other_column").GetString());
        Assert.Equal("equals", action.GetProperty("expect_rows").GetProperty("operator").GetString());

        _app.Reply = new ClaudeAppReply(true);
        Assert.Contains("operator", await Refused("open_action_tab", new
        {
            actions = new object[]
            {
                new { label = "a", connection = "schema", sql = "select 1", checks = new[] { new { column = "a", @operator = "like", value = 1 } } },
            },
        }));
    }

    [Fact]
    public async Task OpenActions_GivesTheTabAndActionIds()
    {
        var (tab, id) = (Guid.NewGuid(), Guid.NewGuid());
        _app.Reply = new ClaudeAppReply(true) { TabId = tab, ActionIds = [id] };

        var reply = await Call("open_action_tab", new { actions = new[] { Action() } });

        Assert.Contains(tab.ToString(), reply.Text);
        Assert.Contains(id.ToString(), reply.Text);
    }
}
