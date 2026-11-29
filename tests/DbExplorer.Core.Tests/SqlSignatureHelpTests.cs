using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class SqlSignatureHelpTests
{
    private static SqlSignatureHelp.Call? CallAt(string sqlWithCaret, DbKind kind = DbKind.Postgres)
    {
        var caret = sqlWithCaret.IndexOf('|');
        return SqlSignatureHelp.CallAt(sqlWithCaret.Remove(caret, 1), caret, kind);
    }

    private static SignatureHint? At(string sqlWithCaret, ICompletionSchema? schema = null, DbKind kind = DbKind.Postgres)
    {
        var caret = sqlWithCaret.IndexOf('|');
        return SqlSignatureHelp.At(sqlWithCaret.Remove(caret, 1), caret, schema, kind);
    }

    [Theory]
    [InlineData("SELECT round(|", "round", 0)]
    [InlineData("SELECT round(total, |", "round", 1)]
    [InlineData("SELECT round(abs(x), |", "round", 1)]          // a closed inner call does not count
    [InlineData("SELECT round(abs(x, |", "abs", 1)]             // the innermost open call wins
    [InlineData("SELECT round((a + b) * 2, |", "round", 1)]     // grouping parentheses are not calls
    [InlineData("SELECT round((a, |", "round", 0)]              // a comma inside a grouping belongs to it
    [InlineData("SELECT concat('a, b', |", "concat", 1)]        // a comma in a string is text
    [InlineData("SELECT concat('a, b|", "concat", 0)]           // the caret inside a string argument
    [InlineData("SELECT concat(\"a,b\", |", "concat", 1)]       // a quoted name
    [InlineData("SELECT coalesce(a, /* , , */ |", "coalesce", 1)] // commas in a comment
    [InlineData("SELECT round (x, |", "round", 1)]              // a space before the parenthesis
    public void ArgumentIndex(string sql, string name, int argument)
    {
        var call = CallAt(sql);
        Assert.NotNull(call);
        Assert.Equal(name, call.Name);
        Assert.Equal(argument, call.Argument);
    }

    [Theory]
    [InlineData("SELECT round(x) |")]               // closed
    [InlineData("SELECT |")]
    [InlineData("SELECT * FROM t WHERE id IN (1, |")] // IN (...) is no call
    [InlineData("INSERT INTO t VALUES (1, |")]
    [InlineData("SELECT round(x, -- note |")]          // in a line comment
    public void NoCall(string sql) => Assert.Null(CallAt(sql));

    [Fact]
    public void QualifiedCall_KeepsItsSchema()
    {
        var call = CallAt("SELECT sales.margin(1, |");
        Assert.Equal(("sales", "margin", 1), (call!.Schema, call.Name, call.Argument));
    }

    [Fact]
    public void OnlyTheCurrentStatementCounts()
    {
        Assert.Null(CallAt("SELECT round(x,\n\nSELECT |"));
    }

    [Fact]
    public void BuiltIn_ShowsItsNoteWithTheCurrentArgument()
    {
        var hint = At("SELECT round(total, |");
        Assert.NotNull(hint);
        Assert.Equal("ROUND(", hint.Head);
        Assert.Equal(["number", "digits"], hint.Parameters);
        Assert.Equal(1, hint.Current);
        Assert.StartsWith(")", hint.Tail);
        Assert.Equal("Rounds to the given number of decimals.", hint.Summary);
    }

    [Fact]
    public void UserRoutine_ShowsItsDeclaredParametersAndResult()
    {
        var schema = new TableListSchema([], null,
        [
            new RoutineInfo(new TableRef("public", "tax"), RoutineKind.Function, Parameters: "amount numeric(10, 2), rate numeric",
                ReturnType: "numeric"),
        ]);

        var hint = At("SELECT tax(1, |", schema);

        Assert.NotNull(hint);
        Assert.Equal("tax(", hint.Head);
        Assert.Equal(["amount numeric(10, 2)", "rate numeric"], hint.Parameters);   // the type's comma does not split
        Assert.Equal(") → numeric", hint.Tail);
        Assert.Equal(1, hint.Current);
    }

    [Fact]
    public void UnknownFunction_ShowsNothing()
    {
        Assert.Null(At("SELECT nope(|"));
    }

    [Fact]
    public void Split_KeepsNestedCommas_AndEmptyListIsEmpty()
    {
        Assert.Empty(SqlSignatureHelp.Split(""));
        Assert.Equal(["a", "b numeric(5, 1)", "c"], SqlSignatureHelp.Split("a, b numeric(5, 1), c"));
    }
}
