using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlCompletionTests
{
    private sealed class Schema(string[] tables, Dictionary<string, string[]>? indexes = null, Dictionary<string, string[]>? keys = null) : IPartiQlSchema
    {
        public IReadOnlyList<string> Tables => tables;
        public IReadOnlyList<string>? IndexesOf(string table) => indexes?.GetValueOrDefault(table);
        public IReadOnlyList<string>? KeyAttributesOf(string table, string? index) => keys?.GetValueOrDefault(index is null ? table : table + "." + index);
    }

    private static IReadOnlyList<CompletionItem> At(string textWithBar, IPartiQlSchema? schema, int max = 200)
    {
        var caret = textWithBar.IndexOf('|');
        return PartiQlCompletion.Complete(textWithBar.Remove(caret, 1), caret, schema, max);
    }

    private static readonly Schema Orders = new(["Orders", "Users", "my.table-1"],
        new() { ["Orders"] = ["GSI-1"] }, new() { ["Orders"] = ["pk", "sk"], ["Orders.GSI-1"] = ["gpk"] });

    [Fact]
    public void AfterFrom_ListsTablesQuoted()
    {
        var r = At("SELECT * FROM |", Orders);
        Assert.Equal(["\"Orders\"", "\"Users\"", "\"my.table-1\""], r.Select(i => i.Text));
        Assert.All(r, i => Assert.Equal(CompletionKind.Table, i.Kind));
    }

    [Fact]
    public void QuotedPrefix_ReplacesTheTypedQuote()
    {
        var item = Assert.Single(At("SELECT * FROM \"Or|", Orders));
        Assert.Equal("\"Orders\"", item.Text);
        Assert.Equal(14, item.ReplaceStart);
        Assert.Equal(3, item.ReplaceLength);
    }

    [Fact]
    public void AutoClosedQuote_IsReplacedToo()
    {
        var item = Assert.Single(At("SELECT * FROM \"Or|\"", Orders));
        Assert.Equal(4, item.ReplaceLength);
    }

    [Fact]
    public void UnquotedPrefix_CompletesQuoted_CaseInsensitive()
    {
        var item = Assert.Single(At("SELECT * FROM us|", Orders));
        Assert.Equal("\"Users\"", item.Text);
        Assert.Equal(2, item.ReplaceLength);
    }

    [Fact]
    public void TableNameWithDotAndDash_IsOffered()
    {
        var item = Assert.Single(At("SELECT * FROM \"my.|", Orders));
        Assert.Equal("\"my.table-1\"", item.Text);
    }

    [Fact]
    public void AfterTableDot_ListsIndexes()
    {
        var r = At("SELECT * FROM \"Orders\".|", Orders);
        Assert.Equal(["\"GSI-1\""], r.Select(i => i.Text));
    }

    [Fact]
    public void KeyAttributes_OnlyWhenCached()
    {
        var known = At("SELECT * FROM \"Orders\" WHERE |", Orders);
        Assert.Contains(known, i => i.Text == "\"pk\"" && i.Kind == CompletionKind.Column);
        Assert.Contains(known, i => i.Text == "begins_with");
        var unknown = At("SELECT * FROM \"Users\" WHERE |", Orders);
        Assert.DoesNotContain(unknown, i => i.Kind == CompletionKind.Column);
        Assert.Contains(unknown, i => i.Kind == CompletionKind.Keyword);
    }

    [Fact]
    public void KeyAttributes_BeforeFromClause_AndOnIndex()
    {
        Assert.Contains(At("SELECT | FROM \"Orders\"", Orders), i => i.Text == "\"sk\"");
        var idx = At("SELECT * FROM \"Orders\".\"GSI-1\" WHERE |", Orders);
        Assert.Contains(idx, i => i.Text == "\"gpk\"");
        Assert.DoesNotContain(idx, i => i.Text == "\"pk\"");
    }

    [Fact]
    public void InsideStringOrComment_ReturnsNothing()
    {
        Assert.Empty(At("SELECT * FROM \"Orders\" WHERE pk = 'ab|", Orders));
        Assert.Empty(At("SELECT * FROM -- note |", Orders));
        Assert.Empty(At("SELECT /* x |", Orders));
    }

    [Fact]
    public void SecondStatement_IgnoresFirstFrom()
    {
        var r = At("SELECT * FROM \"Orders\";\n\nSELECT | ", Orders);
        Assert.DoesNotContain(r, i => i.Kind == CompletionKind.Column);
        var r2 = At("SELECT * FROM \"Orders\";\nSELECT * FROM \"Users\" WHERE |", Orders);
        Assert.DoesNotContain(r2, i => i.Kind == CompletionKind.Column);
    }

    [Fact]
    public void Max_CapsTheList() => Assert.Single(At("SELECT * FROM |", Orders, 1));

    [Fact]
    public void KeywordFallback_AndPrefix()
    {
        Assert.Equal("WHERE", Assert.Single(At("SELECT * FROM \"Orders\" wh|", Orders)).Text);
        Assert.Contains(At("|", Orders), i => i.Text == "SELECT");
    }

    [Fact]
    public void UnterminatedQuoteElsewhere_OffersNothing() =>
        Assert.Empty(At("SELECT * FROM \"Orders\" \"x|", Orders));

    [Fact]
    public void NullSchema_DoesNotThrow()
    {
        Assert.Empty(At("SELECT * FROM |", null));
        Assert.NotEmpty(At("SELECT |", null));
    }
}
