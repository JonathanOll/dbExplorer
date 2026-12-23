using System.Text.Json;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public sealed class CheckEvaluatorTests
{
    private static CheckValue Text(string s) => new(s, CheckValueKind.Text);
    private static CheckValue Num(string s) => new(s, CheckValueKind.Number);

    private static bool Passes(object? left, CheckOperator op, object? right) => CheckEvaluator.Evaluate(
        new ActionChecks([new ActionCheck("a", op, "b")]), new ResultSet(["a", "b"], [[left, right]], false)).Kind == VerdictKind.Passed;

    [Fact]
    public void NumbersCompareByValue_AcrossTypes()
    {
        Assert.True(Passes(1, CheckOperator.Equals, 1L));
        Assert.True(Passes(1.50m, CheckOperator.Equals, 1.5d));
        Assert.True(Passes(0.1m, CheckOperator.Equals, 0.1d));
        Assert.True(Passes((short)3, CheckOperator.Greater, 2.5f));
        Assert.True(Passes(long.MaxValue, CheckOperator.Less, ulong.MaxValue));
        Assert.False(Passes(2, CheckOperator.Less, 2));
        Assert.True(Passes(2, CheckOperator.LessOrEqual, 2));
        Assert.False(Passes(double.NaN, CheckOperator.Equals, double.NaN));
    }

    [Fact]
    public void Texts_AreExact_AndOrderedAsNumbersWhenBothAre()
    {
        Assert.False(Passes("Ada", CheckOperator.Equals, "ada"));
        Assert.False(Passes("1.0", CheckOperator.Equals, "1"));
        Assert.True(Passes("10", CheckOperator.Greater, "9"));
        Assert.True(Passes("2026-02-01", CheckOperator.Greater, "2026-01-31"));
        Assert.True(Passes("5.0", CheckOperator.Equals, 5));
        Assert.False(Passes("five", CheckOperator.Equals, 5));
        Assert.False(Passes("five", CheckOperator.NotEquals, 5));   // cannot be compared: never a pass
    }

    [Fact]
    public void Dates_Booleans_AndNulls()
    {
        var day = new DateTime(2026, 3, 1);
        Assert.True(Passes(day, CheckOperator.Equals, "2026-03-01"));
        Assert.True(Passes(new DateOnly(2026, 3, 2), CheckOperator.Greater, day));
        Assert.True(Passes(new DateTimeOffset(2026, 3, 1, 1, 0, 0, TimeSpan.FromHours(1)), CheckOperator.Equals, day));
        Assert.False(Passes(day, CheckOperator.Equals, 1));
        Assert.True(Passes(true, CheckOperator.Equals, 1L));
        Assert.True(Passes(false, CheckOperator.Equals, "false"));
        Assert.False(Passes(true, CheckOperator.Greater, false));
        Assert.True(Passes(null, CheckOperator.Equals, null));
        Assert.True(Passes(DBNull.Value, CheckOperator.Equals, null));
        Assert.False(Passes(null, CheckOperator.Equals, 0));
        Assert.True(Passes(null, CheckOperator.NotEquals, 0));
        Assert.False(Passes(null, CheckOperator.GreaterOrEqual, null));
        var bytes = new byte[] { 1, 2 };
        Assert.True(Passes(bytes, CheckOperator.Equals, new byte[] { 1, 2 }));
    }

    [Theory]
    [InlineData(CheckOperator.LessOrEqual, 10, VerdictKind.Nothing)]
    [InlineData(CheckOperator.Less, 2, VerdictKind.Nothing)]
    [InlineData(CheckOperator.NotEquals, 3, VerdictKind.Nothing)]
    [InlineData(CheckOperator.GreaterOrEqual, 0, VerdictKind.Nothing)]
    [InlineData(CheckOperator.Equals, 0, VerdictKind.Passed)]
    [InlineData(CheckOperator.Less, 1, VerdictKind.Passed)]
    [InlineData(CheckOperator.LessOrEqual, 0, VerdictKind.Passed)]
    public void NoRows_WithColumnRules_IsGreenOnlyWhenNoneIsExpected(CheckOperator op, long expected, VerdictKind kind)
    {
        var checks = new ActionChecks([new ActionCheck("got", CheckOperator.NotNull)], new ExpectRows(op, expected));
        Assert.Equal(kind, CheckEvaluator.Evaluate(checks, Set(false)).Kind);
    }

    [Fact]
    public void NotEquals_WithOneNull_PassesOnBothSides()
    {
        Assert.True(Passes(0, CheckOperator.NotEquals, null));
        Assert.True(Passes(null, CheckOperator.NotEquals, 0));
        Assert.False(Passes(null, CheckOperator.NotEquals, null));
        Assert.False(Passes(0, CheckOperator.Equals, null));
    }

    [Fact]
    public void TheConstant_IsKeptAsWritten_AndCleanedOnlyToBeShown()
    {
        const string written = "a\nb\u200Dc";
        var checks = ActionChecks.Parse(Json(JsonSerializer.Serialize(new[] { new { column = "got", @operator = "equals", value = written } })), null)!;

        Assert.Equal(written, checks.Rules[0].Value!.Text);
        Assert.Equal("got = 'a bc'", checks.Rules[0].Describe());
        Assert.Equal(checks, checks.Validated());
        var sheet = new ActionSheet("t", [new ActionCard("a", null, Guid.NewGuid(), "c", "select 1") { Checks = checks }]);
        Assert.Equal(checks, ActionSheetFile.Parse(ActionSheetFile.Serialize(sheet)).Actions[0].Checks);
        Assert.Equal(VerdictKind.Passed, CheckEvaluator.Evaluate(checks, new ResultSet(["got"], [[written]], false)).Kind);
    }

    private static ResultSet Set(bool truncated, params object?[][] rows) => new(["got", "want"], rows, truncated);

    [Fact]
    public void Verdict_CountsFailedRows_AndSaysWhy()
    {
        var report = CheckEvaluator.Evaluate(new ActionChecks([new ActionCheck("GOT", CheckOperator.Equals, "want")]),
            Set(false, [1, 1], [2, 3]));

        Assert.Equal((VerdictKind.Failed, "1 of 2 rows failed", 1), (report.Kind, report.Summary, report.FailedCount));
        Assert.True(report.Rows[0].Passed);
        Assert.False(report.Rows[1].Cells[0].Passed);
        Assert.False(report.Rows[1].Cells[1].Passed);
        Assert.Contains("got: 2", report.Rows[1].Cells[0].Why);
        Assert.Contains("want: 3", report.Rows[1].Cells[0].Why);
    }

    [Fact]
    public void AMissingColumn_IsAnError_NeverAPass()
    {
        foreach (var set in new[] { Set(false, [1, 1]), Set(false) })
        {
            var report = CheckEvaluator.Evaluate(new ActionChecks([new ActionCheck("nope", CheckOperator.NotNull)]), set);
            Assert.Equal(VerdictKind.Failed, report.Kind);
            Assert.Contains("nope", report.Errors.Single());
        }
        var twice = CheckEvaluator.Evaluate(new ActionChecks([new ActionCheck("a", CheckOperator.NotNull)]),
            new ResultSet(["a", "a"], [[1, 2]], false));
        Assert.Equal(VerdictKind.Failed, twice.Kind);
    }

    [Fact]
    public void Truncated_Empty_AndMissingResults_AreNeverAllOk()
    {
        var rules = new ActionChecks([new ActionCheck("got", CheckOperator.Equals, Value: Num("1"))]);

        var cut = CheckEvaluator.Evaluate(rules, Set(true, [1, 1]));
        Assert.Equal(VerdictKind.Partial, cut.Kind);
        Assert.Contains("partial", cut.Summary);
        Assert.Equal(VerdictKind.Nothing, CheckEvaluator.Evaluate(rules, Set(false)).Kind);
        Assert.Equal(VerdictKind.Failed, CheckEvaluator.Evaluate(rules, null).Kind);
    }

    [Theory]
    [InlineData(CheckOperator.Equals, 0, 0, false, VerdictKind.Passed)]
    [InlineData(CheckOperator.Equals, 0, 1, false, VerdictKind.Failed)]
    [InlineData(CheckOperator.Equals, 1, 1, true, VerdictKind.Failed)]
    [InlineData(CheckOperator.Greater, 0, 1, true, VerdictKind.Partial)]
    [InlineData(CheckOperator.Less, 5, 1, true, VerdictKind.Failed)]
    public void ExpectRows(CheckOperator op, int expected, int got, bool truncated, VerdictKind kind)
    {
        var rows = Enumerable.Range(0, got).Select(_ => new object?[] { 1, 1 }).ToArray();
        Assert.Equal(kind, CheckEvaluator.Evaluate(new ActionChecks([], new ExpectRows(op, expected)), Set(truncated, rows)).Kind);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Theory]
    [InlineData("""[{"column":"a","operator":"equals"}]""")]
    [InlineData("""[{"column":"a","operator":"equals","value":1,"otherColumn":"b"}]""")]
    [InlineData("""[{"column":"a","operator":"is_null","value":1}]""")]
    [InlineData("""[{"column":"a","operator":"like","value":1}]""")]
    [InlineData("""[{"column":"a","operator":"equals","value":{"x":1}}]""")]
    [InlineData("""[{"column":"a","operator":"equals","value":1,"code":"x"}]""")]
    [InlineData("""[{"operator":"not_null"}]""")]
    [InlineData("""{"column":"a"}""")]
    public void Parse_RefusesAnIncompleteOrUnknownRule(string checks) =>
        Assert.Throws<FormatException>(() => ActionChecks.Parse(Json(checks), null));

    [Fact]
    public void Checks_AreKeptInTheFile()
    {
        var checks = new ActionChecks(
        [
            new ActionCheck("got", CheckOperator.Equals, "want", Label: "same"),
            new ActionCheck("got", CheckOperator.GreaterOrEqual, Value: Num("1.5")),
            new ActionCheck("name", CheckOperator.NotEquals, Value: Text("x")),
            new ActionCheck("ok", CheckOperator.Equals, Value: new CheckValue("true", CheckValueKind.Bool)),
        ], new ExpectRows(CheckOperator.Equals, 0));
        var sheet = new ActionSheet("t", [new ActionCard("a", null, Guid.NewGuid(), "c", "select 1") { Checks = checks }]);

        var json = ActionSheetFile.Serialize(sheet);

        Assert.Contains("greater_or_equal", json);
        Assert.Equal(sheet.Actions, ActionSheetFile.Parse(json).Actions);
        Assert.DoesNotContain("checks", ActionSheetFile.Serialize(new ActionSheet("t", [sheet.Actions[0] with { Checks = null }])));
    }
}
