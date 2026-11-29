using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Microsoft.Data.Sqlite;
using Npgsql;
using NpgsqlTypes;

namespace DbExplorer.Core.Tests;

public class ScriptParametersTests
{
    private static string[] Names(string sql, DbKind kind) => ScriptParameters.Find(sql, kind).Select(p => p.Name).ToArray();

    [Theory]
    [InlineData("SELECT * FROM t WHERE id = @id AND name = @Name", new[] { "@id", "@Name" })]
    [InlineData("SELECT @@ROWCOUNT, @x", new[] { "@x" })]
    [InlineData("SELECT '@notme', [@col], \"@q\" -- @c\n/* @b */ FROM t WHERE a = @a", new[] { "@a" })]
    [InlineData("DECLARE @n int = @seed, @m varchar(10);\nSELECT @n, @m, @other", new[] { "@seed", "@other" })]
    [InlineData("DECLARE @t TABLE (id int)\nSELECT * FROM @t WHERE id = @id", new[] { "@id" })]
    [InlineData("EXEC dbo.p @arg = @value, @flag = 1", new[] { "@value" })]
    [InlineData("SELECT @id, @ID", new[] { "@id" })]
    public void SqlServer(string sql, string[] expected) => Assert.Equal(expected, Names(sql, DbKind.SqlServer));

    [Fact]
    public void SqlServer_RoutineDefinitionHasNone() =>
        Assert.Empty(Names("CREATE OR ALTER PROCEDURE dbo.p @id int AS SELECT * FROM t WHERE id = @id", DbKind.SqlServer));

    [Fact]
    public void SqlServer_DeclaredIncludedForCompletion() =>
        Assert.Equal(["@n", "@p"], ScriptParameters.Find("DECLARE @n int; SELECT @n + @p", DbKind.SqlServer, includeDeclared: true).Select(p => p.Name));

    [Theory]
    [InlineData("SELECT * FROM t WHERE id = :id AND x = :id", new[] { ":id" })]
    [InlineData("SELECT a::int, b::text FROM t WHERE c = :c", new[] { ":c" })]
    [InlineData("SELECT arr[1:n], ':s', \":q\" FROM t -- :c\nWHERE a = $1 AND b = $2", new[] { "$1", "$2" })]
    [InlineData("CREATE FUNCTION f(int) RETURNS int AS $$ SELECT $1 + :x $$ LANGUAGE sql", new string[0])]
    [InlineData("SELECT $2, $1, $2", new[] { "$2", "$1" })]
    [InlineData("DO $body$ BEGIN v := 1; END $body$", new string[0])]
    public void Postgres(string sql, string[] expected) => Assert.Equal(expected, Names(sql, DbKind.Postgres));

    [Fact]
    public void Postgres_PrepareDeclaresItsOwn() => Assert.Empty(Names("PREPARE q(int) AS SELECT $1", DbKind.Postgres));

    [Theory]
    [InlineData("SELECT * FROM t WHERE a = ? AND b = ?", new[] { "?1", "?2" })]
    [InlineData("SELECT @uservar, @@version, :name, '?', `?` # ? \n", new[] { ":name" })]
    [InlineData("SET @a := 1", new string[0])]
    public void MySql(string sql, string[] expected) => Assert.Equal(expected, Names(sql, DbKind.MySql));

    [Theory]
    [InlineData("SELECT ?, ?, ?5, ?", new[] { "?1", "?2", "?5", "?6" })]
    [InlineData("SELECT :a, @b, $c, :a, ?", new[] { ":a", "@b", "$c", "?4" })]
    [InlineData("SELECT ':a', [@b], \"$c\" /* ? */ -- ?\n", new string[0])]
    public void Sqlite(string sql, string[] expected) => Assert.Equal(expected, Names(sql, DbKind.Sqlite));

    [Fact]
    public void Occurrences_AreListed()
    {
        var sql = "SELECT :a + :a";
        var p = Assert.Single(ScriptParameters.Find(sql, DbKind.Postgres));
        Assert.Equal([new ParameterSpan(7, 9), new ParameterSpan(12, 14)], p.Occurrences);
    }

