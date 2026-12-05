using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>Valid T-SQL must split where the server would, never inside a construct that spans ';', blank lines or comments.</summary>
public class TSqlScriptSplitTests
{
    private const DbKind Ms = DbKind.SqlServer;

    private static string[] Run(string script) => ScriptSplitter.SplitForRun(script, Ms).Select(s => s.Text).ToArray();

    private static string[] Blank(string script, DbKind kind = Ms) => ScriptSplitter.SplitAtBlankLines(script, kind).Select(s => s.Text).ToArray();

    // ---- IF / ELSE ----

    [Theory]
    [InlineData("IF @x = 1 SELECT 1 ELSE SELECT 2")]
    [InlineData("IF @x = 1 SELECT 1; ELSE SELECT 2;")]
    [InlineData("IF @x = 1 SELECT 1;\nELSE\n  SELECT 2")]
    [InlineData("IF @x = 1\n  SELECT 1\n\nELSE\n  SELECT 2")]
    [InlineData("IF @x = 1\n  SELECT 1;\n\nELSE\n  SELECT 2;")]
    [InlineData("IF a = 1 IF b = 2 SELECT 1 ELSE SELECT 2 ELSE SELECT 3")]
    [InlineData("IF a = 1 IF b = 2 SELECT 1; ELSE SELECT 2; ELSE SELECT 3;")]
    [InlineData("IF EXISTS (SELECT 1 FROM t) UPDATE t SET a = 1; ELSE INSERT INTO t (a) VALUES (1);")]
    [InlineData("IF a = 1 BEGIN SELECT 1; END ELSE IF a = 2 BEGIN SELECT 2; END ELSE BEGIN SELECT 3; END")]
    [InlineData("IF a = 1\nBEGIN\n  SELECT 1;\n\n  SELECT 2;\nEND\nELSE\nBEGIN\n  SELECT 3;\n\n  SELECT 4;\nEND")]
    [InlineData("IF a = 1\nBEGIN\n  SELECT 1;\nEND;\nELSE\nBEGIN\n  SELECT 3;\nEND;")]
    [InlineData("WHILE @i < 3 BEGIN SET @i += 1; IF @i = 2 CONTINUE; ELSE PRINT @i; END")]
    public void IfElse_IsOneStatement(string script)
    {
        Assert.Single(Run(script));
        Assert.Single(Blank(script));
    }

    [Fact]
    public void IfElse_StatementAfterwardsIsSeparate()
    {
        const string script = "IF a = 1 SELECT 1; ELSE SELECT 2; SELECT 3";
        Assert.Equal(["IF a = 1 SELECT 1; ELSE SELECT 2", "SELECT 3"], Run(script));
        Assert.Equal(["IF a = 1 SELECT 1; ELSE SELECT 2", "SELECT 3"], Blank(script));
    }

    [Fact]
    public void IfWithoutElse_FollowedByStatement_IsTwo()
    {
        Assert.Equal(["IF OBJECT_ID('t', 'U') IS NOT NULL DROP TABLE t", "CREATE TABLE t (a int)"],
            Run("IF OBJECT_ID('t', 'U') IS NOT NULL DROP TABLE t; CREATE TABLE t (a int);"));
    }

    [Fact]
    public void ElseWord_InsideStringOrVariable_IsNotAnElse()
    {
        Assert.Equal(["SELECT 1", "SELECT 'x'"], Run("SELECT 1; SELECT 'x'"));
        Assert.Equal(["DECLARE @else int = 1", "SELECT 2"], Blank("DECLARE @else int = 1\n\nSELECT 2"));
    }

    // ---- MERGE ----

    private const string Merge =
        "MERGE INTO dbo.tgt AS t\nUSING dbo.src AS s ON t.id = s.id\n\nWHEN MATCHED AND s.del = 1 THEN\n  DELETE\n\n" +
        "WHEN MATCHED THEN\n  UPDATE SET t.a = s.a\n\nWHEN NOT MATCHED BY TARGET THEN\n  INSERT (id, a) VALUES (s.id, s.a)\n\n" +
        "WHEN NOT MATCHED BY SOURCE THEN\n  DELETE\n\nOUTPUT $action, inserted.id, deleted.id INTO @log (act, ni, oi);";

