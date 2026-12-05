using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlHighlighterTests
{
    private static (List<(string Text, SqlSyntax Kind)> Spans, SqlLineState End) Run(string line, SqlLineState state = default)
    {
        var spans = new List<SqlSyntaxSpan>();
        var end = PartiQlHighlighter.Instance.Highlight(line, state, spans);
        return (spans.Select(s => (line.Substring(s.Start, s.Length), s.Kind)).ToList(), end);
    }

    [Fact]
    public void Select_ColoursKeywordsStringsNumbers()
    {
        var (spans, end) = Run("SELECT * FROM \"t\" WHERE a = 'x' AND b > 12.5");
        Assert.Equal(SqlLineMode.Code, end.Mode);
        Assert.Contains(("SELECT", SqlSyntax.Keyword), spans);
        Assert.Contains(("\"t\"", SqlSyntax.Identifier), spans);
        Assert.Contains(("'x'", SqlSyntax.String), spans);
        Assert.Contains(("12.5", SqlSyntax.Number), spans);
        Assert.Contains(("=", SqlSyntax.Operator), spans);
        Assert.Contains(("AND", SqlSyntax.Keyword), spans);
    }

    [Fact]
    public void Keywords_AreCaseInsensitive() =>
        Assert.Contains(("sElEcT", SqlSyntax.Keyword), Run("sElEcT").Spans);

    [Fact]
    public void String_HoldingDashes_IsNotAComment()
    {
        var (spans, _) = Run("a = 'x -- y'");
        Assert.Contains(("'x -- y'", SqlSyntax.String), spans);
        Assert.DoesNotContain(spans, s => s.Kind == SqlSyntax.Comment);
    }

    [Fact]
    public void QuotedName_WithDoubledQuote_StaysOneIdentifier()
    {
        var (spans, end) = Run("\"a\"\"b\" x");
        Assert.Equal(SqlLineMode.Code, end.Mode);
        Assert.Equal(("\"a\"\"b\"", SqlSyntax.Identifier), Assert.Single(spans));
    }

    [Fact]
    public void KeywordNamedWord_InsideQuotes_IsIdentifier()
    {
        var (spans, _) = Run("FROM \"DELETE\"");
        Assert.Contains(("\"DELETE\"", SqlSyntax.Identifier), spans);
        Assert.DoesNotContain(("DELETE", SqlSyntax.Keyword), spans);
    }

    [Fact]
    public void BlockComment_AcrossThreeLines_ThenCode()
    {
        var (s1, st1) = Run("/* one");
        Assert.Equal(("/* one", SqlSyntax.Comment), Assert.Single(s1));
        Assert.Equal(SqlLineMode.BlockComment, st1.Mode);
        var (s2, st2) = Run("SELECT in comment", st1);
        Assert.Equal(("SELECT in comment", SqlSyntax.Comment), Assert.Single(s2));
        Assert.Equal(SqlLineMode.BlockComment, st2.Mode);
        var (s3, st3) = Run("end */ SELECT", st2);
        Assert.Equal(SqlLineMode.Code, st3.Mode);
        Assert.Contains(("end */", SqlSyntax.Comment), s3);
        Assert.Contains(("SELECT", SqlSyntax.Keyword), s3);
    }

    [Fact]
    public void OpenString_CarriesOverLineBreak()
    {
        var (_, st) = Run("a = 'abc");
        Assert.Equal(SqlLineMode.String, st.Mode);
        var (spans, end) = Run("def'' ghi' FROM", st);
        Assert.Equal(SqlLineMode.Code, end.Mode);
        Assert.Contains(("def'' ghi'", SqlSyntax.String), spans);
        Assert.Contains(("FROM", SqlSyntax.Keyword), spans);
    }

    [Fact]
    public void OpenQuotedName_CarriesOverLineBreak()
    {
        var (_, st) = Run("FROM \"my");
        Assert.Equal(SqlLineMode.QuotedIdentifier, st.Mode);
        var (spans, end) = Run("table\" WHERE", st);
        Assert.Equal(SqlLineMode.Code, end.Mode);
        Assert.Contains(("table\"", SqlSyntax.Identifier), spans);
    }

    [Fact]
    public void LineComment_ColoursToEndOfLine()
    {
        var (spans, end) = Run("SELECT -- all of 'it'");
        Assert.Equal(SqlLineMode.Code, end.Mode);
        Assert.Contains(("-- all of 'it'", SqlSyntax.Comment), spans);
    }

    [Fact]
    public void QuestionMark_IsVariable() =>
        Assert.Contains(("?", SqlSyntax.Variable), Run("a = ?").Spans);

    [Fact]
    public void Function_NeedsParenthesis()
    {
        Assert.Contains(("begins_with", SqlSyntax.Function), Run("begins_with(a, 'x')").Spans);
        Assert.DoesNotContain(Run("begins_with = 1").Spans, s => s.Kind == SqlSyntax.Function);
    }

    [Fact]
    public void WriteWords_StillColour() =>
        Assert.Contains(("UPDATE", SqlSyntax.Keyword), Run("UPDATE t SET a = 1").Spans);

    [Fact]
    public void EmptyLine_NoSpans_KeepsOpenState()
    {
        Assert.Empty(Run("").Spans);
        var open = new SqlLineState(SqlLineMode.BlockComment, Depth: 1);
        Assert.Equal(open, Run("", open).End);
    }

    [Fact]
    public void Vocabulary_ListsKeywordsAndFunctions()
    {
        Assert.Contains("SELECT", PartiQlVocabulary.Keywords);
        Assert.Contains("begins_with", PartiQlVocabulary.Functions);
    }
}
