using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>Valid PostgreSQL, SQLite and MySQL text must split, guard and read where the server would.</summary>
public class SqlDialectsScriptTests
{
    private static string[] Split(string script, DbKind kind) => ScriptSplitter.Split(script, kind).Select(s => s.Text).ToArray();

    private static string[] Run(string script, DbKind kind) => ScriptSplitter.SplitForRun(script, kind).Select(s => s.Text).ToArray();

    private static string[] Blank(string script, DbKind kind) => ScriptSplitter.SplitAtBlankLines(script, kind).Select(s => s.Text).ToArray();

    private static string[] Keep(string script, DbKind kind) => ScriptSplitter.SplitKeepingConstructs(script, kind).Select(s => s.Text).ToArray();

    // ---- compound bodies: a ';' inside BEGIN ... END is not a cut ----

    [Theory]
    [InlineData(DbKind.Sqlite, "CREATE TRIGGER tr AFTER INSERT ON t BEGIN UPDATE u SET a = 1; INSERT INTO log VALUES (1); END")]
    [InlineData(DbKind.Sqlite, "CREATE TEMP TRIGGER tr AFTER INSERT ON t BEGIN SELECT 1; END")]
    [InlineData(DbKind.Sqlite, "CREATE TRIGGER IF NOT EXISTS tr AFTER INSERT ON t BEGIN SELECT 1; SELECT 2; END")]
    [InlineData(DbKind.Sqlite, "CREATE TRIGGER tr AFTER INSERT ON t\nFOR EACH ROW WHEN NEW.a > 0\nBEGIN\n  UPDATE u SET a = CASE WHEN NEW.a > 1 THEN 1 ELSE 2 END;\n\n  DELETE FROM v;\nEND")]
    [InlineData(DbKind.MySql, "CREATE PROCEDURE p() BEGIN SELECT 1; SELECT 2; END")]
    [InlineData(DbKind.MySql, "CREATE TRIGGER tr BEFORE INSERT ON t FOR EACH ROW BEGIN SET NEW.a = 1; SET NEW.b = 2; END")]
    [InlineData(DbKind.MySql, "CREATE FUNCTION f() RETURNS INT DETERMINISTIC BEGIN DECLARE x INT; SET x = 1; RETURN x; END")]
    [InlineData(DbKind.MySql, "CREATE EVENT e ON SCHEDULE EVERY 1 DAY DO BEGIN DELETE FROM t; DELETE FROM u; END")]
    [InlineData(DbKind.MySql, "CREATE DEFINER=`root`@`localhost` PROCEDURE p(IN a INT)\nBEGIN\n  IF a > 1 THEN\n    SELECT 1;\n  ELSE\n    SELECT 2;\n  END IF;\n\n  WHILE a < 3 DO\n    SET a = a + 1;\n  END WHILE;\nEND")]
    [InlineData(DbKind.MySql, "CREATE PROCEDURE p()\nBEGIN\n  lbl: LOOP\n    SET @i = @i + 1;\n    IF @i > 3 THEN LEAVE lbl; END IF;\n  END LOOP lbl;\n\n  REPEAT SET @i = 1; UNTIL @i > 2 END REPEAT;\n  CASE @i WHEN 1 THEN SELECT 1; ELSE SELECT 2; END CASE;\nEND")]
    [InlineData(DbKind.Postgres, "CREATE FUNCTION f(a int) RETURNS int LANGUAGE sql BEGIN ATOMIC SELECT a; SELECT 2; END")]
    [InlineData(DbKind.Postgres, "CREATE PROCEDURE p() LANGUAGE sql BEGIN ATOMIC\n INSERT INTO t VALUES (1);\n\n INSERT INTO t VALUES (2);\nEND")]
    public void CompoundBody_IsOneStatement(DbKind kind, string script)
    {
        Assert.Equal([script], Split(script, kind));
        Assert.Equal([script], Run(script, kind));
        Assert.Equal([script], Blank(script, kind));
        Assert.Equal([script], Keep(script, kind));
        Assert.Equal(script, ScriptSplitter.StatementAtCaret(script, kind, script.Length / 2)!.Text);
    }

