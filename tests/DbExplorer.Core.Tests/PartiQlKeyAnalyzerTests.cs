using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlKeyAnalyzerTests
{
    private static readonly TableDescription Table = new(
        "t",
        [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)],
        [new IndexDescription("I", IndexKind.Global, [new KeyAttribute("gpk", "S", KeyRole.Partition)], "ALL", null, null)],
        "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static KeyVerdict Verdict(string sql, string? index = null) => PartiQlKeyAnalyzer.IsFullKey(sql, Table, index).Verdict;

    [Theory]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE sk = 1 AND pk = 'a'")]
    [InlineData("DELETE FROM t WHERE 'a' = pk AND 1 = sk")]
    [InlineData("DELETE FROM t x WHERE x.pk = 'a' AND x.sk = 1")]
    [InlineData("DELETE FROM t AS x WHERE x.pk = 'a' AND x.sk = 1")]
    [InlineData("DELETE FROM t WHERE t.pk = 'a' AND t.sk = 1")]
    [InlineData("DELETE FROM t WHERE \"pk\" = 'a' AND \"sk\" = 1E+10")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1 AND status = 'x'")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND status = 'x' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 'WHERE x' WHERE pk = 'a' AND sk = 1;")]
    [InlineData("SELECT * FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("EXISTS(SELECT * FROM t WHERE pk = 'a' AND sk = 1)")]
    [InlineData("SELECT * FROM t WHERE pk = 'a' AND sk = 1 ORDER BY sk")]
    public void FullKey(string sql) => Assert.Equal(KeyVerdict.FullKey, Verdict(sql));

    [Theory]
    [InlineData("DELETE FROM t WHERE pk = 'a'")]
    [InlineData("DELETE FROM t WHERE sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk > 3")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk IN [1, 2]")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk <> 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk BETWEEN 1 AND 3")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = pk")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = other")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk IS NULL")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND NOT sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND begins_with(sk, 'x')")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk.x = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND y.sk = 1")]
    public void Partial(string sql) => Assert.Equal(KeyVerdict.Partial, Verdict(sql));

    [Theory]
    [InlineData("DELETE FROM t")]
    [InlineData("DELETE FROM t WHERE")]
    [InlineData("DELETE FROM t WHERE a = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' OR sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1 OR pk = 'b'")]
    [InlineData("DELETE FROM t WHERE pk IN ['a'] AND sk > 1")]
    [InlineData("DELETE FROM t WHERE PK = 'a' AND SK = 1")]
    [InlineData("DELETE FROM t WHERE a = 'pk = 1 AND sk = 2'")]
    [InlineData("DELETE FROM t WHERE a = 1 /* pk = 'a' AND sk = 1 */")]
    [InlineData("DELETE FROM t WHERE a = 1 -- pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE pk != 'a'")]
    [InlineData("DELETE FROM t WHERE pk <= 'a'")]
    [InlineData("DELETE FROM t WHERE 'a' <= pk")]
    [InlineData("DELETE FROM t WHERE 'a' > pk")]
    [InlineData("UPDATE t SET a = 1")]
    [InlineData("SELECT * FROM t")]
    public void NotKeyed(string sql) => Assert.Equal(KeyVerdict.NotKeyed, Verdict(sql));

    [Theory]
    [InlineData("")]
    [InlineData("DELETE")]
    [InlineData("INSERT INTO t VALUE {'pk': 'a'}")]
    [InlineData("DROP TABLE t")]
    [InlineData("DELETE FROM t WHERE pk = 'a")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1; DELETE FROM t WHERE pk = 'b' AND sk = 2")]
    [InlineData("DELETE FROM WHERE pk = 'a'")]
    public void Unknown(string sql) => Assert.Equal(KeyVerdict.Unknown, Verdict(sql));

    [Fact]
    public void NoDescription_IsUnknown() =>
        Assert.Equal(KeyVerdict.Unknown, PartiQlKeyAnalyzer.IsFullKey("DELETE FROM t WHERE pk = 'a' AND sk = 1", null).Verdict);

    [Fact]
    public void Null_IsUnknown() => Assert.Equal(KeyVerdict.Unknown, PartiQlKeyAnalyzer.IsFullKey(null!, Table).Verdict);

    [Fact]
    public void ReportsFoundAndMissingNames()
    {
        var a = PartiQlKeyAnalyzer.IsFullKey("DELETE FROM t WHERE sk = 1 AND x = 2", Table);
        Assert.Equal(KeyVerdict.Partial, a.Verdict);
        Assert.Equal(["sk"], a.Found);
        Assert.Equal(["pk"], a.Missing);
    }

    [Fact]
    public void IndexKeys_AreUsedWhenAsked()
    {
        Assert.Equal(KeyVerdict.FullKey, Verdict("SELECT * FROM t.I WHERE gpk = 'a'", "I"));
        Assert.Equal(KeyVerdict.NotKeyed, Verdict("SELECT * FROM t.I WHERE pk = 'a'", "I"));
        Assert.Equal(KeyVerdict.Unknown, Verdict("SELECT * FROM t WHERE pk = 'a'", "Nope"));
    }

    [Fact]
    public void KeyNameWithDot_IsMatchedOnlyWhenQuoted()
    {
        var dotted = Table with { Keys = [new KeyAttribute("my.pk", "S", KeyRole.Partition)] };
        Assert.Equal(KeyVerdict.FullKey, PartiQlKeyAnalyzer.IsFullKey("DELETE FROM t WHERE \"my.pk\" = 'a'", dotted).Verdict);
        Assert.Equal(KeyVerdict.NotKeyed, PartiQlKeyAnalyzer.IsFullKey("DELETE FROM t WHERE my.pk = 'a'", dotted).Verdict);
    }

    [Fact]
    public void NeverThrows_OnHostileText()
    {
        foreach (var sql in new[] { "(((", ")))", "DELETE FROM t WHERE ((((", "UPDATE t SET a = ] WHERE", "UPDATE", "DELETE FROM", "\0", "'", "\"" })
            PartiQlKeyAnalyzer.IsFullKey(sql, Table);
    }
}
