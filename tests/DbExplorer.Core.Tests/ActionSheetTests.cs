using System.Text.Json;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public sealed class ActionSheetTests
{
    private static ActionCard Card(string label = "Insert", string sql = "INSERT INTO t VALUES (1);\nSELECT 'é';") =>
        new(label, "adds a row", Guid.NewGuid(), "shop", sql);

    private static string Json(object? actions, object? version = null, object? title = null) =>
        JsonSerializer.Serialize(new { version = version ?? 1, title = title ?? "t", actions });

    private static object RawCard(object? label = null, object? sql = null, object? description = null, object? id = null, object? name = null) =>
        new { label = label ?? "a", description, connectionId = id ?? Guid.NewGuid().ToString(), connectionName = name ?? "shop", sql = sql ?? "select 1" };

    [Fact]
    public void RoundTrip_KeepsEverything()
    {
        var sheet = new ActionSheet("Test data", [Card(), Card("Check", "select 1") with { Description = null }]);
        var json = ActionSheetFile.Serialize(sheet);
        var back = ActionSheetFile.Parse(json);

        Assert.Equal(sheet.Title, back.Title);
        Assert.Equal(sheet.Actions, back.Actions);
        Assert.DoesNotContain("\r", json);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("shop", document.RootElement.GetProperty("actions")[0].GetProperty("connectionName").GetString());
    }

    [Fact]
    public void Parse_AcceptsACardWithoutId_AndAsManyAsTheLimit()
    {
        var sheet = ActionSheetFile.Parse(Json(Enumerable.Range(0, ActionSheetFile.MaxActions)
            .Select(_ => (object)new { label = "a", connectionName = "shop", sql = "select 1" }).ToArray()));
        Assert.Equal(ActionSheetFile.MaxActions, sheet.Actions.Count);
        Assert.Equal(Guid.Empty, sheet.Actions[0].ConnectionId);
    }

    [Fact]
    public void Parse_RemovesHiddenAndControlCharacters()
    {
        var card = ActionSheetFile.Parse(Json(new[] { RawCard("a\nb\u202E", "select\r\n\u200B1\u0001", "x\u2028y") })).Actions[0];
        Assert.Equal("a b", card.Label);
        Assert.Equal("select\n1 ", card.Sql);
        Assert.Equal("x\ny", card.Description);
    }

    [Fact]
    public void Minimised_IsOptional_AndKeptWhenWritten()
    {
        Assert.False(ActionSheetFile.Parse(Json(new[] { RawCard() })).Actions[0].Minimised);
        Assert.DoesNotContain("minimised", ActionSheetFile.Serialize(new ActionSheet("t", [Card()])));
        var json = ActionSheetFile.Serialize(new ActionSheet("t", [Card() with { Minimised = true }]));
        Assert.True(ActionSheetFile.Parse(json).Actions[0].Minimised);
    }

    [Fact]
    public void Layout_IsOptional_AndKeptWhenWritten()
    {
        var old = ActionSheetFile.Parse(Json(new[] { RawCard() })).Actions[0];
        Assert.Null(old.Height);
        Assert.False(old.ShowSql);
        var plain = ActionSheetFile.Serialize(new ActionSheet("t", [Card()]));
        foreach (var name in new[] { "width", "columns", "showSql", "section", "icon", "note" }) Assert.DoesNotContain(name, plain);

        var sheet = new ActionSheet("t", [Card() with { ShowSql = true }]);
        var json = ActionSheetFile.Serialize(sheet);
        Assert.Contains("\"showSql\": true", json);
        Assert.Equal(sheet.Actions, ActionSheetFile.Parse(json).Actions);
    }

    [Fact]
    public void Presentation_RoundTrips_OnTheSheetAndItsActions()
    {
        var sheet = new ActionSheet("t", [Card() with { Section = "Prepare", Icon = "user", Note = "Log in first.\nThen wait." }])
        {
            Description = "What this is for.",
            Icon = "money",
        };

        var back = ActionSheetFile.Parse(ActionSheetFile.Serialize(sheet));

        Assert.Equal(("What this is for.", "money"), (back.Description, back.Icon));
        Assert.Equal(sheet.Actions, back.Actions);
    }

    [Fact]
    public void Presentation_IsCleaned_AnEmptyOneIsNone_AndAnUnknownIconIsIgnored()
    {
        var json = JsonSerializer.Serialize(new
        {
            version = 1,
            title = "t",
            description = "  ",
            icon = "unicorn",
            actions = new[]
            {
                new { label = "a", connectionName = "shop", sql = "select 1", section = "a\nb\u202E", icon = "IconUser", note = "x\u200By" },
            },
        });

        var sheet = ActionSheetFile.Parse(json);

        Assert.Null(sheet.Description);
        Assert.Null(sheet.Icon);
        Assert.Equal("a b", sheet.Actions[0].Section);
        Assert.Null(sheet.Actions[0].Icon);
        Assert.Equal("xy", sheet.Actions[0].Note);
    }

    [Theory]
    [InlineData("\"width\":\"two_thirds\"")]
    [InlineData("\"width\":\"huge\"")]
    [InlineData("\"columns\":5")]
    public void Parse_IgnoresTheTileWidthOfOlderFiles(string width)
    {
        var sheet = ActionSheetFile.Parse(
            "{\"version\":1,\"actions\":[{\"label\":\"a\",\"connectionName\":\"shop\",\"sql\":\"select 1\"," + width + "}]}");

        var written = ActionSheetFile.Serialize(sheet);
        Assert.DoesNotContain("width", written);
        Assert.DoesNotContain("columns", written);
    }

    public static TheoryData<string> Broken() => new()
    {
        Json(new object[] { new { label = "a", connectionName = "shop", sql = "select 1", showSql = "yes" } }),
        "",
        "not json",
        "[]",
        "null",
        "{}",
        Json(new[] { RawCard() }, version: 2),
        Json(new[] { RawCard() }, version: "1"),
        Json(new[] { RawCard() }, title: 3),
        Json(null),
        Json("x"),
        Json(Array.Empty<object>()),
        Json(Enumerable.Range(0, ActionSheetFile.MaxActions + 1).Select(_ => RawCard()).ToArray()),
        Json(new object?[] { null }),
        Json(new[] { "card" }),
        Json(new object[] { new { label = "a", connectionName = "shop" } }),
        Json(new object[] { new { connectionName = "shop", sql = "select 1" } }),
        Json(new object[] { new { label = "a", sql = "select 1" } }),
        Json(new[] { RawCard(sql: "  ") }),
        Json(new[] { RawCard(sql: 1) }),
        Json(new[] { RawCard(id: "nope") }),
        Json(new[] { RawCard(label: new string('a', 81)) }),
        Json(new[] { RawCard(description: new string('a', 501)) }),
        Json(new[] { RawCard(sql: new string('a', 100_001)) }),
        Json(new object[] { new { label = "a", connectionName = "shop", sql = "select 1", section = new string('a', 81) } }),
        Json(new object[] { new { label = "a", connectionName = "shop", sql = "select 1", note = new string('a', 501) } }),
        Json(new object[] { new { label = "a", connectionName = "shop", sql = "select 1", icon = 3 } }),
        "{\"version\":1,\"description\":\"" + new string('a', 1001) + "\",\"actions\":[{\"label\":\"a\",\"connectionName\":\"shop\",\"sql\":\"s\"}]}",
        """{"version":1,"title":"t","actions":[{"label":"\ud800","connectionName":"shop","sql":"select 1"}]}""",
        "{\"version\":1,\"actions\":" + new string('[', 200) + new string(']', 200) + "}",
        new string(' ', ActionSheetFile.MaxFileBytes + 1),
    };

    [Fact]
    public void AHeight_IsKept()
    {
        var sheet = new ActionSheet("t", [Card() with { Height = 320 }]);
        var json = ActionSheetFile.Serialize(sheet);
        Assert.Contains("\"height\": 320", json);
        Assert.Equal(sheet.Actions, ActionSheetFile.Parse(json).Actions);
    }

    [Theory]
    [InlineData("\"height\":10")]
    [InlineData("\"height\":100000")]
    [InlineData("\"height\":200.5")]
    public void Parse_RefusesASizeOutOfRange(string size) => Assert.Throws<FormatException>(() => ActionSheetFile.Parse(
        "{\"version\":1,\"actions\":[{\"label\":\"a\",\"connectionName\":\"shop\",\"sql\":\"select 1\"," + size + "}]}"));

    [Theory]
    [MemberData(nameof(Broken), DisableDiscoveryEnumeration = true)]
    public void Parse_RefusesWhatIsNotASheet_WithAReason(string json) =>
        Assert.NotEmpty(Assert.Throws<FormatException>(() => ActionSheetFile.Parse(json)).Message);

    [Theory]
    [InlineData("a.dbxactions", true)]
    [InlineData(@"C:\x\A.DBXACTIONS", true)]
    [InlineData("a.sql", false)]
    [InlineData("a.dbxactions.sql", false)]
    public void IsActionFile_LooksAtTheExtension(string path, bool expected) => Assert.Equal(expected, ActionSheetFile.IsActionFile(path));
}