    [Fact]
    public void Merge_WithBlankLinesBetweenClauses_IsOneStatement()
    {
        Assert.Single(Blank(Merge));
        Assert.Single(Run(Merge));
        Assert.Equal(Merge[..^1], Assert.Single(Blank(Merge)));
    }

    [Fact]
    public void Merge_FollowedByStatements_StaysApart()
    {
        var script = Merge + "\n\nSELECT * FROM @log;\nSELECT 2";
        Assert.Equal([Merge[..^1], "SELECT * FROM @log", "SELECT 2"], Blank(script));
        Assert.Equal([Merge[..^1], "SELECT * FROM @log", "SELECT 2"], Run(script));
    }

    [Fact]
    public void Merge_InsideIfAndElse_IsOneStatement()
    {
        var script = "IF @x = 1\n  MERGE t USING s ON t.a = s.a WHEN MATCHED THEN UPDATE SET b = 1;\nELSE\n  MERGE t USING s ON t.a = s.a WHEN NOT MATCHED THEN INSERT (a) VALUES (s.a);";
        Assert.Single(Run(script));
        Assert.Single(Blank(script));
    }

    // ---- constructs that span blank lines ----

    [Theory]
    [InlineData("WITH a AS (SELECT 1 AS x)\n\nSELECT * FROM a")]
    [InlineData("WITH a AS (\n  SELECT 1 AS x\n\n  UNION ALL\n\n  SELECT 2\n),\n\nb AS (SELECT 3 AS y)\n\nSELECT * FROM a, b")]
    [InlineData(";WITH a AS (SELECT 1 AS x)\n\nSELECT * FROM a")]
    [InlineData("SELECT *\nFROM (\n  SELECT 1 AS x\n\n) q")]
    [InlineData("SELECT a FROM t\nUNION ALL\n\nSELECT b FROM u")]
    [InlineData("SELECT a FROM t\n\nUNION ALL\nSELECT b FROM u")]
    [InlineData("SELECT CASE WHEN a = 1 THEN 'x'\n\n  ELSE 'y' END\nFROM t")]
    [InlineData("SELECT CASE\n  WHEN a = 1 THEN 'x'\n\n  WHEN a = 2 THEN 'z'\nEND\nFROM t")]
    [InlineData("SELECT a,\n\n  b\nFROM t")]
    [InlineData("SELECT a FROM t\n\nWHERE a = 1")]
    [InlineData("SELECT a FROM t\n\nORDER BY a")]
    [InlineData("SELECT a FROM t\n\nOPTION (RECOMPILE)")]
    [InlineData("INSERT INTO t (a)\nOUTPUT inserted.a\n\nVALUES (1)")]
    [InlineData("SELECT a FROM t\n\nFOR JSON PATH")]
    public void BlankLine_InsideOneStatement_DoesNotCut(string script) => Assert.Single(Blank(script));

    [Theory]
    [InlineData(DbKind.Postgres)]
    [InlineData(DbKind.Sqlite)]
    [InlineData(DbKind.MySql)]
    public void BlankLine_InsideParenthesesOrCte_DoesNotCutOtherEngines(DbKind kind)
    {
        Assert.Single(Blank("WITH a AS (SELECT 1 AS x)\n\nSELECT * FROM a", kind));
        Assert.Single(Blank("SELECT * FROM (\n  SELECT 1\n\n) q", kind));
        Assert.Single(Blank("SELECT CASE WHEN a THEN 1\n\n ELSE 2 END FROM t", kind));
        Assert.Equal(["SELECT 1", "SELECT 2"], Blank("SELECT 1\n\nSELECT 2", kind));
    }

    [Fact]
    public void BlankLines_BetweenIndependentStatements_StillCut()
    {
        Assert.Equal(["SET NOCOUNT ON", "SELECT 1", "DECLARE @a int = 1", "UPDATE t SET a = 1", "WITH x AS (SELECT 1 a) SELECT * FROM x"],
            Blank("SET NOCOUNT ON\n\nSELECT 1\n\nDECLARE @a int = 1\n\nUPDATE t SET a = 1\n\nWITH x AS (SELECT 1 a) SELECT * FROM x"));
        Assert.Equal(["SELECT 1 FROM t WITH (NOLOCK)", "SELECT 2"], Blank("SELECT 1 FROM t WITH (NOLOCK)\n\nSELECT 2"));
    }