    [Theory]
    [InlineData(DbKind.Sqlite, "CREATE TRIGGER tr AFTER INSERT ON t BEGIN SELECT 1; END")]
    [InlineData(DbKind.MySql, "CREATE PROCEDURE p() BEGIN SELECT 1; SELECT 2; END")]
    [InlineData(DbKind.Postgres, "CREATE FUNCTION f() RETURNS int LANGUAGE sql BEGIN ATOMIC SELECT 1; END")]
    public void CompoundBody_StatementsAroundItStayApart(DbKind kind, string body)
    {
        var script = "SELECT 0;\n" + body + ";\nSELECT 2;";
        Assert.Equal(["SELECT 0", body, "SELECT 2"], Split(script, kind));
        Assert.Equal(["SELECT 0", body, "SELECT 2"], Run(script, kind));
        Assert.Equal(["SELECT 0", body, "SELECT 2"], Blank(script, kind));
    }

    [Fact]
    public void MySql_CustomDelimiter_StillCutsAtItsDelimiter()
    {
        const string script = "DELIMITER $$\nCREATE PROCEDURE p()\nBEGIN\n SELECT 1;\n\n SELECT 2;\nEND$$\nDELIMITER ;\nSELECT 3;";
        Assert.Equal(["CREATE PROCEDURE p()\nBEGIN\n SELECT 1;\n\n SELECT 2;\nEND", "SELECT 3"], Split(script, DbKind.MySql));
        // A body that never balances must not swallow the delimiter or what follows.
        const string open = "DELIMITER //\nCREATE PROCEDURE p() BEGIN SELECT 1; //\nDELIMITER ;\nSELECT 3;";
        Assert.Equal("SELECT 3", Split(open, DbKind.MySql)[^1]);
    }

    [Theory]
    [InlineData(DbKind.Postgres, "BEGIN; UPDATE t SET a=1; COMMIT;")]
    [InlineData(DbKind.Sqlite, "BEGIN; UPDATE t SET a=1; COMMIT;")]
    [InlineData(DbKind.Sqlite, "BEGIN IMMEDIATE; UPDATE t SET a=1; COMMIT;")]
    [InlineData(DbKind.MySql, "BEGIN; UPDATE t SET a=1; COMMIT;")]
    [InlineData(DbKind.MySql, "START TRANSACTION; UPDATE t SET a=1; COMMIT;")]
    public void TransactionBegin_IsNotABlock(DbKind kind, string script)
    {
        Assert.Equal(3, Split(script, kind).Length);
        Assert.Equal(3, Run(script, kind).Length);
        Assert.Equal(3, Blank(script, kind).Length);
    }

    [Theory]
    [InlineData(DbKind.Postgres, "CREATE TABLE begin_t (a int); SELECT 1; END")]
    [InlineData(DbKind.Sqlite, "CREATE TABLE t (begin int, \"end\" int); SELECT 1")]
    [InlineData(DbKind.MySql, "CREATE TABLE t (a int); SELECT 1; SELECT 2")]
    public void CreateOtherThanARoutine_StaysSplit(DbKind kind, string script)
    {
        Assert.Equal(script.Split(';').Length, Split(script, kind).Length);
    }

    [Theory]
    [InlineData(DbKind.Postgres, "CREATE FUNCTION f() RETURNS int AS $$ BEGIN RETURN 1; END; $$ LANGUAGE plpgsql; SELECT f();")]
    public void DollarBody_DoesNotNeedTheBlockRule(DbKind kind, string script)
    {
        Assert.Equal(["CREATE FUNCTION f() RETURNS int AS $$ BEGIN RETURN 1; END; $$ LANGUAGE plpgsql", "SELECT f()"], Split(script, kind));
    }

    // ---- blank lines inside one statement ----

