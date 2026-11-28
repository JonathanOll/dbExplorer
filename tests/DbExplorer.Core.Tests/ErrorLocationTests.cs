using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Microsoft.Data.Sqlite;
using Npgsql;
using Xunit;

namespace DbExplorer.Core.Tests;

public class ErrorLocationTests
{
    private static string At(string sql, ErrorSpan? span) => span is { } s ? sql.Substring(s.Offset, s.Length) : "<none>";

    // ---- SQL Server ----

    [Fact]
    public void SqlServer_IncorrectSyntax_FindsTheKeywordOnTheReportedLine()
    {
        const string sql = "SELECT id\nFROM orders\nWHERE FROM = 1";
        var span = ErrorLocation.SqlServer(sql, [("Incorrect syntax near the keyword 'FROM'.", 3)]);
        Assert.Equal(sql.LastIndexOf("FROM", StringComparison.Ordinal), span!.Value.Offset);
        Assert.Equal(4, span.Value.Length);
    }

    [Fact]
    public void SqlServer_InvalidObjectName_FindsTheBracketedName()
    {
        const string sql = "-- 'missing' here is a comment\nSELECT * FROM [dbo].[missing]";
        var span = ErrorLocation.SqlServer(sql, [("Invalid object name 'dbo.missing'.", 2)]);
        Assert.Equal("[missing]", At(sql, span));
    }

    [Fact]
    public void SqlServer_InvalidColumn_SkipsStrings()
    {
        const string sql = "SELECT 'nme', nme FROM t";
        Assert.Equal(14, ErrorLocation.SqlServer(sql, [("Invalid column name 'nme'.", 1)])!.Value.Offset);
    }

    [Fact]
    public void SqlServer_UnknownMessage_MarksTheCodeOfTheLine()
    {
        const string sql = "SELECT 1\n   SELECT 1/0   \nSELECT 2";
        Assert.Equal("SELECT 1/0", At(sql, ErrorLocation.SqlServer(sql, [("Divide by zero error encountered.", 2)])));
    }

    [Fact]
    public void SqlServer_NoLine_IsNull() =>
        Assert.Null(ErrorLocation.SqlServer("SELECT 1", [("Login failed.", 0)]));

    // ---- PostgreSQL ----

    [Fact]
    public void Postgres_Position_IsOneBasedOnCodePoints()
    {
        const string sql = "SELECT '😀', nme FROM t";
        var e = new PostgresException("column \"nme\" does not exist", "ERROR", "ERROR", "42703", position: 13);
        Assert.Equal("nme", At(sql, new PostgresDriver().TryLocateError(e, sql)));
    }

    [Fact]
    public void Postgres_PositionPastTheEnd_MarksTheLastToken()
    {
        const string sql = "SELECT * FROM";
        Assert.Equal("FROM", At(sql, ErrorLocation.Postgres(sql, sql.Length + 1)));
    }

    [Fact]
    public void Postgres_InternalPosition_PointsIntoTheBodyFoundInTheStatement()
    {
        const string body = "SELECT nme FROM t";
        var sql = $"CREATE FUNCTION f() RETURNS int LANGUAGE sql AS $$ {body} $$";
        Assert.Equal("nme", At(sql, ErrorLocation.Postgres(sql, 0, 8, body)));
    }

    [Fact]
    public void Postgres_NoPosition_IsNull()
    {
        var e = new PostgresException("permission denied", "ERROR", "ERROR", "42501");
        Assert.Null(new PostgresDriver().TryLocateError(e, "SELECT 1"));
    }

    // ---- MySQL / MariaDB ----

    [Fact]
    public void MySql_Near_StartsAtTheQuotedRestOnThatLine()
    {
        const string sql = "SELECT id\nFROM t\nWHERE id = 1 ORDR BY id";
        const string message = "You have an error in your SQL syntax; check the manual that corresponds to your MySQL server version for the right syntax to use near 'ORDR BY id' at line 3";
        Assert.Equal("ORDR", At(sql, ErrorLocation.MySql(sql, message)));
    }

    [Fact]
    public void MySql_NearNothing_MarksTheLastToken()
    {
        const string sql = "SELECT * FROM";
        Assert.Equal("FROM", At(sql, ErrorLocation.MySql(sql, "... for the right syntax to use near '' at line 1")));
    }

    [Fact]
    public void MySql_MissingTable_FindsItWithoutTheDatabase()
    {
        const string sql = "SELECT * FROM `missing`";
        Assert.Equal("`missing`", At(sql, ErrorLocation.MySql(sql, "Table 'shop.missing' doesn't exist")));
    }

    [Fact]
    public void MySql_UnknownColumn()
    {
        const string sql = "SELECT c.nme FROM customers c";
        Assert.Equal("c.nme", At(sql, ErrorLocation.MySql(sql, "Unknown column 'c.nme' in 'field list'")));
    }

    // ---- SQLite ----

    [Fact]
    public void Sqlite_NoSuchTable_IgnoresTheNameInAComment()
    {
        const string sql = "/* missing_table */ SELECT * FROM missing_table";
        Assert.Equal(34, ErrorLocation.Sqlite(sql, "SQLite Error 1: 'no such table: missing_table'.")!.Value.Offset);
    }

    [Fact]
    public void Sqlite_NoSuchColumn_QualifiedName()
    {
        const string sql = "SELECT c.countri FROM customers c";
        Assert.Equal("c.countri", At(sql, ErrorLocation.Sqlite(sql, "SQLite Error 1: 'no such column: c.countri'.")));
    }

    [Fact]
    public void Sqlite_NearToken_WholeWordOnly()
    {
        const string sql = "SELECT orders FROM order";
        Assert.Equal(19, ErrorLocation.Sqlite(sql, "SQLite Error 1: 'near \"order\": syntax error'.")!.Value.Offset);
    }

    [Fact]
    public void Sqlite_IncompleteInput_MarksTheLastToken()
    {
        const string sql = "SELECT * FROM t WHERE";
        Assert.Equal("WHERE", At(sql, ErrorLocation.Sqlite(sql, "SQLite Error 1: 'incomplete input'.")));
    }

    [Fact]
    public void Sqlite_UnknownMessage_IsNull() =>
        Assert.Null(ErrorLocation.Sqlite("SELECT 1", "SQLite Error 19: 'UNIQUE constraint failed: t.id'."));

    [Fact]
    public async Task Runner_RealSqliteError_CarriesThePosition()
    {
        await using var c = new SqliteConnection("Data Source=:memory:");
        await c.OpenAsync();
        const string sql = "SELECT 1 FROM missing_table";
        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(c, [new ScriptStatement(sql, 0, sql.Length)], new ScriptOptions(Kind: DbKind.Sqlite), CancellationToken.None))
            results.Add(r);
        Assert.Equal("missing_table", At(sql, Assert.Single(results).ErrorAt));
    }

    [Fact]
    public async Task Runner_KindUnknown_ReadsItFromTheConnection()
    {
        await using var c = new SqliteConnection("Data Source=:memory:");
        await c.OpenAsync();
        const string sql = "SELECT nme FROM (SELECT 1 AS id)";
        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(c, [new ScriptStatement(sql, 0, sql.Length)], new ScriptOptions(), CancellationToken.None))
            results.Add(r);
        Assert.Equal("nme", At(sql, Assert.Single(results).ErrorAt));
    }
}
