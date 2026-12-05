using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>Folding, colouring, formatting and parameter detection on real-world T-SQL.</summary>
public class TSqlToolingTests
{
    private const DbKind Ms = DbKind.SqlServer;

    private static readonly string[] Corpus =
    [
        ";WITH a AS (SELECT 1 AS x), b AS (SELECT x + 1 AS y FROM a) SELECT * FROM a CROSS JOIN b",
        "WITH r AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM r WHERE n < 10) SELECT n FROM r OPTION (MAXRECURSION 100)",
        "MERGE INTO dbo.tgt AS t USING dbo.src AS s ON t.id = s.id WHEN MATCHED THEN UPDATE SET t.a = s.a WHEN NOT MATCHED BY TARGET THEN INSERT (id, a) VALUES (s.id, s.a) WHEN NOT MATCHED BY SOURCE THEN DELETE OUTPUT $action, inserted.id, deleted.id;",
        "INSERT INTO t (a) OUTPUT inserted.id INTO @ids (id) SELECT a FROM s",
        "SELECT TOP (10) PERCENT WITH TIES a, b FROM t ORDER BY a",
        "SELECT a, SUM(b) OVER (PARTITION BY c ORDER BY d ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS s FROM t",
        "SELECT * FROM t CROSS APPLY (SELECT TOP 1 * FROM u WHERE u.id = t.id ORDER BY u.d DESC) x OUTER APPLY dbo.f(t.id) y",
        "SELECT * FROM (SELECT a, b FROM t) s PIVOT (SUM(b) FOR a IN ([x], [y])) p",
        "SELECT * FROM t UNPIVOT (v FOR k IN (a, b)) u",
        "SELECT a INTO #t FROM t; SELECT * FROM ##g",
        "DECLARE @t TABLE (id int, name nvarchar(50)); INSERT INTO @t SELECT id, name FROM t; SELECT @@ROWCOUNT, @@IDENTITY, @@VERSION",
        "SELECT N'it''s' AS a, [odd]]name] AS b, \"quoted\" AS c, 0x1F AS h, 1.5e3 AS f, $5.00 AS m FROM srv.db.dbo.t, db..u",
        "SELECT * FROM t WITH (NOLOCK, INDEX(ix)) WHERE a = 1 OPTION (RECOMPILE, MAXDOP 1)",
        "SELECT a FROM t FOR XML PATH('r'), ROOT('x'), TYPE",
        "SELECT a FROM t FOR JSON PATH, INCLUDE_NULL_VALUES",
        "SELECT STRING_AGG(n, ', ') WITHIN GROUP (ORDER BY n) FROM t",
        "SELECT * FROM t ORDER BY a OFFSET 5 ROWS FETCH NEXT 10 ROWS ONLY",
        "BEGIN TRY\n  SELECT 1/0;\nEND TRY\nBEGIN CATCH\n  SELECT ERROR_NUMBER() AS n, ERROR_MESSAGE() AS m;\n  THROW;\nEND CATCH",
        "IF @x = 1\nBEGIN\n  SELECT 1;\nEND\nELSE IF @x = 2\n  SELECT 2;\nELSE\nBEGIN\n  SELECT 3;\nEND",
        "WHILE @i < 3\nBEGIN\n  SET @i += 1;\n  IF @i = 2 CONTINUE;\n  IF @i = 3 BREAK;\nEND",
        "CREATE OR ALTER PROCEDURE dbo.p @a int = 1, @b nvarchar(10) OUTPUT AS\nBEGIN\n  SET NOCOUNT ON;\n  SELECT @a;\n  SELECT CASE WHEN @a > 1 THEN 'x' ELSE 'y' END;\nEND",
        "CREATE FUNCTION dbo.f (@a int) RETURNS TABLE AS RETURN (SELECT @a AS a)",
        "CREATE TRIGGER tr ON dbo.t AFTER INSERT, UPDATE AS BEGIN SET NOCOUNT ON; UPDATE t SET a = 1 FROM inserted i WHERE t.id = i.id; END",
        "EXEC('SELECT 1; SELECT ''x''')",
        "EXEC sp_executesql N'SELECT @a', N'@a int', @a = 5",
        "DECLARE c CURSOR FOR SELECT a FROM t;\nOPEN c;\nFETCH NEXT FROM c INTO @a;\nWHILE @@FETCH_STATUS = 0\nBEGIN\n  FETCH NEXT FROM c INTO @a;\nEND\nCLOSE c;\nDEALLOCATE c;",
        "BEGIN TRAN;\nUPDATE t SET a = 1;\nIF @@ERROR <> 0 ROLLBACK TRAN ELSE COMMIT TRAN;",
        "RAISERROR('x %d', 16, 1, 5) WITH NOWAIT; THROW 50000, 'x', 1;",
        "USE master;\nSELECT {fn NOW()}, {d '2020-01-01'}, {ts '2020-01-01 00:00:00'}",
        "SELECT * FROM t -- trailing comment without newline",
        "/* a /* nested */ still comment */ SELECT 1",
        "lbl:\nSELECT 1;\nGOTO lbl;",
        "SELECT CASE WHEN a = 1 THEN 'x' WHEN a = 2 THEN 'y' ELSE 'z' END AS c FROM t",
        "DECLARE @begin int = 1, @end int = 2, @case int = 3;\nBEGIN\n  SELECT @begin, @end, @case;\nEND",
        "SELECT TRY_CAST(a AS int), TRY_CONVERT(date, b, 23), IIF(a > 1, 'x', 'y'), CHOOSE(2, 'a', 'b'), COALESCE(a, b), NULLIF(a, 0) FROM t",
        "SELECT * FROM sys.objects WHERE type IN ('U', 'V') AND name LIKE '%[_]x' ESCAPE '\\'",
        "ALTER TABLE t ADD CONSTRAINT pk PRIMARY KEY CLUSTERED (id) WITH (FILLFACTOR = 90)",
        "CREATE INDEX ix ON t (a) INCLUDE (b) WHERE a > 0 WITH (ONLINE = ON)",
    ];

