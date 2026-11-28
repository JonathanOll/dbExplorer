using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Tests;

public class DriverCapabilitiesTests
{
    [Theory]
    [InlineData(DbKind.Sqlite, false)]
    [InlineData(DbKind.MySql, false)]
    [InlineData(DbKind.Postgres, true)]
    [InlineData(DbKind.SqlServer, true)]
    public void HasSchemas_OnlyForEnginesWithASchemaLevel(DbKind kind, bool expected) =>
        Assert.Equal(expected, DriverFactory.For(kind).HasSchemas);

    [Theory]
    [InlineData(DbKind.Sqlite, false)]
    [InlineData(DbKind.MySql, false)]
    [InlineData(DbKind.Postgres, false)]
    [InlineData(DbKind.SqlServer, true)]
    public void SupportsStatistics_OnlySqlServer(DbKind kind, bool expected) =>
        Assert.Equal(expected, DriverFactory.For(kind).SupportsStatistics);

    [Theory]
    [InlineData(DbKind.Sqlite, false)]
    [InlineData(DbKind.MySql, true)]
    [InlineData(DbKind.Postgres, true)]
    [InlineData(DbKind.SqlServer, true)]
    public void SupportsActualPlan_AllButSqlite(DbKind kind, bool expected) =>
        Assert.Equal(expected, DriverFactory.For(kind).SupportsActualPlan);

    [Theory]
    [InlineData(DbKind.Postgres, "EXPLAIN ANALYZE: the rows themselves are not returned")]
    [InlineData(DbKind.MySql, "MariaDB: ANALYZE; MySQL: EXPLAIN ANALYZE, SELECT only")]
    [InlineData(DbKind.SqlServer, "real row counts and times, next to the results")]
    public void ActualPlanDescription_SaysWhatTheEngineRuns(DbKind kind, string expected) =>
        Assert.Contains(expected, DriverFactory.For(kind).ActualPlanDescription);
}
