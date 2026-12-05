using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Tests;

public class EngineCapabilitiesTests
{
    [Fact]
    public void EveryKind_HasCapabilities() =>
        Assert.All(Enum.GetValues<DbKind>(), k =>
        {
            var caps = EngineCapabilities.For(k);
            Assert.Equal(k.IsRelational(), caps.Family == EngineFamily.Relational);
            Assert.Equal(!k.IsRelational(), caps.IsDocument);
        });

    [Fact]
    public void HasItemEditing_IsOnlyForDocumentEngines() =>
        Assert.All(Enum.GetValues<DbKind>(), k =>
        {
            var caps = EngineCapabilities.For(k);
            if (caps.HasItemEditing) Assert.True(caps.IsDocument);
            if (k.IsRelational()) Assert.False(caps.HasItemEditing);
        });

    [Fact]
    public void DynamoDb_ItemEditing_IsOn_ButConnectionsStayReadOnlyByDefault()
    {
        var caps = EngineCapabilities.For(DbKind.DynamoDb);
        Assert.True(caps.HasItemEditing);
        Assert.True(caps.ReadOnlyByDefault);
    }

    [Theory]
    [InlineData(DbKind.Postgres, false, false, true, 5432)]
    [InlineData(DbKind.SqlServer, true, true, true, 1433)]
    [InlineData(DbKind.Sqlite, false, false, false, null)]
    [InlineData(DbKind.MySql, false, false, true, 3306)]
    public void Relational_MatchesTodaysCode(DbKind kind, bool statistics, bool upgrade, bool network, int? port)
    {
        var c = EngineCapabilities.For(kind);

        Assert.Equal(EngineFamily.Relational, c.Family);
        Assert.True(c.HasSqlScripts);
        Assert.True(c.HasPlans);
        Assert.True(c.HasDiagrams);
        Assert.True(c.HasGroups);
        Assert.True(c.HasSqlExport);
        Assert.True(c.HasSchemaCompare);
        Assert.True(c.HasDataSearch);
        Assert.True(c.ExactCount);
        Assert.True(c.OffsetPaging);
        Assert.False(c.ReadOnlyByDefault);
        Assert.Equal(statistics, c.HasStatistics);
        Assert.Equal(upgrade, c.HasUpgrade);
        Assert.Equal(network, c.HasNetworkEndpoint);
        Assert.Equal(port, c.DefaultPort);
        Assert.Equal(DriverFactory.For(kind).SupportsStatistics, c.HasStatistics);
    }

    [Fact]
    public void DynamoDb_IsADocumentEngine_WithNoRelationalFeature()
    {
        var c = EngineCapabilities.For(DbKind.DynamoDb);

        Assert.Equal(EngineFamily.Document, c.Family);
        Assert.True(c.IsDocument);
        Assert.False(c.HasSqlScripts);
        Assert.False(c.HasPlans);
        Assert.False(c.HasStatistics);
        Assert.False(c.HasDiagrams);
        Assert.False(c.HasGroups);
        Assert.False(c.HasSqlExport);
        Assert.False(c.HasSchemaCompare);
        Assert.False(c.HasUpgrade);
        Assert.False(c.HasDataSearch);
        Assert.True(c.HasTableTabs);   // the item browser
        Assert.False(c.ExactCount);
        Assert.False(c.OffsetPaging);
        Assert.False(c.HasNetworkEndpoint);
        Assert.Null(c.DefaultPort);
        Assert.True(c.ReadOnlyByDefault);
    }

    [Fact]
    public void HasPartiQl_IsTrueOnlyForDynamoDb_AndNeverWithSqlScripts() =>
        Assert.All(Enum.GetValues<DbKind>(), k =>
        {
            var c = EngineCapabilities.For(k);
            Assert.Equal(k == DbKind.DynamoDb, c.HasPartiQl);
            Assert.False(c.HasSqlScripts && c.HasPartiQl);
        });

    [Fact]
    public void HasTableTabs_IsTrueForEveryKind() =>
        Assert.All(Enum.GetValues<DbKind>(), k => Assert.True(EngineCapabilities.For(k).HasTableTabs));

    [Theory]
    [InlineData(DbKind.Postgres, "PostgreSQL")]
    [InlineData(DbKind.SqlServer, "SQL Server")]
    [InlineData(DbKind.Sqlite, "SQLite")]
    [InlineData(DbKind.MySql, "MySQL")]
    [InlineData(DbKind.DynamoDb, "DynamoDB")]
    public void ShortName_EveryKind(DbKind kind, string expected) =>
        Assert.Equal(expected, kind.ShortName());
}
