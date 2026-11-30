using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class RowLimitRewriteTests
{
    [Theory]
    [InlineData(DbKind.Sqlite, "SELECT * FROM t", "SELECT * FROM t LIMIT 11")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t ORDER BY a DESC", "SELECT a FROM t ORDER BY a DESC LIMIT 11")]
    [InlineData(DbKind.MySql, "SELECT a, COUNT(*) FROM t GROUP BY a", "SELECT a, COUNT(*) FROM t GROUP BY a LIMIT 11")]
    [InlineData(DbKind.Sqlite, "SELECT a FROM t;", "SELECT a FROM t LIMIT 11;")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t -- all of them", "SELECT a FROM t LIMIT 11 -- all of them")]
    [InlineData(DbKind.Sqlite, "SELECT a\nFROM t -- note\n/* end */\n", "SELECT a\nFROM t LIMIT 11 -- note\n/* end */\n")]
    [InlineData(DbKind.MySql, "SELECT a FROM t ORDER BY a # mine", "SELECT a FROM t ORDER BY a LIMIT 11 # mine")]
    [InlineData(DbKind.Postgres, "SELECT DISTINCT a FROM t", "SELECT DISTINCT a FROM t LIMIT 11")]
    [InlineData(DbKind.Postgres, "WITH c AS (SELECT a FROM t LIMIT 5) SELECT a FROM c ORDER BY a",
        "WITH c AS (SELECT a FROM t LIMIT 5) SELECT a FROM c ORDER BY a LIMIT 11")]
    [InlineData(DbKind.Sqlite, "WITH RECURSIVE c(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM c WHERE n < 50) SELECT n FROM c",
        "WITH RECURSIVE c(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM c WHERE n < 50) SELECT n FROM c LIMIT 11")]
    [InlineData(DbKind.Sqlite, "SELECT * FROM (SELECT a FROM t LIMIT 5) s", "SELECT * FROM (SELECT a FROM t LIMIT 5) s LIMIT 11")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t WHERE a IN (SELECT b FROM u UNION SELECT c FROM v)",
        "SELECT a FROM t WHERE a IN (SELECT b FROM u UNION SELECT c FROM v) LIMIT 11")]
    [InlineData(DbKind.Sqlite, "select a from t", "select a from t LIMIT 11")]
    [InlineData(DbKind.SqlServer, "SELECT * FROM t", "SELECT TOP (11) * FROM t")]
    [InlineData(DbKind.SqlServer, "SELECT DISTINCT a FROM t ORDER BY a", "SELECT DISTINCT TOP (11) a FROM t ORDER BY a")]
    [InlineData(DbKind.SqlServer, "select all a from t", "select all TOP (11) a from t")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t;", "SELECT TOP (11) a FROM t;")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t -- note", "SELECT TOP (11) a FROM t -- note")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t OPTION (RECOMPILE)", "SELECT TOP (11) a FROM t OPTION (RECOMPILE)")]
    [InlineData(DbKind.SqlServer, "WITH c AS (SELECT TOP 5 a FROM t) SELECT a FROM c",
        "WITH c AS (SELECT TOP 5 a FROM t) SELECT TOP (11) a FROM c")]
    [InlineData(DbKind.SqlServer, ";WITH c AS (SELECT 1 AS a) SELECT a FROM c", ";WITH c AS (SELECT 1 AS a) SELECT TOP (11) a FROM c")]
    [InlineData(DbKind.SqlServer, "SELECT * FROM (SELECT TOP 5 a FROM t) s", "SELECT TOP (11) * FROM (SELECT TOP 5 a FROM t) s")]
    [InlineData(DbKind.SqlServer, "SELECT [top], [limit] FROM t WHERE x = 'UNION'", "SELECT TOP (11) [top], [limit] FROM t WHERE x = 'UNION'")]
    public void Apply_EligibleSelect_GetsTheLimit(DbKind kind, string sql, string expected)
    {
        var r = RowLimitRewrite.Apply(sql, kind, 11);

        Assert.NotNull(r);
        Assert.Equal(expected, r.Text);
        Assert.Equal(expected.Length - sql.Length, r.Inserted);
        Assert.Equal(sql, r.Text.Remove(r.At, r.Inserted));
    }

    [Theory]
    // Set operators, at the top level.
    [InlineData(DbKind.Sqlite, "SELECT a FROM t UNION SELECT a FROM u")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t UNION ALL SELECT a FROM u")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t INTERSECT SELECT a FROM u")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t EXCEPT SELECT a FROM u")]
    [InlineData(DbKind.MySql, "SELECT a FROM t MINUS SELECT a FROM u")]
    // The user already limits.
    [InlineData(DbKind.SqlServer, "SELECT TOP 5 a FROM t")]
    [InlineData(DbKind.SqlServer, "SELECT DISTINCT TOP (5) a FROM t")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t ORDER BY a OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t LIMIT 5")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t OFFSET 5")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t FETCH FIRST 5 ROWS ONLY")]
    [InlineData(DbKind.Sqlite, "SELECT a FROM t LIMIT 5 OFFSET 2")]
    [InlineData(DbKind.MySql, "SELECT a FROM t LIMIT 2, 5")]
    // Not a plain read.
    [InlineData(DbKind.SqlServer, "SELECT a INTO u FROM t")]
    [InlineData(DbKind.Postgres, "SELECT a INTO u FROM t")]
    [InlineData(DbKind.MySql, "SELECT a FROM t INTO OUTFILE '/tmp/x'")]
    [InlineData(DbKind.Postgres, "SELECT a FROM t FOR UPDATE")]
    [InlineData(DbKind.MySql, "SELECT a FROM t FOR SHARE")]
    [InlineData(DbKind.MySql, "SELECT a FROM t LOCK IN SHARE MODE")]
    [InlineData(DbKind.MySql, "SELECT a FROM t PROCEDURE ANALYSE()")]
    [InlineData(DbKind.MySql, "SELECT SQL_CALC_FOUND_ROWS a FROM t")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t FOR XML PATH")]
    [InlineData(DbKind.SqlServer, "SELECT a FROM t FOR JSON AUTO")]
    [InlineData(DbKind.SqlServer, "SELECT @x = a FROM t")]
    [InlineData(DbKind.SqlServer, "SELECT @x=a FROM t")]
    [InlineData(DbKind.MySql, "SELECT @x := a FROM t")]
    [InlineData(DbKind.Postgres, "WITH d AS (DELETE FROM t RETURNING *) SELECT * FROM d")]
    [InlineData(DbKind.SqlServer, "WITH c AS (SELECT 1 AS a) INSERT INTO t SELECT a FROM c")]
    [InlineData(DbKind.Postgres, "WITH c AS (SELECT 1 AS a) UPDATE t SET a = 1")]
    // Not a SELECT at all.
    [InlineData(DbKind.Sqlite, "INSERT INTO t VALUES (1)")]
    [InlineData(DbKind.Postgres, "UPDATE t SET a = 1")]
    [InlineData(DbKind.SqlServer, "DELETE FROM t")]
    [InlineData(DbKind.SqlServer, "EXEC p")]
    [InlineData(DbKind.Sqlite, "VALUES (1)")]
    [InlineData(DbKind.Postgres, "TABLE t")]
    [InlineData(DbKind.Postgres, "(SELECT a FROM t)")]
    [InlineData(DbKind.Postgres, "")]
    [InlineData(DbKind.Postgres, "-- only a comment")]
    // No table to read: nothing to stop early.
    [InlineData(DbKind.SqlServer, "SELECT 1")]
    [InlineData(DbKind.Postgres, "SELECT generate_series(1, 1000000)")]
    [InlineData(DbKind.Sqlite, "WITH c AS (SELECT a FROM t) SELECT 1")]
    // Several statements, odd text.
    [InlineData(DbKind.Sqlite, "SELECT 1; SELECT 2")]
    [InlineData(DbKind.Postgres, ";SELECT 1")]
    [InlineData(DbKind.Sqlite, "SELECT (1")]
    [InlineData(DbKind.Sqlite, "SELECT 1)")]
    [InlineData(DbKind.MySql, "SELECT /*! SQL_NO_CACHE */ a FROM t")]
    public void Apply_NotEligible_ReturnsNull(DbKind kind, string sql)
    {
        Assert.Null(RowLimitRewrite.Apply(sql, kind, 11));
    }

    [Fact]
    public void Apply_NoUsableLimit_ReturnsNull()
    {
        Assert.Null(RowLimitRewrite.Apply("SELECT 1", DbKind.Sqlite, 0));
        Assert.Null(RowLimitRewrite.Apply("SELECT 1", DbKind.Sqlite, -1));
    }

    [Fact]
    public void MapBack_MovesSpansAfterTheInsertion_AndDropsThoseInsideIt()
    {
        // "SELECT TOP (11) a FROM x": " TOP (11)" was inserted at 6.
        var r = RowLimitRewrite.Apply("SELECT a FROM x", DbKind.SqlServer, 11)!;
        Assert.Equal(6, r.At);
        Assert.Equal(9, r.Inserted);

        Assert.Equal(new ErrorSpan(0, 6), r.MapBack(new ErrorSpan(0, 6)));      // SELECT, before
        Assert.Equal(new ErrorSpan(14, 1), r.MapBack(new ErrorSpan(23, 1)));    // x, after
        Assert.Equal(new ErrorSpan(7, 1), r.MapBack(new ErrorSpan(16, 1)));     // a, right after the insertion
        Assert.Null(r.MapBack(new ErrorSpan(7, 3)));                            // TOP: the user never wrote it
        Assert.Null(r.MapBack(new ErrorSpan(0, 24)));                           // across the insertion
    }

    [Fact]
    public void MapBack_LimitAtTheEnd_KeepsWhatComesBefore()
    {
        var r = RowLimitRewrite.Apply("SELECT a FROM x -- c", DbKind.Postgres, 11)!;
        Assert.Equal(15, r.At);

        Assert.Equal(new ErrorSpan(14, 1), r.MapBack(new ErrorSpan(14, 1)));
        Assert.Null(r.MapBack(new ErrorSpan(16, 5)));                           // LIMIT
    }
}
