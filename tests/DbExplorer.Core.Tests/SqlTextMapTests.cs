using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>Brackets and occurrences around the caret, from the lexer: strings and comments never count.</summary>
public class SqlTextMapTests
{
    [Fact]
    public void MatchingBracket_FromEitherSide_AndNested()
    {
        const string text = "select count(*) from (select 1) x";
        var map = SqlTextMap.Build(text, DbKind.Postgres);
        Assert.Equal((12, 14), map.MatchingBracket(12));   // before "("
        Assert.Equal((12, 14), map.MatchingBracket(15));   // after ")"
        Assert.Equal((21, 30), map.MatchingBracket(21));
        Assert.Null(map.MatchingBracket(3));
    }

    [Fact]
    public void MatchingBracket_SkipsStringsAndComments()
    {
        const string text = "select ( ')' /* ) */ ) -- )";
        var map = SqlTextMap.Build(text, DbKind.Postgres);
        Assert.Equal((7, 21), map.MatchingBracket(7));
        Assert.Null(map.MatchingBracket(10));   // inside the string
    }

    [Fact]
    public void MatchingBracket_Unbalanced_IsNull()
    {
        Assert.Null(SqlTextMap.Build("select (1", DbKind.Sqlite).MatchingBracket(7));
    }

    [Fact]
    public void Occurrences_OfAnIdentifier_IgnoreCase_AndSkipStringsAndComments()
    {
        const string text = "select o.id from orders o where O.id = 1 -- o\n and 'o' = o.name";
        var spans = SqlTextMap.Build(text, DbKind.Postgres).Occurrences(7);
        Assert.Equal(4, spans.Count);   // o.id, orders o, O.id, o.name
        Assert.All(spans, s => Assert.Equal("o", text[s.Start..s.End], ignoreCase: true));
    }

    [Fact]
    public void Occurrences_KeywordsAndSingleUse_GiveNothing()
    {
        var map = SqlTextMap.Build("select a from t; select b from t", DbKind.Postgres);
        Assert.Empty(map.Occurrences(1));    // SELECT is a keyword
        Assert.Empty(map.Occurrences(7));    // "a" is there once
        Assert.Equal(2, map.Occurrences(14).Count);   // t
    }

    [Fact]
    public void Occurrences_AVariableIsNotTheColumnOfTheSameName()
    {
        const string text = "declare @id int; select id from t where id = @id";
        var map = SqlTextMap.Build(text, DbKind.SqlServer);
        var variable = map.Occurrences(text.IndexOf("@id", StringComparison.Ordinal) + 1);
        Assert.Equal(["@id", "@id"], variable.Select(s => text[s.Start..s.End]));
        var column = map.Occurrences(text.IndexOf(" id", StringComparison.Ordinal) + 1);
        Assert.Equal(["id", "id"], column.Select(s => text[s.Start..s.End]));
    }

    [Fact]
    public void Occurrences_OverTheCap_GiveNothing()
    {
        var text = string.Join(" + ", Enumerable.Repeat("x", 300));
        Assert.Empty(SqlTextMap.Build(text, DbKind.Sqlite).Occurrences(0, max: 200));
        Assert.Equal(300, SqlTextMap.Build(text, DbKind.Sqlite).Occurrences(0, max: 300).Count);
    }
}
