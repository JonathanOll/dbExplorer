using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlSplitterTests
{
    private static List<string> Texts(string s) => PartiQlSplitter.Split(s).Select(x => x.Text).ToList();

    [Fact] public void TwoStatements_OnSemicolon() => Assert.Equal(new[] { "SELECT 1", "SELECT 2" }, Texts("SELECT 1; SELECT 2;"));
    [Fact] public void TwoStatements_OnBlankLine() => Assert.Equal(new[] { "SELECT 1", "SELECT 2" }, Texts("SELECT 1\n\nSELECT 2"));
    [Fact] public void BlankLine_InString_DoesNotSplit() => Assert.Single(Texts("SELECT 'a\n\nb' FROM t"));
    [Fact] public void BlankLine_InBlockComment_DoesNotSplit() => Assert.Single(Texts("SELECT /* a\n\nb */ x FROM t"));
    [Fact] public void BlankLine_InBrackets_DoesNotSplit() => Assert.Single(Texts("INSERT INTO t VALUE [1,\n\n2]"));
    [Fact] public void BlankLine_InQuotedName_DoesNotSplit() => Assert.Single(Texts("SELECT * FROM \"a\n\nb\""));

    [Fact]
    public void Semicolon_InStringNameComment_DoesNotSplit()
    {
        Assert.Single(Texts("SELECT 'a;b' FROM t"));
        Assert.Single(Texts("SELECT * FROM \"a;b\""));
        Assert.Single(Texts("SELECT x -- a;b\nFROM t"));
        Assert.Single(Texts("SELECT x /* ; */ FROM t"));
    }

    [Fact] public void WindowsLineEndings() => Assert.Equal(new[] { "SELECT 1", "SELECT 2" }, Texts("SELECT 1\r\n\r\nSELECT 2"));
    [Fact] public void BlankLine_OfSpacesAndTabs() => Assert.Equal(2, Texts("SELECT 1\n \t \nSELECT 2").Count);
    [Fact] public void TrailingDoubleSemicolon_NoEmptyStatement() => Assert.Equal(new[] { "SELECT 1" }, Texts("SELECT 1;;"));

    [Fact]
    public void CommentOnly_GivesNone()
    {
        Assert.Empty(Texts("-- hi\n/* x */"));
        Assert.Empty(Texts(""));
    }

    [Fact]
    public void LeadingComment_BelongsToStatement_TrailingDoesNot()
        => Assert.Equal(new[] { "-- c\nSELECT 1" }, Texts("-- c\nSELECT 1; -- trailing"));

    [Fact] public void Unterminated_String_SwallowsRest() => Assert.Single(Texts("SELECT 'abc;\n\nSELECT 2"));

    [Fact]
    public void Offsets_MapBackToText()
    {
        const string text = "  SELECT 1;\n\n  SELECT 2  ";
        foreach (var s in PartiQlSplitter.Split(text)) Assert.Equal(s.Text, text[s.Start..s.End]);
    }

    [Theory]
    [InlineData(0, "SELECT 1")]
    [InlineData(3, "SELECT 1")]
    [InlineData(8, "SELECT 1")]   // end
    [InlineData(9, "SELECT 1")]   // on the separator
    [InlineData(10, "SELECT 1")]  // blank gap
    [InlineData(11, "SELECT 2")]
    [InlineData(15, "SELECT 2")]
    public void StatementAtCaret(int offset, string expected)
        => Assert.Equal(expected, PartiQlSplitter.StatementAtCaret("SELECT 1;\n\nSELECT 2", offset)!.Text);

    [Fact] public void StatementAtCaret_NoStatement_Null() => Assert.Null(PartiQlSplitter.StatementAtCaret("-- x", 2));
}