    [Fact]
    public void BlankLine_InsideBeginEnd_DoesNotCut()
    {
        const string script = "BEGIN TRY\n  SELECT 1\n\n  SELECT 2\nEND TRY\nBEGIN CATCH\n  SELECT ERROR_NUMBER();\n\n  THROW;\nEND CATCH";
        Assert.Single(Blank(script));
        Assert.Single(Run(script));
    }

    [Fact]
    public void BeginTran_IsNotABlock()
    {
        Assert.Equal(["BEGIN TRAN", "UPDATE t SET a = 1", "COMMIT"], Blank("BEGIN TRAN\n\nUPDATE t SET a = 1\n\nCOMMIT"));
        Assert.Equal(["BEGIN TRANSACTION", "SELECT 1", "COMMIT TRAN"], Run("BEGIN TRANSACTION; SELECT 1; COMMIT TRAN;"));
    }

    [Fact]
    public void VariablesNamedLikeKeywords_AreNotBlocks()
    {
        Assert.Equal(["DECLARE @begin int, @end int", "SELECT @begin, @end"], Blank("DECLARE @begin int, @end int\n\nSELECT @begin, @end"));
        Assert.Equal(["SELECT @case", "SELECT 2"], Blank("SELECT @case\n\nSELECT 2"));
        Assert.Equal(["SELECT t.[begin] FROM t", "SELECT 2"], Blank("SELECT t.[begin] FROM t\n\nSELECT 2"));
    }

    // ---- routines ----

    [Theory]
    [InlineData("CREATE PROC p AS SELECT 1; SELECT 2")]
    [InlineData("CREATE PROCEDURE dbo.p @a int AS\nSELECT 1;\n\nSELECT @a;")]
    [InlineData("CREATE OR ALTER PROCEDURE dbo.p AS\nSET NOCOUNT ON;\n\nSELECT 1;")]
    [InlineData("ALTER PROC p AS BEGIN SELECT 1; SELECT 2; END")]
    [InlineData("CREATE FUNCTION f() RETURNS int AS BEGIN DECLARE @a int = 1; RETURN @a; END")]
    [InlineData("CREATE TRIGGER tr ON t AFTER INSERT AS INSERT INTO log SELECT * FROM inserted; UPDATE t SET a = 1;")]
    [InlineData("/* header */\n-- x\nCREATE PROC p AS SELECT 1; SELECT 2")]
    public void RoutineBody_IsOneStatementUpToGo(string create)
    {
        // A statement's text never ends with its own terminator.
        var body = create.TrimEnd(';');
        Assert.Equal([body], Run(create));
        Assert.Equal([body], Blank(create));
        Assert.Equal([body], Run(create + "\nGO"));
        Assert.Equal([body, "SELECT 9"], Run(create + "\nGO\nSELECT 9"));
        Assert.Equal([body, "SELECT 9"], Blank(create + "\nGO\nSELECT 9"));
    }

    [Fact]
    public void Create_TableViewIndex_StillSplitAtSemicolons()
    {
        Assert.Equal(["CREATE TABLE t (a int)", "CREATE VIEW v AS SELECT 1 a", "CREATE INDEX i ON t (a)"],
            Run("CREATE TABLE t (a int); CREATE VIEW v AS SELECT 1 a; CREATE INDEX i ON t (a);"));
    }

    // ---- GO ----

    [Theory]
    [InlineData("SELECT 1\nGO\nSELECT 2")]
    [InlineData("SELECT 1\ngo\nSELECT 2")]
    [InlineData("SELECT 1\r\nGO\r\nSELECT 2")]
    [InlineData("SELECT 1\rGO\rSELECT 2")]
    [InlineData("SELECT 1\n  GO  \n  SELECT 2")]
    [InlineData("SELECT 1\nGO -- done\nSELECT 2")]
    [InlineData("SELECT 1\nGO /* done */\nSELECT 2")]
    [InlineData("SELECT 1\nGO 1\nSELECT 2")]
    [InlineData("SELECT 1\n/* c */ GO\nSELECT 2")]
    [InlineData("SELECT 1\nGO /* c */ 1\nSELECT 2")]
    [InlineData("SELECT 1\nGO 1 /* c */\nSELECT 2")]
    public void Go_Separates(string script) => Assert.Equal(["SELECT 1", "SELECT 2"], Run(script));