    [Theory]
    [InlineData(DbKind.Postgres, "CREATE TABLE t AS\n\nSELECT 1")]
    [InlineData(DbKind.Postgres, "INSERT INTO\n\nt VALUES (1)")]
    [InlineData(DbKind.Sqlite, "SELECT a AS\n\nb FROM t")]
    public void DanglingWord_HoldsTheBlankLine(DbKind kind, string script)
    {
        Assert.Equal([script], Blank(script, kind));
    }

    // ---- read-only guard ----

    [Theory]
    [InlineData(DbKind.Postgres, "TABLE t")]
    [InlineData(DbKind.Postgres, "TABLE ONLY public.t")]
    [InlineData(DbKind.Postgres, "SELECT * FROM events WHERE call = 1 AND backup IS NULL AND kill > 0")]
    [InlineData(DbKind.Postgres, "SELECT rename, restore, exec, grant_id FROM t")]
    [InlineData(DbKind.Sqlite, "SELECT attach, detach, vacuum, reindex FROM t")]
    [InlineData(DbKind.MySql, "SELECT `rename`, kill, shutdown FROM t")]
    [InlineData(DbKind.MySql, "SELECT TRUNCATE(1.234, 1), INSERT('abc', 1, 1, 'x'), REPLACE('a','b','c')")]
    [InlineData(DbKind.MySql, "SELECT * FROM t FOR UPDATE")]
    [InlineData(DbKind.MySql, "SELECT * FROM t LOCK IN SHARE MODE")]
    [InlineData(DbKind.MySql, "SHOW GRANTS FOR 'u'@'h'")]
    [InlineData(DbKind.Postgres, "SELECT * FROM t FOR NO KEY UPDATE SKIP LOCKED")]
    [InlineData(DbKind.Sqlite, "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM c WHERE x<5) SELECT * FROM c")]
    [InlineData(DbKind.Sqlite, "PRAGMA table_info('t'); PRAGMA main.index_list(t)")]
    public void Guard_ValidReadsPass(DbKind kind, string sql)
    {
        Assert.False(ReadOnlyGuard.IsWrite(sql, kind));
    }

    [Theory]
    [InlineData(DbKind.Postgres, "TABLE t; DELETE FROM t")]
    [InlineData(DbKind.Postgres, "WITH x AS (DELETE FROM t RETURNING *) SELECT * FROM x")]
    [InlineData(DbKind.Postgres, "EXPLAIN ANALYZE INSERT INTO t VALUES (1)")]
    [InlineData(DbKind.Postgres, "SELECT 1; CALL p()")]
    [InlineData(DbKind.Sqlite, "WITH x AS (SELECT 1) DELETE FROM t")]
    [InlineData(DbKind.Sqlite, "SELECT 1; VACUUM")]
    [InlineData(DbKind.Sqlite, "SELECT 1; ATTACH 'x' AS y")]
    [InlineData(DbKind.MySql, "SELECT 1 INTO OUTFILE '/tmp/x'")]
    [InlineData(DbKind.MySql, "SELECT 1; TRUNCATE t")]
    [InlineData(DbKind.MySql, "TRUNCATE(1.2, 1); TRUNCATE t")]
    [InlineData(DbKind.MySql, "TRUNCATE t")]
    [InlineData(DbKind.MySql, "WITH x AS (SELECT 1) UPDATE t SET a = 1")]
    public void Guard_WritesStayRefused(DbKind kind, string sql)
    {
        Assert.True(ReadOnlyGuard.IsWrite(sql, kind));
    }

    // ---- table names ----

