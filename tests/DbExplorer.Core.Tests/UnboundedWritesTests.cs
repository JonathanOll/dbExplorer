using DbExplorer.Core.Model;
using DbExplorer.Core.Upgrade;

namespace DbExplorer.Core.Tests;

/// <summary>The no-WHERE rule shared by the upgrade warnings and the pre-run check of the script tab.</summary>
public class UnboundedWritesTests
{
    [Theory]
    [InlineData("DELETE FROM t", "DELETE")]
    [InlineData("delete t", "DELETE")]
    [InlineData("UPDATE t SET a = 1", "UPDATE")]
    [InlineData("update t set a = 1 -- where id = 1", "UPDATE")]
    public void FindsTheStatementsWithoutWhere(string sql, string verb)
    {
        Assert.Equal(verb, Assert.Single(ScriptAnalyzer.FindUnboundedWrites(sql, DbKind.Postgres)).Verb);
    }

    [Theory]
    [InlineData("DELETE FROM t WHERE id = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE b = 2")]
    [InlineData("SELECT 'DELETE FROM t'")]
    [InlineData("/* UPDATE t SET a = 1 */ SELECT 1")]
    [InlineData("INSERT INTO t (a) VALUES (1) ON CONFLICT (a) DO UPDATE SET a = 2")]
    [InlineData("SELECT * FROM t FOR UPDATE")]
    [InlineData("CREATE TABLE c (p int REFERENCES p ON DELETE CASCADE)")]
    public void LeavesTheOthersAlone(string sql)
    {
        Assert.Empty(ScriptAnalyzer.FindUnboundedWrites(sql, DbKind.Postgres));
    }

    [Fact]
    public void GivesTheLineAndOffset()
    {
        const string sql = "SELECT 1;\n  DELETE FROM t;";
        var found = Assert.Single(ScriptAnalyzer.FindUnboundedWrites(sql, DbKind.Sqlite));
        Assert.Equal((2, 12), (found.Line, found.Offset));
    }

    [Fact]
    public void TheUpgradeWarningIsUnchanged()
    {
        Assert.Contains(ScriptAnalyzer.Analyze("DELETE FROM t"), w => w.Reason == "DELETE without WHERE: touches every row");
        Assert.DoesNotContain(ScriptAnalyzer.Analyze("DELETE FROM t WHERE x = 1"), w => w.Reason.Contains("WHERE: touches"));
    }
}