    [Fact]
    public void Postgres_RewritesNamesToPositions()
    {
        var sql = "SELECT * FROM t WHERE a = :a AND b = $1 AND c = :c AND d = :a AND e = '::x' AND f::int = 1";
        var found = ScriptParameters.Find(sql, DbKind.Postgres);
        var (text, order) = ParameterBinding.ToPostgresPositional(sql, found);

        Assert.Equal("SELECT * FROM t WHERE a = $2 AND b = $1 AND c = $3 AND d = $2 AND e = '::x' AND f::int = 1", text);
        Assert.Equal([1, 0, 2], order);   // $1 is found[1], $2 is :a (found[0]), $3 is :c
    }

    [Fact]
    public void Postgres_BindsUnnamedParameters_TextAsUnknown()
    {
        using var cmd = new NpgsqlCommand();
        var found = ScriptParameters.Find("SELECT :a, :b", DbKind.Postgres);
        var text = DriverFactory.For(DbKind.Postgres).BindParameters(cmd, "SELECT :a, :b", found, ["x", 42L]);

        Assert.Equal("SELECT $1, $2", text);
        Assert.Equal(2, cmd.Parameters.Count);
        Assert.All(cmd.Parameters, p => Assert.Equal("", p.ParameterName));
        Assert.Equal(NpgsqlDbType.Unknown, cmd.Parameters[0].NpgsqlDbType);
        Assert.Equal(42L, cmd.Parameters[1].Value);
    }

    [Fact]
    public void MySql_RewritesNamesToPositionalMarks()
    {
        using var cmd = new MySqlConnector.MySqlCommand();
        const string sql = "SELECT :a, ?, :a, @uservar";
        var found = ScriptParameters.Find(sql, DbKind.MySql);
        var text = DriverFactory.For(DbKind.MySql).BindParameters(cmd, sql, found, ["A", 2L]);

        Assert.Equal("SELECT ?, ?, ?, @uservar", text);
        Assert.Equal(["A", 2L, "A"], cmd.Parameters.Cast<MySqlConnector.MySqlParameter>().Select(p => p.Value));
    }

    [Theory]
    [InlineData("42", ParameterType.Integer)]
    [InlineData("-7", ParameterType.Integer)]
    [InlineData("007", ParameterType.Text)]
    [InlineData("3.14", ParameterType.Decimal)]
    [InlineData("0.5", ParameterType.Decimal)]
    [InlineData("TRUE", ParameterType.Boolean)]
    [InlineData("2024-05-01", ParameterType.DateTime)]
    [InlineData("2024-05-01 13:45:00", ParameterType.DateTime)]
    [InlineData("hello", ParameterType.Text)]
    [InlineData("", ParameterType.Text)]
    public void Infer(string text, ParameterType expected) => Assert.Equal(expected, ParameterValues.Infer(text, DbKind.SqlServer));

    [Fact]
    public void Infer_SqliteKeepsDatesAsText() => Assert.Equal(ParameterType.Text, ParameterValues.Infer("2024-05-01", DbKind.Sqlite));

    [Fact]
    public void Convert_ReportsWrongType()
    {
        Assert.False(ParameterValues.TryConvert(new ParameterValue("abc", ParameterType.Integer), DbKind.Sqlite, out _, out var error));
        Assert.NotNull(error);
        Assert.True(ParameterValues.TryConvert(new ParameterValue("x", ParameterType.Null), DbKind.Sqlite, out var v, out _));
        Assert.Equal(DBNull.Value, v);
        Assert.True(ParameterValues.TryConvert(new ParameterValue("2024-05-01", ParameterType.DateTime), DbKind.Sqlite, out var d, out _));
        Assert.Equal(new DateTime(2024, 5, 1), d);
    }

    // ---- real binding on SQLite ----