    [Fact]
    public void Go_AtEndWithoutNewline_Separates() => Assert.Equal(["SELECT 1"], Run("SELECT 1\nGO"));

    [Theory]
    [InlineData("SELECT go FROM t")]
    [InlineData("SELECT 1 AS go")]
    [InlineData("SELECT [GO] FROM t\nWHERE x = 'a\nGO\nb'")]
    [InlineData("SELECT 1 /*\nGO\n*/")]
    [InlineData("GOTO lbl\nlbl: SELECT 1")]
    public void Go_AsWordOrInText_DoesNotSeparate(string script) => Assert.Single(Run(script));

    // ---- comments, line endings, odd input ----

    [Fact]
    public void Comments_InOddPlaces()
    {
        Assert.Equal(["SELECT 1"], Run("SELECT 1 -- at eof"));
        Assert.Equal(["/* a /* nested */ still */ SELECT 1"], Run("/* a /* nested */ still */ SELECT 1;"));
        Assert.Equal(["SELECT /* ; */ 1"], Run("SELECT /* ; */ 1; -- tail"));
        Assert.Empty(Run("-- only a comment"));
        Assert.Empty(Run("/* only */\nGO\n-- more\nGO"));
    }

    [Fact]
    public void Bom_IsBlank()
    {
        var statements = ScriptSplitter.SplitForRun("﻿SELECT 1\nGO\nSELECT 2", Ms);
        Assert.Equal(["SELECT 1", "SELECT 2"], statements.Select(s => s.Text).ToArray());
    }

    [Theory]
    [InlineData("SELECT 'unterminated")]
    [InlineData("SELECT [unterminated")]
    [InlineData("SELECT \"unterminated")]
    [InlineData("SELECT /* unterminated")]
    [InlineData("BEGIN SELECT 1;")]
    [InlineData("CASE WHEN")]
    [InlineData("IF 1 = 1 SELECT 1; ELSE")]
    [InlineData("))) ((( ;;; GO")]
    public void Unterminated_DoesNotThrow(string script)
    {
        Run(script);
        Blank(script);
        ScriptSplitter.StatementAtCaret(script, Ms, script.Length);
    }

    [Fact]
    public void Strings_Identifiers_AndEscapes_AreOpaque()
    {
        Assert.Equal(["SELECT N'it''s; GO' AS [a]];b], \"c;d\" FROM x..y", "SELECT 2"],
            Run("SELECT N'it''s; GO' AS [a]];b], \"c;d\" FROM x..y; SELECT 2"));
        Assert.Equal(["SELECT {fn NOW()}, {d '2020-01-01'}", "SELECT @@ROWCOUNT, $action, $PARTITION.pf(1)"],
            Run("SELECT {fn NOW()}, {d '2020-01-01'}; SELECT @@ROWCOUNT, $action, $PARTITION.pf(1);"));
    }

    [Fact]
    public void Cursor_Label_Goto_SplitAtSemicolons_AndDynamicSqlIsOpaque()
    {
        var script = "DECLARE c CURSOR FOR SELECT 1;\nOPEN c;\nFETCH NEXT FROM c;\nCLOSE c;\nDEALLOCATE c;\nlbl:\nSELECT 1;\nGOTO lbl;\nTHROW 50000, 'x', 1;";

        // The label has no ';' of its own: it opens the statement after it.
        Assert.Equal(8, Run(script).Length);
        Assert.Equal(["EXEC('SELECT 1; SELECT 2')", "EXEC sp_executesql N'SELECT 1; GO', N'@a int', @a = 1"],
            Run("EXEC('SELECT 1; SELECT 2');\nEXEC sp_executesql N'SELECT 1; GO', N'@a int', @a = 1;"));
    }

    [Fact]
    public void CaretOnElse_RunsTheWholeIf()
    {
        const string script = "IF @x = 1\n  SELECT 1\n\nELSE\n  SELECT 2";
        Assert.Equal(script, ScriptSplitter.StatementAtCaret(script, Ms, script.Length - 2)!.Text);
        Assert.Equal(script, ScriptSplitter.StatementAtCaret(script, Ms, 3)!.Text);
    }
}
