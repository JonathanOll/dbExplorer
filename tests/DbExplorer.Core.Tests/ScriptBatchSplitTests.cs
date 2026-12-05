using DbExplorer.Core.Export;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>T-SQL variables live in their batch: a run must not send a DECLARE apart from the statements that use it.</summary>
public class ScriptBatchSplitTests
{
    [Fact]
    public void SqlServer_BatchWithVariable_StaysWhole()
    {
        var statements = ScriptSplitter.SplitForRun("DECLARE @x int = 1;\nSELECT @x;\nGO\nSELECT 2; SELECT 3", DbKind.SqlServer);

        Assert.Equal(["DECLARE @x int = 1;\nSELECT @x;", "SELECT 2", "SELECT 3"], statements.Select(s => s.Text).ToArray());
        Assert.Equal([true, false, false], statements.Select(s => s.IsBatch).ToArray());
        Assert.Equal(0, statements[0].Start);
        Assert.Equal(statements[0].Text.Length, statements[0].End);
    }

    [Fact]
    public void SqlServer_BeginEndBlock_StaysWhole_AndGoStillSeparates()
    {
        const string first = "IF NOT EXISTS (SELECT 1 FROM t WHERE a = '20270101')\nBEGIN\n    UPDATE t SET b = 1 WHERE b < '20270101';\nEND";
        const string second = "IF NOT EXISTS (SELECT 1 FROM t WHERE a = 2)\nBEGIN\n    INSERT INTO t (a) VALUES (2);\nEND";

        var statements = ScriptSplitter.SplitForRun($"{first}\nGO\n\n{second}\nGO\n", DbKind.SqlServer);

        Assert.Equal([first, second], statements.Select(s => s.Text).ToArray());
        Assert.All(statements, s => Assert.True(s.IsBatch));
    }

    [Theory]
    [InlineData("BEGIN TRY SELECT 1; END TRY BEGIN CATCH SELECT 2; END CATCH", 1)]
    [InlineData("WHILE 1 = 0 BEGIN SELECT 1; SELECT 2; END", 1)]
    [InlineData("BEGIN TRAN; SELECT 1; COMMIT", 3)]
    [InlineData("BEGIN TRANSACTION; SELECT 1; COMMIT", 3)]
    [InlineData("SELECT 'BEGIN'; SELECT 2", 2)]
    [InlineData("-- BEGIN\nSELECT 1; SELECT 2", 2)]
    public void SqlServer_OnlyARealBlockKeepsTheBatch(string script, int count) =>
        Assert.Equal(count, ScriptSplitter.SplitForRun(script, DbKind.SqlServer).Count);

    [Theory]
    [InlineData("DECLARE @t TABLE (a int); INSERT INTO @t VALUES (1)", 1)]
    [InlineData("SELECT 'DECLARE @x'; SELECT 2", 2)]
    [InlineData("-- DECLARE @x int\nSELECT 1; SELECT 2", 2)]
    [InlineData("DECLARE c CURSOR FOR SELECT 1; OPEN c", 2)]
    public void SqlServer_OnlyARealVariableKeepsTheBatch(string script, int count) =>
        Assert.Equal(count, ScriptSplitter.SplitForRun(script, DbKind.SqlServer).Count);

    [Theory]
    [InlineData("DECLARE @x int = 1;\nDELETE FROM t")]
    [InlineData("SELECT 1;\nDECLARE @x int = 1\nDELETE FROM t")]
    [InlineData("DECLARE @x int = 1\nUPDATE t SET a = @x")]
    public async Task WholeBatch_CannotSlipPastTheGuards(string script)
    {
        var batch = Assert.Single(ScriptSplitter.SplitForRun(script, DbKind.SqlServer));
        Assert.True(batch.IsBatch || !script.Contains(';'));

        Assert.NotEmpty(ProductionWrites.In([batch.Text], DbKind.SqlServer));
        Assert.False(QueryRows.CanRunAgain(batch.Text, DbKind.SqlServer));   // an export never sends it a second time
        var connection = new MessagingConnection();
        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(connection, [batch], new ScriptOptions(ReadOnly: true, Kind: DbKind.SqlServer), CancellationToken.None))
            results.Add(r);

        Assert.StartsWith("Refused", Assert.Single(results).Error);
        Assert.Empty(connection.Log);
    }

    [Theory]
    [InlineData(DbKind.Postgres)]
    [InlineData(DbKind.Sqlite)]
    public void OtherEngines_SplitAsUsual(DbKind kind) =>
        Assert.Equal(2, ScriptSplitter.SplitForRun("DECLARE @x CURSOR FOR SELECT 1; SELECT 2", kind).Count);

    [Fact]
    public async Task CapturedMessages_WithoutStatistics_LandOnTheirStatement()
    {
        var connection = new MessagingConnection { Says = sql => sql == "PRINT 'hi'" ? ["hi"] : [] };
        var statements = ScriptSplitter.Split("PRINT 'hi'; SELECT 2", DbKind.SqlServer);

        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(connection, statements, new ScriptOptions(CaptureMessages: true), CancellationToken.None))
            results.Add(r);

        Assert.Equal("hi", Assert.Single(results[0].Messages!).Text);
        Assert.Empty(results[1].Messages!);
        Assert.DoesNotContain(connection.Log, l => l.StartsWith("SET STATISTICS", StringComparison.Ordinal));
    }
}
