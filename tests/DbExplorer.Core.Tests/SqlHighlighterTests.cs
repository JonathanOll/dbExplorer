using System.Diagnostics;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class SqlHighlighterTests
{
    // "Kind:text" for each span of every line, the state carried from line to line.
    private static List<string> Spans(DbKind kind, string text)
    {
        var h = SqlHighlighter.For(kind);
        var state = SqlLineState.Start;
        var spans = new List<SqlSyntaxSpan>();
        var all = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            spans.Clear();
            state = h.Highlight(line, state, spans);
            all.AddRange(spans.Select(s => $"{s.Kind}:{line.Substring(s.Start, s.Length)}"));
        }
        return all;
    }

    private static SqlSyntax? KindOf(DbKind kind, string text, string word) =>
        Spans(kind, text).Where(s => s.EndsWith(":" + word, StringComparison.Ordinal))
            .Select(s => (SqlSyntax?)Enum.Parse<SqlSyntax>(s[..s.IndexOf(':')])).FirstOrDefault();

    [Theory]
    [InlineData(DbKind.Postgres)]
    [InlineData(DbKind.SqlServer)]
    [InlineData(DbKind.Sqlite)]
    [InlineData(DbKind.MySql)]
    public void Select_ColoursKeywordsFunctionsNumbersAndStrings(DbKind kind)
    {
        var spans = Spans(kind, "SELECT count(*), round(price, 2) FROM orders WHERE note = 'x' AND qty >= 10");
        Assert.Equal(
        [
            "Keyword:SELECT", "Function:count", "Operator:*", "Function:round", "Number:2", "Keyword:FROM", "Keyword:WHERE",
            "Operator:=", "String:'x'", "Keyword:AND", "Operator:>=", "Number:10",
        ], spans);
    }

    [Fact]
    public void Postgres_PublicIsAName_IntegerIsAType()
    {
        var spans = Spans(DbKind.Postgres, "CREATE TABLE public.t (id integer, v varchar(20), c text)");
        Assert.Equal(["Keyword:CREATE", "Keyword:TABLE", "Type:integer", "Type:varchar", "Number:20", "Type:text"], spans);
    }

    [Fact]
    public void Postgres_FunctionBody_IsSql_AcrossLines()
    {
        var text = "CREATE FUNCTION f() RETURNS int AS $body$\nDECLARE n int := 0;\nBEGIN\n  IF n > 1 THEN RAISE NOTICE 'a;$$'; END IF; -- c\n  RETURN QUERY SELECT count(*) FROM t;\nEND\n$body$ LANGUAGE plpgsql;";
        Assert.Equal(
        [
            "Keyword:CREATE", "Keyword:FUNCTION", "Keyword:RETURNS", "Type:int", "Keyword:AS", "Operator:$body$",
            "Keyword:DECLARE", "Type:int", "Operator::=", "Number:0",
            "Keyword:BEGIN",
            "Keyword:IF", "Operator:>", "Number:1", "Keyword:THEN", "Keyword:RAISE", "Keyword:NOTICE", "String:'a;$$'", "Keyword:END",
            "Keyword:IF", "Comment:-- c",
            "Keyword:RETURN", "Keyword:QUERY", "Keyword:SELECT", "Function:count", "Operator:*", "Keyword:FROM",
            "Keyword:END",
            "Operator:$body$", "Keyword:LANGUAGE", "Keyword:plpgsql",
        ], Spans(DbKind.Postgres, text));
    }

    [Fact]
    public void Postgres_DoBody_OnOneLine_IsSql_AndAsOnThePreviousLineCounts()
    {
        Assert.Equal(["Keyword:DO", "Operator:$$", "Keyword:BEGIN", "Keyword:PERFORM", "Number:1", "Keyword:END", "Operator:$$"],
            Spans(DbKind.Postgres, "DO $$ BEGIN PERFORM 1; END $$;"));
        Assert.Equal(["Keyword:AS", "Operator:$$", "Keyword:SELECT", "Number:1", "Operator:$$"], Spans(DbKind.Postgres, "AS\n$$ SELECT 1 $$"));
    }

    [Fact]
    public void Postgres_BodyEndsAtItsTag_EvenInsideAQuoteOfTheBody()
    {
        Assert.Equal(["Keyword:AS", "Operator:$$", "String:'a", "Operator:$$", "Keyword:LANGUAGE"], Spans(DbKind.Postgres, "AS $$ 'a$$ LANGUAGE sql"));
    }

    [Fact]
    public void Postgres_DollarQuote_AsALiteral_OrInAnotherLanguage_StaysAString()
    {
        Assert.Equal(["Keyword:SELECT", "String:$$text$$", "Keyword:AS"], Spans(DbKind.Postgres, "SELECT $$text$$ AS x"));
        var python = Spans(DbKind.Postgres, "CREATE FUNCTION f() RETURNS int LANGUAGE plpython3u AS $$\nreturn 1\n$$;");
        Assert.Contains("String:return 1", python);
        // A dollar quote inside a body is a string of that body.
        Assert.Contains("String:$q$x$q$", Spans(DbKind.Postgres, "DO $$ BEGIN EXECUTE $q$x$q$; END $$"));
        Assert.Contains("Keyword:LANGUAGE", Spans(DbKind.Postgres, "SELECT ';' ; CREATE FUNCTION g() RETURNS int LANGUAGE sql AS $$ SELECT 1 $$"));
    }

    [Fact]
    public void Postgres_LanguageNamedAfterTheBody_ComesFromTheCaller()
    {
        var h = SqlHighlighter.For(DbKind.Postgres);
        var spans = new List<SqlSyntaxSpan>();
        string? seenTag = null;
        var state = h.Highlight("CREATE FUNCTION f() RETURNS int AS $f$", SqlLineState.Start, spans, (_, tag) => { seenTag = tag; return "plpython3u"; });
        Assert.Equal("$f$", seenTag);
        Assert.Equal(new SqlLineState(SqlLineMode.DollarQuote, Tag: "$f$"), state);

        state = h.Highlight("CREATE FUNCTION f() RETURNS int AS $f$", SqlLineState.Start, spans, (_, _) => "plpgsql");
        Assert.Equal("$f$", state.Body);
        Assert.Equal(SqlLineMode.Code, state.Mode);
    }

    [Fact]
    public void Postgres_BodyState_CarriesTheInnerState()
    {
        var h = SqlHighlighter.For(DbKind.Postgres);
        var state = h.Highlight("AS $$ SELECT 'open", SqlLineState.Start, null);
        Assert.Equal(new SqlLineState(SqlLineMode.String, '\'', Body: "$$"), state);
        state = h.Highlight("still' /* c", state, null);
        Assert.Equal(new SqlLineState(SqlLineMode.BlockComment, Depth: 1, Body: "$$"), state);
        state = h.Highlight("*/ $$ LANGUAGE", state, null);
        Assert.Equal(new SqlLineState(SqlLineMode.Code, Context: new SqlBodyContext(AfterLanguage: true)), state);
    }

    [Fact]
    public void Postgres_DollarQuote_OnOneLine_AndParameters_AndCasts()
    {
        var spans = Spans(DbKind.Postgres, "SELECT $$it's$$, $1::int, x FROM t WHERE a = :name");
        Assert.Equal(["Keyword:SELECT", "String:$$it's$$", "Variable:$1", "Operator:::", "Type:int", "Keyword:FROM", "Keyword:WHERE",
            "Operator:=", "Variable::name"], spans);
    }

    [Fact]
    public void Postgres_EString_ReadsBackslashEscapes()
    {
        Assert.Equal(["String:E'a\\'b'", "Keyword:AS", "Identifier:\"Quoted\""], Spans(DbKind.Postgres, "E'a\\'b' AS \"Quoted\""));
    }

    [Fact]
    public void SqlServer_NString_BracketIdentifiers_Variables_TempTables()
    {
        var spans = Spans(DbKind.SqlServer, "DECLARE @n nvarchar(10) = N'é'; SELECT [my col], @@ROWCOUNT FROM #tmp");
        Assert.Equal(["Keyword:DECLARE", "Variable:@n", "Type:nvarchar", "Number:10", "Operator:=", "String:N'é'", "Keyword:SELECT",
            "Identifier:[my col]", "Variable:@@ROWCOUNT", "Keyword:FROM"], spans);
    }

    [Fact]
    public void SqlServer_NestedBlockComment_SpansLines()
    {
        var spans = Spans(DbKind.SqlServer, "/* a /* b */\nstill */ SELECT 1");
        Assert.Equal(["Comment:/* a /* b */", "Comment:still */", "Keyword:SELECT", "Number:1"], spans);
    }

    [Fact]
    public void Sqlite_BlockComment_IsNotNested()
    {
        Assert.Equal(["Comment:/* a /* b */", "Keyword:SELECT"], Spans(DbKind.Sqlite, "/* a /* b */ SELECT"));
    }

    [Fact]
    public void Sqlite_Parameters_Backticks_Brackets()
    {
        var spans = Spans(DbKind.Sqlite, "SELECT `a`, [b] FROM t WHERE x = ?1 OR y = :y OR z = @z OR w = $w OR v = ?");
        Assert.Equal(["Keyword:SELECT", "Identifier:`a`", "Identifier:[b]", "Keyword:FROM", "Keyword:WHERE", "Operator:=", "Variable:?1",
            "Keyword:OR", "Operator:=", "Variable::y", "Keyword:OR", "Operator:=", "Variable:@z", "Keyword:OR", "Operator:=", "Variable:$w",
            "Keyword:OR", "Operator:=", "Variable:?"], spans);
    }

    [Fact]
    public void MySql_DoubleQuotesAreStrings_HashIsAComment_DashDashNeedsABlank()
    {
        Assert.Equal(["String:\"a\\\"b\"", "Comment:# note"], Spans(DbKind.MySql, "\"a\\\"b\" # note"));
        Assert.Equal(["Number:1", "Operator:--", "Number:1"], Spans(DbKind.MySql, "1--1"));
        Assert.Equal(["Number:1", "Comment:-- x"], Spans(DbKind.MySql, "1 -- x"));
        Assert.Equal(["Variable:@v", "Operator::=", "Number:1"], Spans(DbKind.MySql, "@v := 1"));
    }

    [Theory]
    [InlineData("1.5e3")]
    [InlineData(".5")]
    [InlineData("42")]
    [InlineData("1E-7")]
    [InlineData("0x1F")]
    [InlineData("3.")]
    public void Numbers_AreOneSpan(string number)
    {
        Assert.Equal([$"Number:{number}"], Spans(DbKind.SqlServer, number));
    }

    [Fact]
    public void Numbers_InsideNames_AreNot()
    {
        Assert.Empty(Spans(DbKind.Postgres, "t1.col2"));
        Assert.Equal(["Number:1_000"], Spans(DbKind.Postgres, "1_000"));
    }

    [Fact]
    public void QualifiedNames_AreNames_EvenWhenTheyLookLikeKeywords()
    {
        Assert.Null(KindOf(DbKind.Postgres, "SELECT o.date, o.count FROM o", "date"));
        Assert.Null(KindOf(DbKind.Postgres, "SELECT o.count FROM o", "count"));
    }

    [Fact]
    public void FunctionNames_WithoutParenthesis_AreNames()
    {
        Assert.Null(KindOf(DbKind.Postgres, "SELECT count FROM t", "count"));
        Assert.Equal(SqlSyntax.Keyword, KindOf(DbKind.Postgres, "SELECT * FROM a LEFT JOIN b", "LEFT"));
        Assert.Equal(SqlSyntax.Function, KindOf(DbKind.Postgres, "SELECT left (x, 2)", "left"));
    }

    [Fact]
    public void EngineWords_StayInTheirEngine()
    {
        Assert.Equal(SqlSyntax.Keyword, KindOf(DbKind.SqlServer, "SELECT TOP 5 x", "TOP"));
        Assert.Null(KindOf(DbKind.Postgres, "SELECT TOP 5 x", "TOP"));
        Assert.Equal(SqlSyntax.Keyword, KindOf(DbKind.Postgres, "SELECT 1 LIMIT 5", "LIMIT"));
        Assert.Null(KindOf(DbKind.SqlServer, "SELECT 1 LIMIT 5", "LIMIT"));
    }

    [Fact]
    public void State_ExposesWhatIsLeftOpen()
    {
        var h = SqlHighlighter.For(DbKind.Postgres);
        Assert.Equal(SqlLineMode.BlockComment, h.Highlight("/* a /* b */", SqlLineState.Start, null).Mode);
        Assert.Equal(new SqlLineState(SqlLineMode.BlockComment, Depth: 2), h.Highlight("/* a /* b", SqlLineState.Start, null));
        Assert.Equal(new SqlLineState(SqlLineMode.String, '\'', Escapes: true), h.Highlight("SELECT E'abc", SqlLineState.Start, null));
        Assert.Equal(new SqlLineState(SqlLineMode.DollarQuote, Tag: "$f$"), h.Highlight("SELECT $f$ BEGIN", SqlLineState.Start, null));
        Assert.Equal(new SqlLineState(SqlLineMode.QuotedIdentifier, '"'), h.Highlight("SELECT \"a", SqlLineState.Start, null));
        Assert.Equal(SqlLineState.Start, h.Highlight("SELECT 1 -- /* not a comment start", SqlLineState.Start, null));
    }

    [Fact]
    public void MultiLineString_ColoursEveryLine()
    {
        Assert.Equal(["Keyword:SELECT", "String:'a", "String:b'", "Keyword:AS"], Spans(DbKind.Sqlite, "SELECT 'a\nb' AS"));
    }

    [Fact]
    public void TenThousandLines_HighlightFast()
    {
        var lines = Enumerable.Range(0, 10_000)
            .Select(i => $"SELECT o.id, count(*) AS n, sum(o.total * 1.5e3) FROM orders o WHERE o.note = 'line {i}' -- c").ToArray();
        var h = SqlHighlighter.For(DbKind.Postgres);
        var spans = new List<SqlSyntaxSpan>();
        foreach (var line in lines.Take(200)) h.Highlight(line, SqlLineState.Start, spans);   // warm-up
        var sw = Stopwatch.StartNew();
        var state = SqlLineState.Start;
        foreach (var line in lines)
        {
            spans.Clear();
            state = h.Highlight(line, state, spans);
        }
        sw.Stop();
        // About 10 ms on a laptop; the bound only catches an accidental quadratic.
        Assert.True(sw.ElapsedMilliseconds < 1000, $"10k lines took {sw.ElapsedMilliseconds} ms");
    }
}
