using DbExplorer.Core.Model;

namespace DbExplorer.Core.Tests;

public class DbKindNamesTests
{
    [Theory]
    [InlineData(DbKind.Postgres, "PostgreSQL")]
    [InlineData(DbKind.SqlServer, "SQL Server")]
    [InlineData(DbKind.Sqlite, "SQLite")]
    [InlineData(DbKind.MySql, "MySQL / MariaDB")]
    public void Display_IsTheEngineNameUsersRead(DbKind kind, string expected) =>
        Assert.Equal(expected, kind.Display());

    [Fact]
    public void Display_EveryKindHasAName() =>
        Assert.All(Enum.GetValues<DbKind>(), k => Assert.NotEqual(k.ToString(), k.Display()));
}