    private static async Task<List<StatementResult>> RunAsync(string sql, Dictionary<string, ParameterValue> values)
    {
        await using var c = new SqliteConnection("Data Source=:memory:");
        await c.OpenAsync();
        await using (var setup = c.CreateCommand())
        {
            setup.CommandText = "CREATE TABLE t (id INTEGER, name TEXT); INSERT INTO t VALUES (1, 'ann'), (2, 'bob'), (3, NULL);";
            await setup.ExecuteNonQueryAsync();
        }
        var results = new List<StatementResult>();
        var options = new ScriptOptions(Kind: DbKind.Sqlite, Parameters: values);
        await foreach (var r in ScriptRunner.RunAsync(c, ScriptSplitter.Split(sql, DbKind.Sqlite), options, CancellationToken.None))
            results.Add(r);
        return results;
    }

    [Theory]
    [InlineData("SELECT name FROM t WHERE id = ?", "?1")]
    [InlineData("SELECT name FROM t WHERE id = ?1", "?1")]
    [InlineData("SELECT name FROM t WHERE id = :id", ":id")]
    [InlineData("SELECT name FROM t WHERE id = @id", "@id")]
    [InlineData("SELECT name FROM t WHERE id = $id", "$id")]
    public async Task Sqlite_BindsEverySyntax(string sql, string name)
    {
        var r = Assert.Single(await RunAsync(sql, new() { [name] = new ParameterValue("2") }));
        Assert.Null(r.Error);
        Assert.Equal("bob", Assert.Single(r.Sets[0].Rows)[0]);
    }

    [Fact]
    public async Task Sqlite_ValueIsNeverPastedIntoTheText()
    {
        var r = Assert.Single(await RunAsync("SELECT count(*) FROM t WHERE name = :n", new() { [":n"] = new ParameterValue("x' OR '1'='1") }));
        Assert.Null(r.Error);
        Assert.Equal(0L, r.Sets[0].Rows[0][0]);
    }

    [Fact]
    public async Task Sqlite_NullAndSeveralAnonymous()
    {
        var r = Assert.Single(await RunAsync("SELECT count(*) FROM t WHERE id > ? AND id < ? OR name IS ?",
            new() { ["?1"] = new ParameterValue("0"), ["?2"] = new ParameterValue("2"), ["?3"] = new ParameterValue("", ParameterType.Null) }));
        Assert.Null(r.Error);
        Assert.Equal(2L, r.Sets[0].Rows[0][0]);   // id 1, and the NULL name
    }

    [Fact]
    public async Task MissingValue_FailsTheStatement()
    {
        var r = Assert.Single(await RunAsync("SELECT :a", new()));
        Assert.Contains(":a", r.Error);
    }

    // ---- completion after a sigil ----

    private static string[] Offered(string textWithCaret, DbKind kind)
    {
        var caret = textWithCaret.IndexOf('|');
        var text = textWithCaret.Remove(caret, 1);
        return SqlCompletion.Complete(text, caret, null, kind).Where(i => i.Kind == CompletionKind.Parameter).Select(i => i.Text).ToArray();
    }

    [Fact]
    public void Completion_OffersTheScriptParameters()
    {
        Assert.Equal(["@id", "@name"], Offered("SELECT * FROM t WHERE id = @id AND name = @name;\nSELECT @|", DbKind.SqlServer));
        Assert.Equal(["@name"], Offered("SELECT @id, @name;\nSELECT @n|", DbKind.SqlServer));
        Assert.Equal([":from"], Offered("SELECT * FROM t WHERE d > :from AND d < :|", DbKind.Postgres));
    }

    [Fact]
    public void Completion_ReplacesFromTheSigil()
    {
        var item = Assert.Single(SqlCompletion.Complete("SELECT :abc, :a", 15, null, DbKind.Sqlite), i => i.Kind == CompletionKind.Parameter);
        Assert.Equal((13, 2), (item.ReplaceStart, item.ReplaceLength));
    }

    [Fact]
    public void Completion_NotAfterACastNorAUserVariable()
    {
        Assert.Empty(Offered("SELECT :a, b::|", DbKind.Postgres));
        Assert.Empty(Offered("SELECT @v; SELECT @|", DbKind.MySql));
        Assert.Empty(Offered("SELECT @@v, @@|", DbKind.SqlServer));
    }
}