    public static IEnumerable<object[]> Statements() => Corpus.Select(s => new object[] { s });

    // ---- formatter: tokens never change ----

    [Theory]
    [MemberData(nameof(Statements))]
    public void Formatter_KeepsEveryToken(string sql)
    {
        var options = SqlLexOptions.For(Ms);
        string[] Words(string text) => SqlLexer.Tokenize(text, options)
            .Select(t => text.Substring(t.Start, t.End - t.Start)).Select(w => w.ToUpperInvariant() == w || w.ToLowerInvariant() == w ? w.ToUpperInvariant() : w).ToArray();

        var formatted = SqlFormatter.Format(sql, Ms);

        Assert.Equal(Words(sql).Select(w => w.ToUpperInvariant()), Words(formatted).Select(w => w.ToUpperInvariant()));
    }

    [Fact]
    public void Formatter_LeavesVariablesAndStringsAlone()
    {
        var formatted = SqlFormatter.Format("select @end, @begin, @Case, 'select from' from t where a=@where", Ms);

        Assert.Contains("@end", formatted);
        Assert.Contains("@begin", formatted);
        Assert.Contains("@Case", formatted);
        Assert.Contains("@where", formatted);
        Assert.Contains("'select from'", formatted);
    }

    // ---- folding ----

    [Theory]
    [MemberData(nameof(Statements))]
    public void Folding_NestsAndStaysInside(string sql)
    {
        var folds = SqlFolding.Compute(sql, Ms);

        foreach (var f in folds)
            Assert.InRange(f.Start, 0, f.End);
        Assert.All(folds, f => Assert.True(f.End <= sql.Length));
        // Folds never cross: two ranges are disjoint or one holds the other.
        foreach (var a in folds)
            foreach (var b in folds)
                Assert.False(a.Start < b.Start && b.Start < a.End && a.End < b.End, $"{a} crosses {b}");
    }

    [Fact]
    public void Folding_VariablesNamedEndOrBegin_AreNotBlocks()
    {
        const string text = "BEGIN\n  DECLARE @end int = 1, @begin int = 2;\n  SELECT @end,\n    @begin;\nEND";

        var all = SqlFolding.Compute(text, Ms);
        var block = Assert.Single(all, f => f.Kind == SqlFoldKind.Block);

        Assert.Equal(text.LastIndexOf("END", StringComparison.Ordinal), block.End);
    }

