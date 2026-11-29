using System.Diagnostics;
using System.Text;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class SqlFoldingTests
{
    // "Kind first-last" with 1-based lines: the line that stays visible and the line where the hidden text ends.
    private static List<string> Folds(string text, DbKind kind = DbKind.Postgres) =>
        SqlFolding.Compute(text.ReplaceLineEndings("\n"), kind)
            .Select(f => $"{f.Kind} {LineOf(text, f.Start)}-{LineOf(text, f.End)}").ToList();

    private static int LineOf(string text, int offset) => text.ReplaceLineEndings("\n")[..offset].Count(c => c == '\n') + 1;

    [Theory]
    [InlineData(DbKind.Postgres)]
    [InlineData(DbKind.SqlServer)]
    [InlineData(DbKind.Sqlite)]
    [InlineData(DbKind.MySql)]
    public void MultiLineStatement_Folds_SingleLineDoesNot(DbKind kind)
    {
        var folds = Folds("SELECT 1;\nSELECT a,\n  b\nFROM t;\n", kind);
        Assert.Equal(["Statement 2-4"], folds);
    }

    [Fact]
    public void Statement_KeepsSemicolonVisible_AndStartsAtItsCode()
    {
        const string text = "-- note\nSELECT a\nFROM t;";
        var fold = Assert.Single(SqlFolding.Compute(text, DbKind.Sqlite));
        Assert.Equal(text.IndexOf("SELECT a", StringComparison.Ordinal) + "SELECT a".Length, fold.Start);
        Assert.Equal(text.IndexOf(';'), fold.End);
    }

    [Fact]
    public void Parentheses_FoldSubQueryAndCte_ClosingParenStaysVisible()
    {
        const string text = "WITH\n  x AS (\n    SELECT id\n    FROM t\n  ), y AS (\n    SELECT 1\n  )\nSELECT * FROM x, y;";
        var folds = SqlFolding.Compute(text, DbKind.Postgres);
        var paren = folds.Where(f => f.Kind == SqlFoldKind.Parentheses).ToList();
        Assert.Equal(2, paren.Count);
        Assert.Equal('(', text[paren[0].Start - 1]);
        Assert.Equal(')', text[paren[0].End]);
        Assert.Contains(folds, f => f.Kind == SqlFoldKind.Statement && f.Start == text.IndexOf('\n'));
    }

    [Fact]
    public void Parentheses_ThatHideNothing_DoNotFold()
    {
        Assert.Equal(["Statement 1-2"], Folds("SELECT f(\n);"));
    }

    [Fact]
    public void ColumnList_OnTheStatementLine_KeepsTheWiderFold()
    {
        // The statement and its column list start on the same line: one chevron, for the statement.
        var folds = Folds("CREATE TABLE t (\n  id int,\n  name text\n);");
        Assert.Equal(["Statement 1-4"], folds);
    }

    [Fact]
    public void SqlServer_BeginEnd_TryCatch_AndTransactionsAreNotBlocks()
    {
        const string text = "BEGIN TRANSACTION;\nIF @x = 1\nBEGIN\n  SELECT 1;\n  SELECT 2;\nEND\nBEGIN TRY\n  SELECT 3;\nEND TRY\nBEGIN CATCH\n  SELECT 4;\nEND CATCH\nCOMMIT;";
        var blocks = Folds(text, DbKind.SqlServer).Where(f => f.StartsWith("Block")).ToList();
        Assert.Equal(["Block 3-6", "Block 7-9", "Block 10-12"], blocks);
    }

    [Fact]
    public void SqlServer_EndFollowedByIf_IsAnotherStatement()
    {
        const string text = "BEGIN\n  SELECT 1;\nEND\nIF 1 = 1\nBEGIN\n  SELECT 2;\nEND";
        var blocks = Folds(text, DbKind.SqlServer).Where(f => f.StartsWith("Block")).ToList();
        Assert.Equal(["Block 1-3", "Block 5-7"], blocks);
    }

    [Fact]
    public void Case_FoldsToItsEnd()
    {
        const string text = "SELECT a,\n  CASE\n    WHEN a THEN 1\n    ELSE 2\n  END AS v\nFROM t;";
        var folds = SqlFolding.Compute(text, DbKind.Sqlite);
        var block = Assert.Single(folds, f => f.Kind == SqlFoldKind.Block);
        Assert.Equal(text.IndexOf("END", StringComparison.Ordinal), block.End);
    }

    [Fact]
    public void Postgres_DollarBody_AndPlpgsqlBlocks()
    {
        const string text = """
            CREATE FUNCTION f() RETURNS void AS $$
            BEGIN
              IF NOT found THEN
                RAISE NOTICE 'x';
              END IF;
              FOR i IN 1..3 LOOP
                PERFORM 1;
              END LOOP;
            END;
            $$ LANGUAGE plpgsql;
            """;
        var folds = Folds(text);
        Assert.Contains("Statement 1-10", folds);
        Assert.Contains("Block 2-9", folds);
        Assert.Contains("Block 3-5", folds);
        Assert.Contains("Block 6-8", folds);
        // The body starts on the statement's line: the wider statement fold keeps that line.
        Assert.DoesNotContain(folds, f => f.StartsWith("Body"));
    }

    [Fact]
    public void Postgres_DollarBody_OnItsOwnLine_FoldsBetweenItsQuotes()
    {
        const string text = "CREATE FUNCTION f() RETURNS int\nLANGUAGE sql AS $body$\n  SELECT 1;\n  SELECT 2;\n$body$;";
        var fold = Assert.Single(SqlFolding.Compute(text, DbKind.Postgres), f => f.Kind == SqlFoldKind.Body);
        Assert.Equal(text.LastIndexOf("$body$", StringComparison.Ordinal), fold.End);
    }

    [Fact]
    public void Postgres_IfExists_OfDdl_OpensNoBlock()
    {
        Assert.Equal(["Statement 1-2"], Folds("DROP TABLE IF EXISTS t\n  CASCADE;"));
        Assert.Empty(Folds("BEGIN;\nSELECT 1;\nCOMMIT;"));
    }

    [Fact]
    public void MySql_WhileAndRepeat_AndTheIfFunction()
    {
        const string text = "CREATE PROCEDURE p()\nBEGIN\n  WHILE x < 3 DO\n    SET x = IF(x > 1, x, x + 1);\n  END WHILE;\n  REPEAT\n    SET x = x - 1;\n  UNTIL x = 0 END REPEAT;\nEND";
        var blocks = Folds(text, DbKind.MySql).Where(f => f.StartsWith("Block")).ToList();
        Assert.Equal(["Block 2-9", "Block 3-5", "Block 6-8"], blocks);
    }

    [Fact]
    public void Sqlite_TriggerBody_FoldsFromBeginToEnd()
    {
        const string text = "CREATE TRIGGER t AFTER INSERT ON a\nBEGIN\n  UPDATE b SET n = n + 1;\nEND;";
        Assert.Contains("Block 2-4", Folds(text, DbKind.Sqlite));
    }

    [Fact]
    public void BlockComment_AndRunsOfThreeLineComments()
    {
        const string text = "/* header\n   more\n*/\n-- one\n-- two\n-- three\nSELECT 1;\n-- a\n-- b\nSELECT 2; -- trailing\n-- c\n-- d";
        var folds = Folds(text, DbKind.Sqlite);
        Assert.Equal(["Comment 1-3", "Comment 4-6"], folds);
    }

    [Fact]
    public void WordsInStringsAndComments_OpenNothing()
    {
        Assert.DoesNotContain(Folds("SELECT 'BEGIN\n(' AS x; -- END\nSELECT 1;", DbKind.Sqlite), f => !f.StartsWith("Statement"));
    }

    [Theory]
    [InlineData(DbKind.Postgres, "--")]
    [InlineData(DbKind.SqlServer, "--")]
    [InlineData(DbKind.MySql, "#")]
    public void RegionMarkers_FoldTheirLines(DbKind kind, string comment)
    {
        var text = $"{comment} region Setup\nSELECT 1;\nSELECT 2;\n{comment} endregion\nSELECT 3;";
        Assert.Equal(["Region 1-4"], Folds(text, kind));
    }

    [Fact]
    public void CrLfText_FoldStartsBeforeTheLineBreak()
    {
        const string text = "SELECT a,\r\n  b\r\nFROM t;";
        var fold = Assert.Single(SqlFolding.Compute(text, DbKind.SqlServer));
        Assert.Equal(text.IndexOf('\r'), fold.Start);
    }

    [Fact]
    public void Unbalanced_Text_NeverThrows()
    {
        foreach (var text in new[] { "END END )))", "BEGIN\nCASE\n(", "$$\nfoo", "/* open\n", "END IF;\nEND LOOP;" })
            foreach (var kind in Enum.GetValues<DbKind>())
                _ = SqlFolding.Compute(text, kind);
    }

    [Fact]
    public void FiveThousandLines_ComputeInMilliseconds()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 500; i++)
            sb.Append("-- query ").Append(i).Append("\nWITH x AS (\n  SELECT id, name\n  FROM t\n  WHERE id > ").Append(i)
              .Append("\n)\nSELECT CASE WHEN a THEN 1\n  ELSE 2 END\nFROM x;\n\n");
        var text = sb.ToString();
        Assert.True(text.Count(c => c == '\n') >= 5000);
        SqlFolding.Compute(text, DbKind.Postgres);   // warm-up (JIT)
        var watch = Stopwatch.StartNew();
        var folds = SqlFolding.Compute(text, DbKind.Postgres);
        watch.Stop();
        Assert.True(folds.Count >= 1000);
        Assert.True(watch.ElapsedMilliseconds < 100, $"{watch.ElapsedMilliseconds} ms");
    }
}
