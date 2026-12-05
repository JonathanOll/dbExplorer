using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlLexerTests
{
    private static List<string> Slices(string text) =>
        PartiQlLexer.Tokenize(text).Select(t => text[t.Start..t.End]).ToList();

    [Fact]
    public void String_WithSemicolon_IsOneToken()
    {
        var t = PartiQlLexer.Tokenize("SELECT 'a;b' FROM t;");
        Assert.Equal(new[] { PartiQlTokenKind.Word, PartiQlTokenKind.String, PartiQlTokenKind.Word, PartiQlTokenKind.Word, PartiQlTokenKind.Semicolon }, t.Select(x => x.Kind));
    }

    [Fact]
    public void LineCommentMarker_InsideString_IsNotAComment()
        => Assert.Equal(new[] { "SELECT", "'a -- b'", "FROM", "t" }, Slices("SELECT 'a -- b' FROM t"));

    [Fact]
    public void DoubledQuote_EscapesInsideString()
    {
        var t = PartiQlLexer.Tokenize("'it''s;'");
        var only = Assert.Single(t);
        Assert.Equal(0, only.Start);
        Assert.Equal(8, only.End);
        Assert.False(only.Unterminated);
    }

    [Fact]
    public void QuotedNames_NamedLikeKeywords_AreQuotedNames()
    {
        var t = PartiQlLexer.Tokenize("\"DELETE\" \"Order\".\"GSI-1\"");
        Assert.Equal(new[] { "\"DELETE\"", "\"Order\"", ".", "\"GSI-1\"" }, Slices("\"DELETE\" \"Order\".\"GSI-1\""));
        Assert.All(t.Where(x => x.Kind != PartiQlTokenKind.Other), x => Assert.Equal(PartiQlTokenKind.QuotedName, x.Kind));
    }

    [Fact]
    public void DoubledQuote_EscapesInsideQuotedName()
        => Assert.Equal(new[] { "\"a\"\"b\"" }, Slices("\"a\"\"b\""));

    [Fact]
    public void BlockCommentOpener_InsideQuotedName_IsNotAComment()
        => Assert.Equal(new[] { "\"a/*b\"", "SELECT" }, Slices("\"a/*b\" SELECT"));

    [Fact]
    public void BlockComment_HidesKeywords()
    {
        var r = PartiQlLexer.Lex("/* SELECT ; */ DELETE");
        Assert.Equal(new[] { "DELETE" }, r.Tokens.Select(x => "/* SELECT ; */ DELETE"[x.Start..x.End]));
        Assert.False(r.OpenComment);
    }

    [Fact]
    public void BlockComments_DoNotNest()
        => Assert.Equal(new[] { "x" }, Slices("/* a /* b */ x"));

    [Fact]
    public void LineComment_EndsAtCarriageReturnOnly()
        => Assert.Equal(new[] { "A", "B" }, Slices("A -- hidden\rB"));

    [Fact]
    public void LineComment_EndsAtNewline()
        => Assert.Equal(new[] { "A", "B" }, Slices("A -- hidden\nB"));

    [Fact]
    public void QuestionMark_InsideString_IsNotAParameter()
    {
        var t = PartiQlLexer.Tokenize("'?' ?");
        Assert.Equal(PartiQlTokenKind.String, t[0].Kind);
        Assert.Equal(PartiQlTokenKind.Parameter, t[1].Kind);
        Assert.Equal(2, t.Count);
    }

    [Fact]
    public void UnterminatedString_IsFlaggedAndRunsToEnd()
    {
        var t = Assert.Single(PartiQlLexer.Tokenize("SELECT 'abc; DROP").Skip(1));
        Assert.True(t.Unterminated);
        Assert.Equal(PartiQlTokenKind.String, t.Kind);
        Assert.Equal(17, t.End);
    }

    [Fact]
    public void UnterminatedQuotedName_IsFlagged()
    {
        var t = Assert.Single(PartiQlLexer.Tokenize("\"abc"));
        Assert.True(t.Unterminated);
        Assert.Equal(PartiQlTokenKind.QuotedName, t.Kind);
    }

    [Fact]
    public void UnterminatedBlockComment_IsReported()
    {
        var r = PartiQlLexer.Lex("SELECT /* x ; DELETE");
        Assert.True(r.OpenComment);
        Assert.Single(r.Tokens);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    [InlineData("-- a\n/* b */ -- c")]
    public void EmptyOrOnlyComments_GiveNoTokens(string text)
    {
        var r = PartiQlLexer.Lex(text);
        Assert.Empty(r.Tokens);
        Assert.False(r.OpenComment);
    }

    [Fact]
    public void NonAsciiWord_IsOneWord()
    {
        var t = PartiQlLexer.Tokenize("SELECT naïve_é FROM t");
        Assert.Equal("naïve_é", "SELECT naïve_é FROM t"[t[1].Start..t[1].End]);
        Assert.All(t, x => Assert.Equal(PartiQlTokenKind.Word, x.Kind));
    }

    [Fact]
    public void Operators_AreOneCharacterOthers()
        => Assert.Equal(new[] { "<", "<", "a", ">", ">", "=", "1", "2" }, Slices("<<a>>=12"));

    [Fact]
    public void Offsets_AreExact()
    {
        const string text = "SELECT * FROM \"T\" WHERE a = 'x' -- c\n AND b = ?;";
        var t = PartiQlLexer.Tokenize(text);
        Assert.Equal(new[] { "SELECT", "*", "FROM", "\"T\"", "WHERE", "a", "=", "'x'", "AND", "b", "=", "?", ";" }, t.Select(x => text[x.Start..x.End]));
    }
}