    [Fact]
    public void Folding_IfBeginElse_StatementsNest()
    {
        const string text = "IF @x = 1\nBEGIN\n  SELECT 1;\n  SELECT 2;\nEND\nELSE\nBEGIN\n  SELECT 3;\n  SELECT 4;\nEND";

        var folds = SqlFolding.Compute(text, Ms);

        foreach (var a in folds)
            foreach (var b in folds)
                Assert.False(a.Start < b.Start && b.Start < a.End && a.End < b.End, $"{a} crosses {b}");
        Assert.Contains(folds, f => f.Kind == SqlFoldKind.Statement && f.End == text.LastIndexOf("END", StringComparison.Ordinal));
    }

    // ---- highlighting: strings and identifiers are exactly the lexer's quoted tokens ----

    [Theory]
    [MemberData(nameof(Statements))]
    public void Highlighter_QuotedTextIsColouredAsTheLexerReadsIt(string sql)
    {
        var colour = new SqlSyntax?[sql.Length];
        var highlighter = SqlHighlighter.For(Ms);
        var state = SqlLineState.Start;
        var offset = 0;
        foreach (var line in sql.Split('\n'))
        {
            var spans = new List<SqlSyntaxSpan>();
            state = highlighter.Highlight(line, state, spans);
            foreach (var s in spans)
                for (var k = s.Start; k < s.Start + s.Length; k++) colour[offset + k] = s.Kind;
            offset += line.Length + 1;
        }

        var tokens = SqlLexer.Tokenize(sql, SqlLexOptions.For(Ms));
        for (var n = 0; n < tokens.Count; n++)
        {
            var t = tokens[n];
            var quoted = t.Kind == SqlTokenKind.Quoted;
            // The N of N'text' is a word for the lexer and part of the string for the colouring.
            if (t.Kind == SqlTokenKind.Word && t.End - t.Start == 1 && n + 1 < tokens.Count && tokens[n + 1].Start == t.End
                && tokens[n + 1].Kind == SqlTokenKind.Quoted && sql[t.End] == '\'') continue;
            for (var k = t.Start; k < t.End; k++)
            {
                var isQuoteColour = colour[k] is SqlSyntax.String or SqlSyntax.Identifier;
                Assert.True(isQuoteColour == quoted, $"'{sql.Substring(t.Start, t.End - t.Start)}' char {k}: {colour[k]}");
            }
        }
    }

    // ---- parameters ----

    [Theory]
    [InlineData("SELECT * FROM t WHERE a = @a AND b IN (@b1, @b2) OPTION (MAXDOP @dop)", "@a,@b1,@b2,@dop")]
    [InlineData("DECLARE @a int = 1, @b int = @seed; SELECT @a, @b, @c", "@seed,@c")]
    [InlineData("DECLARE @a int = CASE WHEN @p = 1 THEN 1 ELSE 2 END, @b int = 3; SELECT @a, @b", "@p")]
    [InlineData("SELECT @@ROWCOUNT, @@IDENTITY, @@VERSION, $action", "")]
    [InlineData("EXEC sp_executesql N'SELECT @a', N'@a int', @a = @val", "@val")]
    [InlineData("EXEC dbo.p @x = @y, @z = 5 OUTPUT", "@y")]
    [InlineData("DECLARE c CURSOR FOR SELECT a FROM t WHERE b = @b; OPEN c; FETCH NEXT FROM c INTO @a", "@b,@a")]
    [InlineData("MERGE t USING (VALUES (@a, @b)) AS s (a, b) ON t.a = s.a WHEN MATCHED THEN UPDATE SET b = s.b;", "@a,@b")]
    [InlineData("SELECT * FROM t WHERE x = N'@notme' AND y = [@nor] -- @comment\n/* @block */", "")]
    [InlineData("SELECT * FROM OPENJSON(@json) WITH (a int '$.a') WHERE a > @min", "@json,@min")]
    [InlineData("IF @a = 1 SELECT 1 ELSE SELECT @b", "@a,@b")]
    public void SqlServerParameters(string sql, string expected) =>
        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), ScriptParameters.Find(sql, Ms).Select(p => p.Name).ToArray());
}