    [Theory]
    [InlineData(DbKind.Postgres, "SELECT EXTRACT(YEAR FROM created), SUBSTRING(a FROM 1 FOR 2), TRIM(BOTH ' ' FROM b) FROM t", "t")]
    [InlineData(DbKind.MySql, "SELECT EXTRACT(YEAR FROM created), TRIM(LEADING 'x' FROM b) FROM t", "t")]
    [InlineData(DbKind.Postgres, "SELECT * FROM t1 a, t2 b WHERE a.x IS DISTINCT FROM b.x", "t1,t2")]
    [InlineData(DbKind.Postgres, "DELETE FROM ONLY t WHERE a = 1", "t")]
    [InlineData(DbKind.Postgres, "UPDATE ONLY t SET a = 1", "t")]
    [InlineData(DbKind.Postgres, "TRUNCATE TABLE ONLY t", "t")]
    [InlineData(DbKind.Postgres, "SELECT * FROM t FOR UPDATE SKIP LOCKED", "t")]
    [InlineData(DbKind.MySql, "INSERT INTO t (a) VALUES (1) ON DUPLICATE KEY UPDATE a = VALUES(a)", "t")]
    [InlineData(DbKind.MySql, "SELECT 1 FROM t INTO OUTFILE '/tmp/x'", "t")]
    [InlineData(DbKind.Postgres, "SELECT EXTRACT(YEAR FROM (SELECT d FROM u LIMIT 1)) FROM t", "u,t")]
    public void TablesIn_IgnoresFromThatIsNotATable(DbKind kind, string sql, string expected)
    {
        Assert.Equal(expected.Split(','), SqlCompletion.TablesIn(sql, kind));
    }

    // ---- row limit, parameters, folding ----

    [Theory]
    [InlineData(DbKind.Postgres, "SELECT a::text FROM t WHERE c = $1 -- x", "SELECT a::text FROM t WHERE c = $1 LIMIT 10 -- x")]
    [InlineData(DbKind.Sqlite, "SELECT * FROM t WHERE a = ?1;", "SELECT * FROM t WHERE a = ?1 LIMIT 10;")]
    [InlineData(DbKind.MySql, "SELECT * FROM t # c; d\nWHERE a = 1", "SELECT * FROM t # c; d\nWHERE a = 1 LIMIT 10")]
    public void RowLimit_GoesAfterTheLastToken(DbKind kind, string sql, string expected)
    {
        Assert.Equal(expected, RowLimitRewrite.Apply(sql, kind, 10)?.Text);
    }

    [Theory]
    [InlineData(DbKind.Postgres, "SELECT * FROM t LIMIT 10 OFFSET 5")]
    [InlineData(DbKind.Postgres, "SELECT * FROM t FOR UPDATE SKIP LOCKED")]
    [InlineData(DbKind.Postgres, "SELECT * FROM t ORDER BY a FETCH FIRST 5 ROWS ONLY")]
    [InlineData(DbKind.MySql, "SELECT * FROM t LIMIT 5, 10")]
    [InlineData(DbKind.MySql, "SELECT @x := a FROM t")]
    [InlineData(DbKind.Sqlite, "SELECT * FROM t UNION SELECT * FROM u")]
    [InlineData(DbKind.Postgres, "WITH i AS (INSERT INTO t VALUES (1) RETURNING *) SELECT * FROM i")]
    public void RowLimit_LeavesAlone(DbKind kind, string sql)
    {
        Assert.Null(RowLimitRewrite.Apply(sql, kind, 10));
    }

    [Fact]
    public void Folding_CompoundBodiesNest()
    {
        const string trigger = "CREATE TRIGGER tr AFTER INSERT ON t\nBEGIN\n  UPDATE u SET a = 1;\n  DELETE FROM v;\nEND";
        var folds = SqlFolding.Compute(trigger, DbKind.Sqlite);
        Assert.Contains(folds, f => f.Kind == SqlFoldKind.Block);
        Assert.All(folds, f => Assert.True(f.End <= trigger.Length));
        var proc = "CREATE PROCEDURE p()\nBEGIN\n  IF 1 THEN\n    SELECT 1;\n  END IF;\n  SELECT 2;\nEND";
        var procFolds = SqlFolding.Compute(proc, DbKind.MySql);
        Assert.Equal(2, procFolds.Count(f => f.Kind == SqlFoldKind.Block));
    }
}
